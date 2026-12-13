"""Exercise per-IP ceilings only against the disposable loopback test server."""
import sys
from client import Client

client = Client("https://127.0.0.1:8443", sys.argv[1])


def attempt(address):
    return client.request(
        "POST", "/api/register", {"name": "", "password": ""},
        headers={"X-Forwarded-For": address}
    ).status


for _ in range(61):
    code = attempt("192.0.2.1")
    if code == 429:
        break
    if code != 400:
        raise AssertionError(f"Unexpected response {code}")
else:
    raise AssertionError("Missing address ceiling")

# With one hop only the last address is relevant. Without a trusted proxy
# neither address changes the caller's bucket.
if attempt("192.0.2.2, 192.0.2.1") != 429:
    raise AssertionError("Unexpected forwarded hop")
expected = 400 if sys.argv[2] == "trusted" else 429
if attempt("192.0.2.2") != expected:
    raise AssertionError("Proxy trust configuration not respected")
print("OK proxy", sys.argv[2])
