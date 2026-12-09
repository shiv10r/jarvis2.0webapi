"""Standard-library HTTP front for the service. It listens on this computer only.

    set JARVIS_RAG_TOKEN (at least 16 characters), then:  python -m jarvis_ai.server --port 7410
"""

import argparse
import json
import os
import sys
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer

from .app import MAX_BODY, App


def create(app, port=7410):
    class Handler(BaseHTTPRequestHandler):
        timeout = 30

        def _serve(self):
            try:
                length = int(self.headers.get("Content-Length") or 0)
            except ValueError:
                length = -1
            if length < 0 or length > MAX_BODY:
                return self._send(413, {"error": "too_large"})
            body = self.rfile.read(length) if length else b""
            status, payload = app.handle(self.command, self.path, self.headers.get("Authorization", ""), body)
            self._send(status, payload)

        def _send(self, status, payload):
            raw = json.dumps(payload).encode("utf-8")
            self.send_response(status)
            self.send_header("Content-Type", "application/json")
            self.send_header("Content-Length", str(len(raw)))
            self.send_header("X-Content-Type-Options", "nosniff")
            self.end_headers()
            self.wfile.write(raw)

        do_GET = do_POST = do_PUT = do_DELETE = _serve

        def log_message(self, fmt, *args):  # never write paths or headers to the console
            pass

    return ThreadingHTTPServer(("127.0.0.1", port), Handler)


def main(argv=None):
    parser = argparse.ArgumentParser(prog="jarvis_ai.server")
    parser.add_argument("--port", type=int, default=7410)
    args = parser.parse_args(argv)
    try:
        app = App(os.environ.get("JARVIS_RAG_TOKEN", ""))
    except ValueError as error:
        print(error, file=sys.stderr)
        return 2
    httpd = create(app, args.port)
    print("retrieval service on http://127.0.0.1:%d" % httpd.server_address[1])
    try:
        httpd.serve_forever()
    except KeyboardInterrupt:
        pass
    finally:
        httpd.server_close()
    return 0


if __name__ == "__main__":
    sys.exit(main())
