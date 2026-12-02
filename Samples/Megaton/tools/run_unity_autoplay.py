#!/usr/bin/env python3
"""TEST CODE. Run the autoplay end-to-end tests of the Unity client (ClientTesting/README.md).

The tests are the Unity cases of WebClient.Tests' AutoplayTests and AutoplayReconnectTests, and the mixed match, which
the Unity client plays with the web client. This script runs them through run_e2e.py with the Unity client required,
so they fail rather than skip when the client cannot run.

Usage, from anywhere:
  python3 tools/run_unity_autoplay.py [--client-build PATH] [--output DIR]

  --client-build  The executable of a development player built from UnityClient/ that connects to the 'localhost'
                  environment. Defaults to $E2E_UNITY_CLIENT. CI builds one with GameCI and passes it here.
  --output        Where the harness keeps its logs and the clients' output (default: $E2E_OUTPUT_DIR, or a
                  temporary directory that is deleted when the tests pass).
"""

import argparse
import os
import subprocess
import sys

SAMPLE_DIR = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--client-build", default=os.environ.get("E2E_UNITY_CLIENT"))
    parser.add_argument("--output", default=os.environ.get("E2E_OUTPUT_DIR"))
    args = parser.parse_args()
    if not args.client_build:
        parser.error("no Unity client: pass --client-build or set E2E_UNITY_CLIENT (UnityClient/README.md says how to build one)")

    env = dict(os.environ)
    env["E2E_UNITY_CLIENT"] = os.path.abspath(args.client_build)
    env["E2E_REQUIRE_CLIENTS"] = "web,unity"
    argv = [sys.executable, "-u", os.path.join(SAMPLE_DIR, "run_e2e.py"), "--filter", "FullyQualifiedName~Autoplay&(Name~unity|Name~MixedMatch)"]
    if args.output:
        argv += ["--output-dir", os.path.abspath(args.output)]
    return subprocess.run(argv, cwd=SAMPLE_DIR, env=env).returncode


if __name__ == "__main__":
    sys.exit(main())
