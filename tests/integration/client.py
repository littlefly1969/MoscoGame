import http.cookiejar
import json
import re
import ssl
import time
import urllib.error
import urllib.parse
import urllib.request
from dataclasses import dataclass


def loopback_origin(value):
    match = re.fullmatch(
        r"https://(?:localhost|127\.0\.0\.1|\[::1\])(?::([1-9][0-9]{0,4}))?/?",
        value,
        re.ASCII | re.IGNORECASE,
    )
    if not match or (match[1] and int(match[1]) > 65_535):
        raise ValueError("--base-url must be a loopback HTTPS origin")
    return value.rstrip("/").lower()


class NoRedirect(urllib.request.HTTPRedirectHandler):
    def redirect_request(self, req, fp, code, msg, headers, newurl):
        return None


@dataclass(frozen=True)
class Response:
    status: int
    headers: object
    body: bytes

    @property
    def value(self):
        return json.loads(self.body)


class Client:
    def __init__(self, base_url, ca_file=None):
        self.base_url = loopback_origin(base_url)
        self.cookies = http.cookiejar.CookieJar()
        context = ssl.create_default_context(cafile=ca_file)
        self.opener = urllib.request.build_opener(
            urllib.request.ProxyHandler({}),
            urllib.request.HTTPSHandler(context=context),
            urllib.request.HTTPCookieProcessor(self.cookies),
            NoRedirect(),
        )

    def request(self, method, path, body=None, *, mosco=True, headers=None, timeout=8):
        request_headers = {}
        if body is not None and not isinstance(body, bytes):
            body = json.dumps(body).encode()
            request_headers["Content-Type"] = "application/json"
        if method in {"POST", "DELETE"} and mosco:
            request_headers["X-Mosco"] = "1"
        if headers:
            request_headers.update(headers)
        request = urllib.request.Request(
            self.base_url + path, data=body, headers=request_headers, method=method
        )
        try:
            with self.opener.open(request, timeout=timeout) as response:
                return Response(response.status, response.headers, response.read())
        except urllib.error.HTTPError as error:
            with error:
                return Response(error.code, error.headers, error.read())


class SignalR:
    """The documented SignalR JSON protocol over HTTPS Long Polling."""

    separator = b"\x1e"

    def __init__(self, client, expect):
        self.client = client
        self.expect = expect
        self.headers = {"Origin": client.base_url}
        response = client.request(
            "POST", "/hub/negotiate?negotiateVersion=1", {}, headers=self.headers
        )
        installation = expect(response)
        token = urllib.parse.urlencode({"id": installation["connectionToken"]})
        self.path = "/hub?" + token
        self.next_id = 0
        self.messages = []
        self.poll()
        self.send({"protocol": "json", "version": 1})
        handshake = self.receive(lambda message: "type" not in message)
        if handshake:
            raise AssertionError(f"SignalR handshake failed: {handshake}")

    def send(self, message):
        payload = json.dumps(message).encode() + self.separator
        headers = {**self.headers, "Content-Type": "text/plain"}
        response = self.client.request("POST", self.path, payload, headers=headers)
        self.expect(response, json_body=False)

    def poll(self):
        response = self.client.request("GET", self.path, headers=self.headers, timeout=5)
        self.expect(response, json_body=False)
        self.messages.extend(
            json.loads(frame)
            for frame in response.body.split(self.separator)
            if frame
        )

    def receive(self, predicate):
        deadline = time.monotonic() + 8
        while time.monotonic() < deadline:
            for index, message in enumerate(self.messages):
                if predicate(message):
                    return self.messages.pop(index)
            self.poll()
        raise AssertionError("SignalR did not receive the expected message")

    def watch(self, room_id):
        self.next_id += 1
        invocation_id = str(self.next_id)
        self.send(
            {
                "type": 1,
                "invocationId": invocation_id,
                "target": "Watch",
                "arguments": [room_id],
            }
        )
        return self.receive(
            lambda message: message.get("type") == 3
            and message.get("invocationId") == invocation_id
        )

    def close(self):
        response = self.client.request("DELETE", self.path, headers=self.headers)
        self.expect(response, 202, 204, json_body=False)
