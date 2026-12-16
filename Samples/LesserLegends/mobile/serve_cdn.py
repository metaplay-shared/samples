#!/usr/bin/env python3
"""Serve a published web client as the environment's CDN serves it after `metaplay deploy webclient`, for trying the
store app's live update against it (docs/publishing.md, Trying the live update).

  python3 mobile/serve_cdn.py [--wwwroot DIR] [--port PORT] [--cors]

The CDN cannot pick an encoding per request: a file with a Brotli copy is served as those bytes under the plain name,
with Content-Encoding br, to every client, and the gzip copies are not uploaded. The one exception is the live update's
manifest, which the deploy uploads gzip-compressed (metaplay-project.yaml). The live update depends on this, so this
serves run_e2e.py's static file server with that choice in place of `--serve-static`'s, which picks an encoding by
Accept-Encoding.

No response carries CORS headers unless --cors is given, as the app must work whether or not the CDN sends them: it
makes its requests to the CDN itself rather than through the web view (native-shell.js). Python standard library only.
"""

import argparse
import os
import sys
from pathlib import Path

import bundle

sys.path.insert(0, str(bundle.ROOT))
import run_e2e

# The compressed copies a publish writes next to each file, which the deploy does not upload under their own names.
COMPRESSED_SUFFIXES = (".br", ".gz")
CDN_WWWROOT = bundle.ROOT / "WebClient" / "bin" / "Release" / "net10.0-browser" / "publish" / "wwwroot"


class CdnHandler(run_e2e.StaticHandler):
    """run_e2e.py's static file server, serving a file's Brotli copy whenever it has one, and the manifest's gzip copy,
    never the compressed copies by their own names, and no page for a missing file."""

    def resolve(self, url_path):
        # The CDN serves files only: a missing one is a 404, never index.html.
        relative = super().resolve(url_path)
        if relative is None or relative.endswith(COMPRESSED_SUFFIXES):
            return None
        # The static server answers a path with no extension with index.html, as a client-side route.
        if relative == "index.html" and url_path.strip("/") not in ("", "index.html"):
            return None
        return relative if os.path.isfile(os.path.join(self.server.wwwroot, relative)) else None

    def negotiate(self, relative):
        path = os.path.join(self.server.wwwroot, relative)
        encoding, suffix = ("gzip", ".gz") if relative == bundle.MANIFEST_FILE else ("br", ".br")
        return (encoding, path + suffix) if os.path.isfile(path + suffix) else (None, path)

    def end_headers(self):
        if self.server.cors:
            self.send_header("Access-Control-Allow-Origin", "*")
        super().end_headers()


def main(argv):
    parser = argparse.ArgumentParser(description=__doc__.split("\n\n")[0])
    parser.add_argument("--wwwroot", type=Path, default=CDN_WWWROOT,
                        help=f"the published wwwroot (default {CDN_WWWROOT.relative_to(bundle.ROOT)})")
    parser.add_argument("--port", type=int, default=8790)
    parser.add_argument("--cors", action="store_true", help="allow any origin (Access-Control-Allow-Origin: *)")
    args = parser.parse_args(argv)
    root = args.wwwroot.resolve()
    if not (root / bundle.MANIFEST_FILE).is_file():
        print(f"[serve-cdn] {root} has no {bundle.MANIFEST_FILE}: publish the web client first", file=sys.stderr)
        return 1
    print(f"[serve-cdn] {root} at http://0.0.0.0:{args.port}/ (the emulator reaches it at http://10.0.2.2:{args.port}/)",
          flush=True)
    server = run_e2e.StaticServer(("0.0.0.0", args.port), CdnHandler)
    server.wwwroot = str(root)
    server.cors = args.cors
    server.serve_forever()


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
