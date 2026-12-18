"""Private Unix socket. One isolated browser, never shared between batches."""
import json
import os
import re
import select
import signal
import socketserver
import subprocess
import threading
import time
from pathlib import Path

SOCKET = Path("/run/mosco-faces/faces.sock")
MAX_OUTPUT = 4 * 1024 * 1024


class Browser:
    def __init__(self):
        self.lock = threading.Lock()
        self.process = None
        self.batch = self.reason = None
        self.blocked_until = self.reserved_until = 0

    def stop(self):
        p, self.process = self.process, None
        self.batch = None
        self.reserved_until = 0
        if p:
            with p:
                if p.poll() is None:
                    try:
                        p.stdin.close()
                        p.wait(timeout=1)
                    except (OSError, subprocess.TimeoutExpired):
                        try:
                            os.killpg(p.pid, signal.SIGKILL)
                        except ProcessLookupError:
                            pass

    def exchange(self, message, timeout, limit):
        p = self.process
        deadline = time.monotonic() + timeout
        p.stdin.write(json.dumps(message).encode() + b"\n")
        p.stdin.flush()
        out = bytearray()
        while len(out) <= limit:
            left = deadline - time.monotonic()
            if left <= 0 or not select.select([p.stdout], [], [], left)[0]:
                raise TimeoutError()
            chunk = os.read(p.stdout.fileno(), 65536)
            if not chunk:
                raise BrokenPipeError()
            out.extend(chunk)
            if out.endswith(b"\n") and len(out) <= limit:
                return json.loads(out)
        raise ValueError()

    def call(self, batch, message):
        manual = "action" in message
        if not self.lock.acquire(timeout=1 if manual else 6):
            return {"state":"busy"} if manual else {"error":"busy"}
        try:
            if self.process and self.process.poll() is not None:
                self.stop()
            if manual:
                if not self.process or self.batch != batch or self.reason != "challenge":
                    return {"state":"expired"}
                if message["action"] == "close":
                    self.stop()
                    return {"state":"closed"}
                answer = self.exchange(message, 11, 900000)
                if answer.get("state") == "verified":
                    self.blocked_until = 0
                    self.reason = None
                    # Let the owner resume the verified search before another
                    # batch can replace this short-lived browser.
                    self.reserved_until = time.monotonic() + 60
                return answer
            if self.batch != batch and time.monotonic() < self.reserved_until:
                return {"error":"busy"}
            if time.monotonic() < self.blocked_until:
                # A different owner can neither open nor dismiss this challenge.
                if self.reason == "challenge" and self.batch != batch:
                    return {"error":"hold"}
                return {"error":self.reason}
            if self.batch != batch or self.reason:
                self.stop()
                self.reason = None
            self.reserved_until = 0
            if not self.process:
                self.process = subprocess.Popen(
                    ["/usr/local/bin/node", "/opt/faces/google-images.cjs"],
                    stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.DEVNULL,
                    start_new_session=True, env={"HOME":"/tmp", "PATH":"/usr/local/bin:/usr/bin:/bin",
                                                 "PLAYWRIGHT_BROWSERS_PATH":"/opt/chromium"})
                self.batch = batch
            result = self.exchange(message, 20, 14_000_000)
            if result.get("error") in ("challenge", "limit", "denied", "consent", "redirect"):
                self.reason = result["error"]
                self.blocked_until = time.monotonic() + 1800
                if self.reason != "challenge":
                    self.stop()
            return result
        except (OSError, ValueError, subprocess.SubprocessError) as exc:
            self.stop()
            return {"state":"expired"} if manual else {"error":"timeout" if isinstance(exc, TimeoutError) else "browser"}
        finally:
            self.lock.release()


browser = Browser()
search_lock = threading.Lock()


class Handler(socketserver.StreamRequestHandler):
    def handle(self):
        self.connection.settimeout(4)
        try:
            request = json.loads(self.rfile.readline(2048))
            batch = request["batch"]
            if not isinstance(batch, str) or not re.fullmatch("[a-f0-9]{32}", batch):
                return
            if "action" in request:
                if request["action"] not in ("open", "frame", "click", "up", "down", "close"):
                    return
                command = {k:request.get(k) for k in ("action","x","y","frame")}
                self.wfile.write(json.dumps(browser.call(batch, command)).encode())
                return
            name, page = request["subject"], request["page"]
            if not isinstance(name, str) or not 1 <= len(name) <= 100 or type(page) is not int or not 0 <= page <= 100:
                return
            with search_lock:
                google = request.get("google") is True
                reply = browser.call(batch, {"name":name, "page":page}) if google else None
                result = subprocess.run(
                    ["/opt/faces/bin/python", "-I", "/opt/faces/search.py"],
                    input=json.dumps(dict(subject=name, page=page, google=google, reply=reply,
                                          alternativeSources=request.get("alternativeSources") is True)).encode(),
                    stdout=subprocess.PIPE, stderr=subprocess.DEVNULL, timeout=48 if google else 70,
                    env={"OPENBLAS_NUM_THREADS":"1", "OPENCV_IO_MAX_IMAGE_PIXELS":"16000000"}, check=True)
            if 0 < len(result.stdout) <= MAX_OUTPUT:
                self.wfile.write(result.stdout)
                return
            error = "format"
        except subprocess.TimeoutExpired:
            error = "timeout"
        except (ValueError, KeyError, TypeError, OSError, subprocess.SubprocessError):
            error = "worker"
        self.wfile.write(json.dumps({"photos": [], "error": error}).encode())


if __name__ == "__main__":
    os.umask(0o077)
    SOCKET.unlink(missing_ok=True)
    with socketserver.ThreadingUnixStreamServer(str(SOCKET), Handler) as server:
        server.serve_forever()
