"""Unit tests of bundle.py: python3 -m unittest discover -s mobile

What the bundle puts in www, the endpoints file it writes or accepts, where the app checks for a newer client, how a
failed read of the endpoints ends the run, the page for a WebView too old for the game, the arguments it refuses, the App
Store id warning, the app version it sets, that only a local build lets the page load http and ws, and that the live
update's plugin contacts no service of its own. Nothing here publishes the client or runs Gradle.
"""

import contextlib
import functools
import io
import json
import os
import shutil
import subprocess
import sys
import tempfile
import unittest
import urllib.error
from pathlib import Path
from unittest import mock

sys.path.insert(0, str(Path(__file__).resolve().parent))
import bundle  # noqa: E402

MOBILE = bundle.MOBILE


def http_response(body, encoding=None):
    """What urllib.request.urlopen gives for an answer with this body and Content-Encoding."""
    response = mock.MagicMock()
    response.__enter__.return_value.read.return_value = body
    response.__enter__.return_value.headers = {"Content-Encoding": encoding} if encoding else {}
    return response


class CopyWebClientTests(unittest.TestCase):
    def test_replaces_www_with_the_published_client(self):
        with tempfile.TemporaryDirectory() as tmp:
            wwwroot = Path(tmp) / "wwwroot"
            files = ["index.html", "live-update.json", "app.css", "_framework/dotnet.js", "GameConfig/SharedGameConfig.mpa"]
            for name in files:
                (wwwroot / name).parent.mkdir(parents=True, exist_ok=True)
                (wwwroot / name).write_text(name)
            www = Path(tmp) / "www"
            (www / "stale").mkdir(parents=True)
            (www / "stale" / "old.js").write_text("left from an earlier bundle")

            bundle.copy_web_client(wwwroot, www)

            copied = sorted(p.relative_to(www).as_posix() for p in www.rglob("*") if p.is_file())
            self.assertEqual(copied, sorted(files))

    def test_refuses_a_directory_with_no_published_client_or_no_live_update_manifest(self):
        with tempfile.TemporaryDirectory() as tmp:
            with self.assertRaises(FileNotFoundError):
                bundle.copy_web_client(Path(tmp), Path(tmp) / "www")
            (Path(tmp) / "index.html").write_text("client")
            with self.assertRaisesRegex(FileNotFoundError, "live-update.json"):
                bundle.copy_web_client(Path(tmp), Path(tmp) / "www")


class EndpointsTests(unittest.TestCase):
    def test_a_local_build_writes_an_endpoints_file_without_tls(self):
        endpoints = bundle.local_endpoints("10.0.2.2", 41000, 41001)
        with tempfile.TemporaryDirectory() as tmp:
            bundle.write_app_files(Path(tmp), endpoints, None)
            written = json.loads((Path(tmp) / "metaplay-endpoints.json").read_text())
        self.assertEqual(written, endpoints)
        self.assertIs(written["enableTls"], False)

    def test_a_deployed_endpoints_file_is_used_as_it_is(self):
        # The example in the SDK's documentation of the file a web client deploy writes.
        deployed = {"format": 1, "serverHost": "mygame-develop.p1.metaplay.io", "enableTls": True,
                    "cdnBaseUrl": "https://mygame-develop-assets.p1.metaplay.io/"}
        with tempfile.TemporaryDirectory() as tmp:
            path = Path(tmp) / "metaplay-endpoints.json"
            path.write_text(json.dumps(deployed))
            self.assertEqual(bundle.read_endpoints(str(path)), deployed)

    def test_a_deployed_endpoints_file_is_read_from_its_url_when_sent_plain(self):
        url = "https://cdn.example.com/metaplay-endpoints.json"
        deployed = {"format": 1, "serverHost": "game.example.com", "cdnBaseUrl": "https://cdn.example.com/"}
        for encoding in (None, "identity"):
            with self.subTest(encoding=encoding), \
                    mock.patch("urllib.request.urlopen", return_value=http_response(json.dumps(deployed).encode(), encoding)):
                self.assertEqual(bundle.read_endpoints(url), deployed)

    def test_a_release_refuses_a_file_the_client_cannot_use_or_that_needs_plain_http(self):
        good = {"format": 1, "serverHost": "game.example.com", "cdnBaseUrl": "https://cdn.example.com/"}
        refused = {
            "another format": {**good, "format": 2},
            "a format that is no integer": {**good, "format": True},
            "a port that is no integer": {**good, "serverPortForWebSocket": "443"},
            "a port out of range": {**good, "serverPortForWebSocket": 70000},
            "TLS neither on nor off": {**good, "enableTls": "false"},
            "no server host": {k: v for k, v in good.items() if k != "serverHost"},
            "no CDN": {**good, "cdnBaseUrl": ""},
            "TLS off": {**good, "enableTls": False},
            "a CDN over http": {**good, "cdnBaseUrl": "http://cdn.example.com/"},
            "a web API over http": {**good, "publicWebApiUrl": "http://api.example.com/"},
            "not an object": [good],
        }
        bundle.check_release_endpoints(good, "good")
        bundle.check_release_endpoints({**good, "enableTls": True, "serverPortForWebSocket": 443}, "good with TLS and a port")
        for what, endpoints in refused.items():
            with self.subTest(what), self.assertRaises(ValueError):
                bundle.check_release_endpoints(endpoints, what)


class LiveUpdateTests(unittest.TestCase):
    def test_the_app_checks_for_updates_next_to_the_deployed_endpoints_file(self):
        self.assertEqual(bundle.update_url_of("https://game-assets.example.com/metaplay-endpoints.json"),
                         "https://game-assets.example.com/")
        self.assertIsNone(bundle.update_url_of("path/to/metaplay-endpoints.json"))

    def test_the_app_carries_its_update_url(self):
        with tempfile.TemporaryDirectory() as tmp:
            www = Path(tmp)
            bundle.write_app_files(www, bundle.local_endpoints("10.0.2.2", 1, 2), "http://10.0.2.2:8790/")
            self.assertEqual(json.loads((www / "app-info.json").read_text())["liveUpdateUrl"], "http://10.0.2.2:8790/")

            bundle.write_app_files(www, bundle.local_endpoints("10.0.2.2", 1, 2), None)
            self.assertNotIn("liveUpdateUrl", json.loads((www / "app-info.json").read_text()))

    def test_the_update_url_ends_in_a_slash_and_a_release_refuses_one_over_plain_http(self):
        def resolve(*argv):
            args = bundle.parse_args(list(argv))
            return bundle.resolve_update_url(args, local=args.local is not None)

        self.assertEqual(resolve("--endpoints", "e.json", "--update-url", "https://cdn.example.com/x"),
                         "https://cdn.example.com/x/")
        self.assertEqual(resolve("--local", "--update-url", "http://10.0.2.2:8790"), "http://10.0.2.2:8790/")
        self.assertIsNone(resolve("--local"))
        with self.assertRaises(ValueError):
            resolve("--endpoints", "e.json", "--update-url", "http://cdn.example.com/")
        with self.assertRaisesRegex(ValueError, "not an http or https URL"):
            resolve("--local", "--update-url", "10.0.2.2:8790")


class MinAppBuildTests(unittest.TestCase):
    def test_refuses_a_client_that_needs_a_newer_app_build_than_the_one_built(self):
        with tempfile.TemporaryDirectory() as tmp:
            www = Path(tmp)
            (www / "live-update.json").write_text(json.dumps({"minAppBuild": 3}))
            bundle.check_min_app_build(www, 3)
            with self.assertRaisesRegex(ValueError, "BUILD_NUMBER"):
                bundle.check_min_app_build(www, 2)


class WebViewUpdatePageTests(unittest.TestCase):
    def test_the_bundle_puts_the_page_into_www(self):
        with tempfile.TemporaryDirectory() as tmp:
            bundle.write_app_files(Path(tmp), bundle.local_endpoints("10.0.2.2", 41000, 41001), None)
            written = (Path(tmp) / bundle.WEBVIEW_UPDATE_PAGE).read_text(encoding="utf-8")
        self.assertEqual(written, (MOBILE / bundle.WEBVIEW_UPDATE_PAGE).read_text(encoding="utf-8"))

    @unittest.skipUnless((MOBILE / "node_modules" / "@capacitor" / "cli").is_dir(), "needs npm install in mobile/")
    def test_the_capacitor_config_shows_the_page_for_a_webview_below_the_floor(self):
        config = MixedContentTests.capacitor_config(local=False)
        self.assertEqual(config["server"]["errorPath"], bundle.WEBVIEW_UPDATE_PAGE)
        self.assertIn("minWebViewVersion", config["android"])


class FailedReadTests(unittest.TestCase):
    def test_an_endpoints_file_that_cannot_be_read_ends_the_run_with_one_line_and_exit_code_1(self):
        url = "https://cdn.example.com/metaplay-endpoints.json"
        failures = {
            "no connection": urllib.error.URLError("Name or service not known"),
            "an HTTP error": urllib.error.HTTPError(url, 404, "Not Found", {}, None),
            "a timeout": TimeoutError("timed out"),
            "not UTF-8": http_response(b"\xff\xfe"),
            "not JSON": http_response(b"<html>"),
            # An endpoints file the CDN serves Brotli-compressed, which the deploy never writes.
            "Brotli": http_response(b"\x3b", "br"),
        }
        for what, failure in failures.items():
            with self.subTest(what):
                stderr = io.StringIO()
                with mock.patch("urllib.request.urlopen", side_effect=[failure]), \
                        mock.patch.object(bundle, "publish_web_client") as publish, \
                        contextlib.redirect_stderr(stderr):
                    self.assertEqual(bundle.run(["--endpoints", url]), 1)
                publish.assert_not_called()
                self.assertTrue(stderr.getvalue().startswith("[bundle] "), stderr.getvalue())
                self.assertNotIn("Traceback", stderr.getvalue())


class ArgumentTests(unittest.TestCase):
    def test_the_ports_are_refused_without_local(self):
        for flag in ("--ws-port", "--cdn-port"):
            with self.subTest(flag), contextlib.redirect_stderr(io.StringIO()), self.assertRaises(SystemExit):
                bundle.parse_args(["--endpoints", "endpoints.json", flag, "1234"])

    def test_a_local_build_takes_the_ports_or_the_defaults(self):
        given = bundle.parse_args(["--local", "--ws-port", "41000", "--cdn-port", "41001"])
        self.assertEqual((given.ws_port, given.cdn_port), (41000, 41001))
        default = bundle.parse_args(["--local"])
        self.assertEqual((default.ws_port, default.cdn_port), (bundle.LOCAL_WS_PORT, bundle.LOCAL_CDN_PORT))


class AppStoreIdTests(unittest.TestCase):
    def test_warns_of_the_placeholder_only_in_a_bundle_for_an_environment(self):
        self.assertIsNotNone(bundle.app_store_warning(local=False, app_store_id=bundle.APP_STORE_ID_PLACEHOLDER))
        self.assertIsNone(bundle.app_store_warning(local=True, app_store_id=bundle.APP_STORE_ID_PLACEHOLDER))
        self.assertIsNone(bundle.app_store_warning(local=False, app_store_id="1234567890"))


class VersionTests(unittest.TestCase):
    def test_sets_the_version_in_both_native_projects(self):
        with tempfile.TemporaryDirectory() as tmp:
            mobile = Path(tmp)
            gradle = mobile / "android" / "app" / "build.gradle"
            pbxproj = mobile / "ios" / "App" / "App.xcodeproj" / "project.pbxproj"
            for path in (gradle, pbxproj):
                path.parent.mkdir(parents=True)
                shutil.copy(MOBILE / path.relative_to(mobile), path)

            bundle.apply_version(mobile, "2.3.4", 57)

            self.assertIn("versionCode 57\n", gradle.read_text())
            self.assertIn('versionName "2.3.4"\n', gradle.read_text())
            ios = pbxproj.read_text()
            self.assertEqual(ios.count("CURRENT_PROJECT_VERSION = 57;"), 2, "both the Debug and Release configurations")
            self.assertEqual(ios.count("MARKETING_VERSION = 2.3.4;"), 2, "both the Debug and Release configurations")


class MixedContentTests(unittest.TestCase):
    def test_only_a_local_build_runs_the_sync_with_mixed_content_allowed(self):
        with mock.patch.dict(os.environ, {bundle.LOCAL_SERVER_ENV: "1"}):
            self.assertNotIn(bundle.LOCAL_SERVER_ENV, bundle.sync_env(local=False, platform="android"))
        with mock.patch.dict(os.environ):
            os.environ.pop(bundle.LOCAL_SERVER_ENV, None)
            self.assertEqual(bundle.sync_env(local=True, platform="android")[bundle.LOCAL_SERVER_ENV], "1")
        # Each platform syncs with its own name set, for the settings capacitor.config.ts gives each.
        self.assertEqual(bundle.sync_env(local=False, platform="ios")[bundle.PLATFORM_ENV], "ios")

    @unittest.skipUnless((MOBILE / "node_modules" / "@capacitor" / "cli").is_dir(), "needs npm install in mobile/")
    def test_the_capacitor_config_allows_mixed_content_only_in_a_local_build_and_never_cleartext(self):
        # Plain http and ws are allowed by the debug build's network security config, never by the Capacitor config,
        # whose `cleartext` the sync would write into the committed Android project.
        release = self.capacitor_config(local=False)
        local = self.capacitor_config(local=True)

        self.assertIs(release["android"]["allowMixedContent"], False)
        self.assertEqual(release["server"]["androidScheme"], "https")
        self.assertIs(local["android"]["allowMixedContent"], True)
        for config in (release, local):
            self.assertNotIn("cleartext", config["server"])
        # The live update's plugin fetches over https only, except from a local build's stand-in for the CDN.
        self.assertIs(release["plugins"]["CapacitorUpdater"]["httpsOnly"], True)
        self.assertIs(local["plugins"]["CapacitorUpdater"]["httpsOnly"], False)

    @unittest.skipUnless((MOBILE / "node_modules" / "@capacitor" / "cli").is_dir(), "needs npm install in mobile/")
    def test_the_live_update_plugin_contacts_no_service_of_its_own(self):
        # Left out, each of these defaults to Capgo's service: its update checks, statistics and channels.
        updater = self.capacitor_config(local=False)["plugins"]["CapacitorUpdater"]
        self.assertIs(updater["autoUpdate"], False)
        for url in ("updateUrl", "statsUrl", "channelUrl"):
            self.assertEqual(updater[url], "", url)

    @staticmethod
    @functools.cache
    def capacitor_config(local, platform="android"):
        """capacitor.config.ts as `npx cap sync <platform>` evaluates it, with bundle.py's environment. Each evaluation
        starts Node, so the tests share one per value of `local` and `platform`."""
        output = subprocess.run(["npx", "cap", "config", "--json"], cwd=MOBILE, env=bundle.sync_env(local, platform),
                                check=True, capture_output=True, text=True, shell=(os.name == "nt")).stdout
        return json.loads(output)["app"]["extConfig"]


if __name__ == "__main__":
    unittest.main()
