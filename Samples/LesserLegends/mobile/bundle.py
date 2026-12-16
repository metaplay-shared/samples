#!/usr/bin/env python3
"""Put the published web client into the store app, for one game server (docs/publishing.md, Building the store app).

  python3 mobile/bundle.py --endpoints https://<environment>-assets.<domain>/metaplay-endpoints.json
  python3 mobile/bundle.py --endpoints path/to/metaplay-endpoints.json
  python3 mobile/bundle.py --local [HOST] [--ws-port PORT] [--cdn-port PORT]

Python standard library only, like run_e2e.py.
"""

import argparse
import json
import os
import re
import shutil
import subprocess
import sys
import urllib.request
from pathlib import Path

MOBILE = Path(__file__).resolve().parent
ROOT = MOBILE.parent
WWW = MOBILE / "www"
# Where the bundle publishes the web client: a folder of its own (gitignored), so that it never replaces the publish
# the CDN deploy uploads.
PUBLISH = MOBILE / "publish"

# The app's version, for both stores. A store accepts an upload only with a build number higher than the last one, so
# raise BUILD_NUMBER for every upload, and VERSION_NAME for every release players see.
VERSION_NAME = "1.0.0"
BUILD_NUMBER = 1

# The app's id in the App Store, which the update dialog's link opens (native-shell.js reads it from APP_INFO_FILE). A
# placeholder until the App Store assigns it. Google Play's link is made from the app id in capacitor.config.ts.
APP_STORE_ID_PLACEHOLDER = "0000000000"
APP_STORE_ID = APP_STORE_ID_PLACEHOLDER

# server.errorPath in capacitor.config.ts. Its source is beside this script.
WEBVIEW_UPDATE_PAGE = "webview-update.html"

# The endpoints file's format that the SDK reads (WebClientEndpointsFile.Format).
ENDPOINTS_FORMAT = 1

# The files the app carries beside the client: its game server, its App Store id and update URL, and
# WEBVIEW_UPDATE_PAGE. The live update's manifest leaves them out, and every copy of the client takes them from the
# app's own (AppFiles in tools/LiveUpdate/LiveUpdateManifest.cs, APP_FILES in WebClient/scripts/live-update.ts).
ENDPOINTS_FILE = "metaplay-endpoints.json"
APP_INFO_FILE = "app-info.json"
# The live update's manifest, which the publish writes into its wwwroot (tools/LiveUpdate/LiveUpdateManifest.cs).
MANIFEST_FILE = "live-update.json"

# The machine running the emulator, as the Android emulator reaches it.
EMULATOR_HOST = "10.0.2.2"
# A local game server's default ports (WebClientEnvironments in the SDK).
LOCAL_WS_PORT = 9380
LOCAL_CDN_PORT = 5552

# capacitor.config.ts lets the https page load http and ws (mixed content) only when this is "1".
LOCAL_SERVER_ENV = "LL_LOCAL_SERVER"
# The platforms the bundle syncs, each on its own with PLATFORM_ENV set to its name (capacitor.config.ts).
PLATFORMS = ("android", "ios")
PLATFORM_ENV = "LL_PLATFORM"


def log(message, file=None):
    print(f"[bundle] {message}", file=file, flush=True)


def local_endpoints(host, ws_port, cdn_port):
    """The endpoints file for a game server on the developer's machine, which serves without TLS."""
    return {
        "format": ENDPOINTS_FORMAT,
        "serverHost": host,
        "serverPortForWebSocket": ws_port,
        "enableTls": False,
        "cdnBaseUrl": f"http://{host}:{cdn_port}/",
    }


def read_endpoints(source):
    """The endpoints file at a URL or a path, checked as the SDK reads it, and as a release build can use it."""
    try:
        if re.match(r"^https?://", source):
            with urllib.request.urlopen(source, timeout=30) as response:
                text = plain_body(response.read(), response.headers.get("Content-Encoding"), source).decode("utf-8")
        else:
            text = Path(source).read_text(encoding="utf-8")
    except (OSError, UnicodeDecodeError) as ex:
        # OSError covers urllib's URLError and HTTPError, a timeout, and a file that cannot be read.
        raise ValueError(f"cannot read {source}: {ex}") from None
    try:
        endpoints = json.loads(text)
    except json.JSONDecodeError as ex:
        raise ValueError(f"{source} is not JSON: {ex}") from None
    check_release_endpoints(endpoints, source)
    return endpoints


def plain_body(body, encoding, source):
    """A response's body, refused when it is sent compressed: the deploy writes the endpoints file plain, and a CDN
    serves a file in the encoding it was uploaded in, whatever the request accepts."""
    if (encoding or "identity").strip().lower() != "identity":
        raise ValueError(f"{source} is sent with Content-Encoding {encoding}: the deploy writes the endpoints file plain, "
                         "so the CDN holds a compressed copy of it from somewhere else, such as a publish that compressed it")
    return body


def check_release_endpoints(endpoints, source):
    """Refuse an endpoints file the SDK would not read, or one that needs plain http or ws, which a release lacks."""
    if not isinstance(endpoints, dict):
        raise ValueError(f"{source} is not a JSON object")
    form = endpoints.get("format")
    if type(form) is not int or form != ENDPOINTS_FORMAT:
        raise ValueError(f"{source} is in format {form!r}; the client reads format {ENDPOINTS_FORMAT}")
    if not isinstance(endpoints.get("serverHost"), str) or not endpoints["serverHost"]:
        raise ValueError(f"{source} names no serverHost")
    port = endpoints.get("serverPortForWebSocket")
    if "serverPortForWebSocket" in endpoints and (type(port) is not int or not 1 <= port <= 65535):
        raise ValueError(f"{source} gives serverPortForWebSocket {port!r}, which is no port")
    if "enableTls" in endpoints and endpoints["enableTls"] is not True:
        raise ValueError(f"{source} gives enableTls {endpoints['enableTls']!r}; a release build reaches its game server "
                         "over TLS only (use --local)")
    for name, required in (("cdnBaseUrl", True), ("publicWebApiUrl", False)):
        value = endpoints.get(name)
        if (required or name in endpoints) and not (isinstance(value, str) and value.startswith("https://")):
            raise ValueError(f"{source} gives no https {name}; a release build loads nothing over plain http")


def publish_web_client():
    """A clean Release publish of the web client, as the CDN deploy's (docs/publishing.md), into the bundle's own
    folder. It leaves out the compressed copies a CDN publish writes next to each file: the app's web view serves the
    files itself, and needs only the plain ones."""
    if PUBLISH.exists():
        shutil.rmtree(PUBLISH)
    command = ["dotnet", "publish", str(ROOT / "WebClient"), "-c", "Release", "-o", str(PUBLISH),
               "-p:CompressionEnabled=false"]
    log(" ".join(command))
    subprocess.run(command, cwd=ROOT, check=True)


def copy_web_client(wwwroot, www):
    """Replace www with the published wwwroot. The copy includes the live update's manifest, by which the app knows the
    version it carries."""
    for name in ("index.html", MANIFEST_FILE):
        if not (wwwroot / name).is_file():
            raise FileNotFoundError(
                f"{wwwroot} holds no {name}: publish the web client first (run without --no-publish)")
    if www.exists():
        shutil.rmtree(www)
    shutil.copytree(wwwroot, www)


def check_min_app_build(www, build_number):
    """Refuse a client that needs a newer build of the app than the one being built (minAppBuild in its live update
    manifest, LiveUpdateMinAppBuild in WebClient.csproj): the app would show "Update the app" in place of starting it.
    Checked on the publish, before www is replaced. A publish with no manifest is left to copy_web_client to report."""
    manifest = www / MANIFEST_FILE
    if not manifest.is_file():
        return
    min_app_build = json.loads(manifest.read_text(encoding="utf-8"))["minAppBuild"]
    if min_app_build > build_number:
        raise ValueError(f"the web client needs app build {min_app_build} or later (LiveUpdateMinAppBuild in "
                         f"WebClient/WebClient.csproj), and BUILD_NUMBER is {build_number}: raise BUILD_NUMBER")


def write_json(path, value):
    path.write_text(json.dumps(value, indent=2) + "\n", encoding="utf-8")


def update_url_of(endpoints_source):
    """Where the app checks for a newer client: next to the endpoints file, when it was given by its URL on the CDN."""
    if re.match(r"^https?://", endpoints_source):
        return endpoints_source.rsplit("/", 1)[0] + "/"
    return None


def resolve_update_url(args, local):
    """Where the app checks for a newer client: --update-url, or next to an --endpoints URL. None when there is neither,
    and the app runs the client it carries. Refuses one that is not an http or https URL, and a release build refuses one
    over plain http."""
    source = "--update-url" if args.update_url else "the update URL next to --endpoints"
    update_url = args.update_url or (None if local else update_url_of(args.endpoints))
    if not update_url:
        return None
    if not re.match(r"^https?://", update_url):
        raise ValueError(f"{source} {update_url} is not an http or https URL")
    if not update_url.endswith("/"):
        update_url += "/"
    if not local and not update_url.startswith("https://"):
        raise ValueError(f"{source} {update_url} is not https; a release build loads nothing over plain http: "
                         f"give an https --update-url")
    return update_url


def write_app_files(www, endpoints, update_url):
    """The files the app carries beside the client: its game server, its App Store id and where it checks for a newer
    client (none: the app runs the client it carries)."""
    write_json(www / ENDPOINTS_FILE, endpoints)
    app_info = {"appStoreId": APP_STORE_ID}
    if update_url:
        app_info["liveUpdateUrl"] = update_url
    write_json(www / APP_INFO_FILE, app_info)
    shutil.copyfile(MOBILE / WEBVIEW_UPDATE_PAGE, www / WEBVIEW_UPDATE_PAGE)


def apply_version(mobile, version_name, build_number):
    """Set the app's version in the Android and iOS projects, which keep it in their own files."""
    replace_in(mobile / "android" / "app" / "build.gradle", [
        (r"versionCode \d+", f"versionCode {build_number}"),
        (r'versionName "[^"]*"', f'versionName "{version_name}"'),
    ])
    replace_in(mobile / "ios" / "App" / "App.xcodeproj" / "project.pbxproj", [
        (r"CURRENT_PROJECT_VERSION = [^;]+;", f"CURRENT_PROJECT_VERSION = {build_number};"),
        (r"MARKETING_VERSION = [^;]+;", f"MARKETING_VERSION = {version_name};"),
    ])


def replace_in(path, rules):
    original = path.read_text(encoding="utf-8")
    text = original
    for pattern, replacement in rules:
        text, count = re.subn(pattern, replacement, text)
        if count == 0:
            raise ValueError(f"{path} has no {pattern!r} to set")
    if text != original:
        path.write_text(text, encoding="utf-8")


def sync_env(local, platform):
    """The environment `npx cap sync <platform>` runs in: LL_LOCAL_SERVER is set for a local build, and removed
    otherwise, and LL_PLATFORM names the platform, for the settings of capacitor.config.ts that differ between them."""
    env = dict(os.environ)
    env.pop(LOCAL_SERVER_ENV, None)
    if local:
        env[LOCAL_SERVER_ENV] = "1"
    env[PLATFORM_ENV] = platform
    return env


def sync(local):
    """Sync each platform on its own, as capacitor.config.ts gives each its own settings."""
    for platform in PLATFORMS:
        log(f"npx cap sync {platform}" + (" (local game server: mixed content allowed)" if local else ""))
        subprocess.run(["npx", "cap", "sync", platform], cwd=MOBILE, env=sync_env(local, platform), check=True,
                       shell=(os.name == "nt"))


def app_store_warning(local, app_store_id):
    """The warning for a bundle meant for players whose update dialog would open no App Store page, or None. An
    Android-only release is fine with the placeholder, so this only warns."""
    if local or app_store_id != APP_STORE_ID_PLACEHOLDER:
        return None
    return (f"APP_STORE_ID in bundle.py is the placeholder {APP_STORE_ID_PLACEHOLDER}: in an iOS build, the update "
            "dialog's Update opens no App Store page. Set it before an App Store release.")


def size_mb(path):
    return sum(f.stat().st_size for f in path.rglob("*") if f.is_file()) / 1e6


def parse_args(argv):
    parser = argparse.ArgumentParser(description=__doc__.split("\n\n")[0])
    target = parser.add_mutually_exclusive_group(required=True)
    target.add_argument("--endpoints", metavar="URL_OR_FILE",
                        help="the endpoints file a web client deploy wrote to the environment's CDN")
    target.add_argument("--local", nargs="?", const=EMULATOR_HOST, metavar="HOST",
                        help=f"a game server on this machine, reached at HOST (default {EMULATOR_HOST}, the emulator's)")
    parser.add_argument("--ws-port", type=int,
                        help=f"with --local: the game server's WebSocket port (default {LOCAL_WS_PORT})")
    parser.add_argument("--cdn-port", type=int, help=f"with --local: the game server's CDN port (default {LOCAL_CDN_PORT})")
    parser.add_argument("--update-url", metavar="URL",
                        help="where the deployed web client is, which the app checks for a newer client on every start "
                             "(default: the directory of an --endpoints URL; none for a file or --local)")
    parser.add_argument("--no-publish", action="store_true",
                        help=f"use the web client that an earlier run published into {PUBLISH.relative_to(ROOT)}")
    args = parser.parse_args(argv)
    if args.local is None and (args.ws_port is not None or args.cdn_port is not None):
        parser.error("--ws-port and --cdn-port are for --local only: an endpoints file names its own ports")
    if args.ws_port is None:
        args.ws_port = LOCAL_WS_PORT
    if args.cdn_port is None:
        args.cdn_port = LOCAL_CDN_PORT
    return args


def main(argv):
    args = parse_args(argv)
    local = args.local is not None
    endpoints = local_endpoints(args.local, args.ws_port, args.cdn_port) if local else read_endpoints(args.endpoints)
    update_url = resolve_update_url(args, local)
    warning = app_store_warning(local, APP_STORE_ID)
    if warning:
        log(f"warning: {warning}", file=sys.stderr)

    if not args.no_publish:
        publish_web_client()
    check_min_app_build(PUBLISH / "wwwroot", BUILD_NUMBER)
    copy_web_client(PUBLISH / "wwwroot", WWW)
    write_app_files(WWW, endpoints, update_url)
    apply_version(MOBILE, VERSION_NAME, BUILD_NUMBER)
    sync(local)
    log(f"www: {size_mb(WWW):.1f} MB, game server {endpoints['serverHost']}, version {VERSION_NAME} ({BUILD_NUMBER}), "
        f"{f'updates from {update_url}' if update_url else 'runs the client it carries and never updates it'}")


def run(argv):
    """main, with a failure reported in one line and exit code 1 rather than a traceback."""
    try:
        main(argv)
    except (ValueError, OSError, subprocess.CalledProcessError) as ex:
        log(str(ex), file=sys.stderr)
        return 1
    return 0


if __name__ == "__main__":
    sys.exit(run(sys.argv[1:]))
