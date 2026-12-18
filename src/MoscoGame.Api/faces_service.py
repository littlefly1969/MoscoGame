"""Private Unix socket; isolated image decoder. Only fixed search input is accepted."""
import json
import os
import socketserver
import subprocess
from pathlib import Path

SOCKET = Path("/run/mosco-faces/faces.sock")
MAX_OUTPUT = 4 * 1024 * 1024


class Handler(socketserver.StreamRequestHandler):
    def handle(self):
        self.connection.settimeout(4)
        try:
            request = json.loads(self.rfile.readline(2048))
            name, page = request["subject"], request["page"]
            if not isinstance(name, str) or not 1 <= len(name) <= 100 or type(page) is not int or not 0 <= page <= 100:
                return
            result = subprocess.run(
                ["/opt/faces/bin/python", "-I", "/opt/faces/search.py"],
                input=json.dumps({"subject": name, "page": page}).encode(),
                stdout=subprocess.PIPE, stderr=subprocess.DEVNULL, timeout=70,
                env={"OPENBLAS_NUM_THREADS": "1", "OPENCV_IO_MAX_IMAGE_PIXELS": "16000000"},
                check=True,
            )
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
    with socketserver.UnixStreamServer(str(SOCKET), Handler) as server:
        server.serve_forever()
