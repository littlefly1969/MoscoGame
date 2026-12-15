"""Simulated login. No browser, sockets or provider access required."""
import contextlib
import io
import unittest
from unittest.mock import patch
from urllib.parse import urlencode

import pair

BASE = "https://game.example.org"
HOST = "127.0.0.1:9321"
STATE, TICKET, CLIENT = "s" * 43, "t" * 43, "issued_client"
PATH = "/auth/callback?"
URL = pair.AUTHORIZE + "?"


def login(**kwargs):
    query = dict(client_id=pair.DYNAMIC, redirect_uri="http://" + HOST + "/auth/callback",
                 code_challenge_method="S256", code_challenge="c" * 43, state=STATE, nonce="n" * 43,
                 resource="https://api.openai.com/v1", response_type="code", scope=" ".join(sorted(pair.REQUIRED)))
    return URL + urlencode({**query, **kwargs})


class PairTests(unittest.TestCase):
    def test_strict_origin_and_authorization(self):
        self.assertEqual(pair.origin(BASE + "/"), BASE)
        for bad in ("http://bad", BASE + "/foo", BASE + "#", BASE + "?", BASE + "@bad.host", BASE + "\n"):
            with self.assertRaises((ValueError, pair.PairError)):
                pair.origin(bad)
        self.assertEqual(pair.validate_url(login(), HOST), (STATE, pair.DYNAMIC))
        for bad in (login().replace("openai.com/", "openai.com.bad/"), login(redirect_uri="http://localhost/"),
                    login(scope="openid"), login(code_challenge_method="plain"), login() + "&state=bad"):
            with self.assertRaises((ValueError, pair.PairError)):
                pair.validate_url(bad, HOST)

    def test_callback_identity(self):
        target = PATH + urlencode(dict(state=STATE, code="short-lived"))
        expected = dict(state=STATE, code="short-lived", clientId=CLIENT)
        self.assertEqual(pair.callback([HOST], target, HOST, STATE, CLIENT), expected)
        self.assertEqual(pair.callback([HOST], target + "&client_id=" + CLIENT, HOST, STATE, pair.DYNAMIC), expected)
        self.assertIsNone(pair.callback([HOST], target + "&error=denied", HOST, STATE, CLIENT))
        for hosts, path, client in ((["localhost"], target, CLIENT), ([HOST, HOST], target, CLIENT),
                                    ([HOST], target, pair.DYNAMIC), ([HOST], target + "&client_id=bad", CLIENT),
                                    ([HOST], target + "&code=bad", CLIENT), ([HOST], target + "&state=bad", CLIENT),
                                    ([HOST], target.replace(STATE, "x" * 43), CLIENT), ([HOST], "/" + target, CLIENT)):
            with self.assertRaises(ValueError):
                pair.callback(hosts, path, HOST, STATE, client)

    @patch("pair.http.client.HTTPSConnection")
    def test_no_redirect(self, connection):
        api = connection.return_value
        api.getresponse.return_value.status = 307
        with self.assertRaises(pair.PairError):
            pair.post(BASE, "start", TICKET, {"port": 9321})
        connection.assert_called_once_with("game.example.org", timeout=30)
        self.assertEqual(api.request.call_count, 1)
        self.assertEqual(api.request.call_args.args[3]["Authorization"], "Bearer " + TICKET)
        api.close.assert_called_once()

    @patch("pair.http.client.HTTPSConnection")
    def test_finish_waits_for_server_and_does_not_repeat_or_print_secrets(self, connection):
        api = connection.return_value
        response = api.getresponse.return_value
        response.status = 502
        response.read.return_value = b'{"error":"Salvataggio del profilo ChatGPT non riuscito."}'
        with self.assertRaisesRegex(pair.PairError, "Salvataggio"):
            pair.post(BASE, "finish", TICKET, {})
        connection.assert_called_once_with("game.example.org", timeout=65)
        response.read.return_value = b'{"error":"secret-value"}'
        with self.assertRaisesRegex(pair.PairError, "HTTP 502") as failure:
            pair.post(BASE, "finish", TICKET, {})
        self.assertNotIn("secret-value", str(failure.exception))
        api.getresponse.side_effect = TimeoutError("secret-value")
        with self.assertRaisesRegex(pair.PairError, "Controlla lo stato") as failure:
            pair.post(BASE, "finish", TICKET, {})
        self.assertNotIn("secret-value", str(failure.exception))
        self.assertEqual(api.request.call_count, 3)
        self.assertEqual(api.close.call_count, 3)

    @patch("pair.LocalReceiver")
    @patch("pair.webbrowser.open")
    @patch("pair.post")
    @patch("pair.getpass.getpass", return_value=TICKET)
    def test_pairing(self, secret, post, browser, receiver):
        srv = receiver.return_value.__enter__.return_value
        srv.server_port = 9321
        srv.result = dict(state=STATE, code="one-use-code", clientId=CLIENT)
        post.side_effect = [{"name": "Anna", "url": login()}, {"linked": True, "model": "model-1.0"}]
        out = io.StringIO()
        with contextlib.redirect_stdout(out), patch("builtins.input", return_value="SI"):
            pair.run(BASE)
        receiver.assert_called_once_with(("127.0.0.1", 0), pair.Handler)
        browser.assert_called_once_with(login(), new=2)
        self.assertEqual(post.call_args_list[0].args, (BASE, "start", TICKET, {"port": 9321}))
        self.assertEqual(post.call_args_list[1].args, (BASE, "finish", TICKET, srv.result))
        for private in (STATE, TICKET, CLIENT, srv.result["code"]):
            self.assertNotIn(private, out.getvalue())
        self.assertIn("Anna", out.getvalue())
        self.assertIn(BASE, out.getvalue())
        self.assertIn("model-1.0", out.getvalue())

        browser.reset_mock()
        post.side_effect = [{"name": "Bruno", "url": login()}]
        with contextlib.redirect_stdout(out), patch("builtins.input", return_value="NO"):
            with self.assertRaises(pair.PairError):
                pair.run(BASE)
        browser.assert_not_called()


if __name__ == "__main__":
    unittest.main()
