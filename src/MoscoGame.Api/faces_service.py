"""Private Unix socket; isolated image decoder. Only fixed search input is accepted."""
import json
import os
import socketserver
import subprocess
import time
from pathlib import Path

SOCKET = Path("/run/mosco-faces/faces.sock")
MAX_OUTPUT = 4 * 1024 * 1024


class Handler(socketserver.StreamRequestHandler):
    blocked_until = 0
    reason = None

    def handle(self):
        self.connection.settimeout(4)
        try:
            request = json.loads(self.rfile.readline(2048))
            name, page = request["subject"], request["page"]
            google = request.get("google") is True
            alternatives = request.get("alternativeSources") is True
            blocked = Handler.reason if google and time.monotonic() < Handler.blocked_until else None
            if not isinstance(name, str) or not 1 <= len(name) <= 100 or type(page) is not int or not 0 <= page <= 100:
                return
            result = subprocess.run(
                ["/opt/faces/bin/python", "-I", "/opt/faces/search.py"],
                input=json.dumps(dict(subject=name, page=page, google=google, blocked=blocked,
                                      alternativeSources=alternatives)).encode(),
                stdout=subprocess.PIPE, stderr=subprocess.DEVNULL, timeout=70,
                env={"OPENBLAS_NUM_THREADS": "1", "OPENCV_IO_MAX_IMAGE_PIXELS": "16000000"},
                check=True,
            )
            if 0 < len(result.stdout) <= MAX_OUTPUT:
                status = json.loads(result.stdout).get("google")
                if not blocked and status in ("challenge", "limit", "denied", "consent", "redirect"):
                    Handler.blocked_until = time.monotonic() + 1800
                    Handler.reason = status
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
    with socketserver.UnixStreamServer(str(SOCKET), Handler) as server:
        server.serve_forever()
