#!/usr/bin/env python3
"""Serve the game for people to play: the stack `run_e2e.py` serves, with bots playing on it.

  python3 serve.py                 Build, start the game server and the web client on free ports with the shipped
                                   options, start the bots, and print the URL to open.
  python3 serve.py --bots 4        The same with another number of bots. 0 starts none.
  python3 serve.py --trimmed       Arguments this script does not know go to `run_e2e.py` (see its --help).
  python3 serve.py --stop          Stop the bots and the stack.

One bot always waits in the co-op queue, at an island on the Sea Chart, so a player who presses Play or Join is paired
with it at once. A second bot stands by and takes its place, and the others play solo battles, which the chart shows
(`BotPlay:KeepOneWaiting`, Backend/BotClient/BotPlayOptions.cs). The default is 9 bots. They play at a person's pace.
Because a bot is always first in the queue, two players who search are each paired with a bot, not with each other.

Starting again replaces the stack and the bots that this checkout served before. Stop with this script:
`run_e2e.py --stop` stops the stack and leaves the bots running. The path of the bots' log is printed at start.
"""

import argparse
import json
import os
import subprocess
import sys

import run_e2e

HERE = os.path.dirname(os.path.abspath(__file__))
BOT_PROJECT = os.path.join(HERE, "Backend", "BotClient")
DEFAULT_BOTS = 9
# How the served bots play: one always waits in the co-op queue for a player (Backend/BotClient/BotPlayOptions.cs).
SERVED_PLAY = ["--BotPlay:KeepOneWaiting=true"]


def bots_dir():
    # Next to the stack's own state directory, not in it: stopping the stack deletes that one.
    return run_e2e.state_dir(HERE) + "-bots"


def stop_bots():
    record = os.path.join(bots_dir(), "pid")
    if not os.path.isfile(record):
        return
    try:
        with open(record) as f:
            saved = json.load(f)
        # A recycled process id is left alone: only the process this script started is stopped.
        if run_e2e.read_process_identity(saved["pid"]) == saved["identity"]:
            run_e2e.kill_tree(saved["pid"])
            print("serve.py: stopped the bots")
    except (OSError, ValueError, KeyError):
        pass
    os.remove(record)


def build_bots(env):
    # Built before anything starts, as the stack is: `dotnet run` would otherwise build while the server runs.
    build = subprocess.run(["dotnet", "build", BOT_PROJECT, "--nologo", "-v", "quiet"], env=env)
    if build.returncode != 0:
        sys.exit("serve.py: the bot client did not build")


def start_bots(count, env, play=SERVED_PLAY):
    """Start `count` bots against the stack this checkout serves. `play` is the bots' BotPlay options."""
    with open(os.path.join(run_e2e.state_dir(HERE), "ports")) as f:
        ports = json.load(f)

    os.makedirs(bots_dir(), exist_ok=True)
    log_path = os.path.join(bots_dir(), "bots.log")
    command = ["dotnet", "run", "--no-build", "--",
               "-MaxBots=%d" % count,
               *play,
               # A bot's session ends, and the bot leaves its battle, after half to one and a half times this. The
               # waiting bot may wait long before a player joins it, so the sessions outlast a day of serving.
               "-ExpectedSessionDuration=7.00:00:00",
               "--Bot:ServerPort=%d" % ports["CLIENT_TCP"],
               "--Bot:CdnBaseUrl=http://localhost:%d/" % ports["CDN"]]
    with open(log_path, "w") as log:
        # Its own process group, so stopping it also stops the app that `dotnet run` starts.
        group = {"creationflags": subprocess.CREATE_NEW_PROCESS_GROUP} if run_e2e.IS_WINDOWS else {"start_new_session": True}
        bots = subprocess.Popen(command, cwd=BOT_PROJECT, stdout=log, stderr=subprocess.STDOUT, stdin=subprocess.DEVNULL, env=env, **group)
    with open(os.path.join(bots_dir(), "pid"), "w") as f:
        json.dump({"pid": bots.pid, "identity": run_e2e.read_process_identity(bots.pid)}, f)
    print("serve.py: %d bots playing (log: %s)" % (count, log_path))


def main():
    parser = argparse.ArgumentParser(description="Serve the game with bots playing on it.", add_help=False)
    parser.add_argument("--bots", type=int, default=DEFAULT_BOTS)
    parser.add_argument("--stop", action="store_true")
    parser.add_argument("-h", "--help", action="store_true")
    options, harness_args = parser.parse_known_args()
    if options.help:
        print(__doc__)
        return 0

    harness = [sys.executable, os.path.join(HERE, "run_e2e.py")]
    stop_bots()
    if options.stop:
        return subprocess.run(harness + ["--stop"]).returncode

    # The harness's environment for a child: a Metaplay process reads each METAPLAY_* variable as an option.
    env = run_e2e.child_environment()
    if options.bots > 0:
        build_bots(env)

    # The stack without the tests, and without the options the tests shorten the server's waits with.
    served = subprocess.run(harness + ["--no-test", "--plain-server"] + harness_args)
    if served.returncode != 0:
        return served.returncode
    if options.bots > 0:
        start_bots(options.bots, env)
    with open(os.path.join(run_e2e.state_dir(HERE), "url")) as f:
        print("serve.py: open %s" % f.read().strip())
    print("serve.py: `python3 serve.py --stop` stops the bots and the stack")
    return 0


if __name__ == "__main__":
    sys.exit(main())
