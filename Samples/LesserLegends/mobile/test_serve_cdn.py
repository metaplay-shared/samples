"""Unit tests of serve_cdn.py: python3 -m unittest discover -s mobile

Which copy of a file the stand-in for the CDN serves, that it sends CORS headers only when asked, and that it serves
files only.
"""

import tempfile
import threading
import types
import unittest
import urllib.request
from pathlib import Path

import serve_cdn


class NegotiateTests(unittest.TestCase):
    def test_serves_the_copy_the_deploy_uploads_to_every_client(self):
        with tempfile.TemporaryDirectory() as tmp:
            for name in ("a.wasm", "a.wasm.br", "a.png", "live-update.json", "live-update.json.gz"):
                (Path(tmp) / name).write_text(name)

            def negotiate(relative, accept_encoding):
                handler = serve_cdn.CdnHandler.__new__(serve_cdn.CdnHandler)
                handler.server = types.SimpleNamespace(wwwroot=tmp)
                handler.headers = {"Accept-Encoding": accept_encoding} if accept_encoding else {}
                encoding, path = handler.negotiate(relative)
                return encoding, Path(path).name

            for accept_encoding in (None, "gzip", "gzip, deflate, br"):
                with self.subTest(accept_encoding):
                    self.assertEqual(negotiate("a.wasm", accept_encoding), ("br", "a.wasm.br"))
                    self.assertEqual(negotiate("a.png", accept_encoding), (None, "a.png"))
                    self.assertEqual(negotiate("live-update.json", accept_encoding), ("gzip", "live-update.json.gz"))


class CorsTests(unittest.TestCase):
    def test_allows_any_origin_only_when_asked(self):
        with tempfile.TemporaryDirectory() as tmp:
            (Path(tmp) / "index.html").write_text("index")
            for cors in (False, True):
                with self.subTest(cors=cors):
                    server = serve_cdn.run_e2e.StaticServer(("127.0.0.1", 0), serve_cdn.CdnHandler)
                    server.wwwroot, server.cors = tmp, cors
                    thread = threading.Thread(target=server.serve_forever, daemon=True)
                    thread.start()
                    try:
                        request = urllib.request.Request(f"http://127.0.0.1:{server.server_address[1]}/index.html",
                                                         headers={"Origin": "https://localhost"})
                        with urllib.request.urlopen(request, timeout=10) as response:
                            allowed = response.headers.get("Access-Control-Allow-Origin")
                    finally:
                        server.shutdown()
                        server.server_close()
                    self.assertEqual(allowed, "*" if cors else None)


class ResolveTests(unittest.TestCase):
    def test_serves_files_only_and_no_page_for_a_missing_path(self):
        with tempfile.TemporaryDirectory() as tmp:
            for name in ("index.html", "a.wasm", "a.wasm.br"):
                (Path(tmp) / name).write_text(name)
            handler = serve_cdn.CdnHandler.__new__(serve_cdn.CdnHandler)
            handler.server = types.SimpleNamespace(wwwroot=tmp)

            self.assertEqual(handler.resolve("/"), "index.html")
            self.assertEqual(handler.resolve("/index.html"), "index.html")
            self.assertEqual(handler.resolve("/a.wasm"), "a.wasm")
            for missing in ("/a.wasm.br", "/missing.js", "/some/route"):
                self.assertIsNone(handler.resolve(missing), missing)


if __name__ == "__main__":
    unittest.main()
