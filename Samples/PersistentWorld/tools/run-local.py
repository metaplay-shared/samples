#!/usr/bin/env python3
"""Run the game locally to play with and look at: the game server, its LiveOps Dashboard, the web client, and bots.

It brings up the E2E harness's stack (run_e2e.py --no-test, as e2e.toml sets it up), which builds the server, the web
client, the bot client and the dashboard, gives every listener a free port and serves the dashboard's build on the
server's admin port. The server's direct UDP transport is off there, so that the bots' world traffic takes the path a
browser's does (a browser can't use UDP). Unlike the test suite's stack, the server runs on the game's own config and
timings (the harness's --plain-server): the committed game config archive, so crops grow at their real speed, and the
game's runtime options. Then it creates a world through the admin API, aims the bots at it, and prints where to open
the client and the dashboard.

By default it stays in the foreground, echoing the bots' progress, and Ctrl+C (or Ctrl+Break) stops the bots and the
stack. With --detach it leaves everything running and returns; `--stop` stops it then. One stack per checkout: the
harness tracks it by the checkout's path, so a stack left up by `run_e2e.py --serve` counts too. The harness
prints its own summary first, with its own stop command; this script's summary follows it, and its stop is the one to
use.

The bots' behaviour (BotBehaviour, Backend/BotClient/BotBehaviourOptions.cs) goes into an options file of its own,
tmp/run-local/bot-options.yaml, which the summary names: the world they are aimed at, --walking-only, and every
--bot-option BotBehaviour:*, with the rest listed in it, commented out, at their defaults. Edit and save it while the bots
run: the bot client reloads it and the bots take the change at their next step (a new Activity at once, an interval at
the next wait, the world options at their next choice of a world, the treasure hunt chance for the treasures they haven't
decided on yet, the errands as each comes due), and the foreground echoes the change, or the bot
client's refusal of it, after which the bots keep what they had. Each run writes the file afresh. Where the bots connect
and how many there are stay on the bot client's command line, as fixed.

Stdlib-only Python 3. From PowerShell, run `python tools/run-local.py`.

Usage:
  python tools/run-local.py [options]   Bring it all up, print the URLs, and stop everything on Ctrl+C.
  python tools/run-local.py --detach    ... leave it running and return.
  python tools/run-local.py --stop      Stop the bots and the stack this checkout has running.

Options:
  --bots N              How many bots (20; 0 for none). Bots walk, drop items and pick up what others dropped, and run
                        errands now and then: a bot proposes a trade to a bot nearby every 3-5 minutes (and accepts every
                        trade proposed to it, a player's too), farms an allotment of its own every 1-3, visits the merchant
                        every 2-5 (buying a shovel there once it has the coins to spare), says something in the chat
                        every 4-8, and, if it hunts a treasure (each bot decides once per treasure, 30% of the time:
                        BotBehaviour:TreasureHuntChance), from 10-20 s after it is buried digs where its hint points,
                        every 1-3 minutes while it waits; --bot-option BotBehaviour:ErrandPace=N runs them N times as
                        often, 0 not at all, and --bot-option BotBehaviour:Errands=Trade runs only trading (or a list,
                        such as "BotBehaviour:Errands=[Farm, Chat]").
                        Or, with --bot-option BotBehaviour:Activity=DropAndPickUp, they stand and drop and pick up a stack
                        of their own.
  --treasure-every DURATION
                        Bury a treasure in the world this script creates every DURATION (the world's own interval, as
                        the dashboard sets it: exact, from each find), rather than about once an hour, so that the bots
                        have treasure to dig for. DURATION is written as the game config's sheets write one, such as 3m,
                        90s or 1h 30m, and is from a minute to a week.
  --world NAME          The name of the world to create and aim the bots at ("Bot Meadow").
  --layout ID           The world's map layout (Meadow; any layout id in the config).
  --no-world            Create no world: the bots choose for themselves, joining the fullest world or making one
                        (or, with --bot-option BotBehaviour:WorldChoice=Random, any world that isn't full).
  --walking-only        Bots only walk: no items, no errands (BotBehaviour:ItemTraffic=false).
  --trimmed             Serve the published, trimmed client, which is what players get (slower to start).
  --test-timings        The test suite's stack instead: its short config and timings (crops ripen in seconds).
  --bot-option K=V      One more bot client runtime option, repeatable (Backend/BotClient/BotBehaviourOptions.cs);
                        replaces this script's own value for K. BotBehaviour:* go into the bots' options file, where
                        they can be changed while the bots run; the rest onto the bot client's command line.

  e.g. python tools/run-local.py --bots 49
       python tools/run-local.py --layout Hollow --bots 10 --detach
       python tools/run-local.py --walking-only --bot-option BotBehaviour:WalkIntervalMax=00:00:02
       python tools/run-local.py --bot-option BotBehaviour:ErrandPace=5
       python tools/run-local.py --treasure-every 3m
       python tools/run-local.py --bot-option BotBehaviour:Activity=DropAndPickUp --bot-option BotBehaviour:DropAndPickUpInterval=00:00:00.5

For developing the dashboard itself, use `metaplay dev dashboard` (hot reload) against a hand-started `metaplay dev
server` instead; see AGENTS.md.
"""
import argparse
import importlib.util
import json
import os
import re
import signal
import subprocess
import sys
import textwrap
import time
import urllib.error
import urllib.request

TOOLS_DIR = os.path.dirname(os.path.abspath(__file__))
PROJECT_DIR = os.path.dirname(TOOLS_DIR)
HARNESS = os.path.join(PROJECT_DIR, "run_e2e.py")
BOTS_LOG_DIR = os.path.join(PROJECT_DIR, "tmp", "run-local")
BOT_BEHAVIOUR_OPTIONS = os.path.join(PROJECT_DIR, "Backend", "BotClient", "BotBehaviourOptions.cs")

# The bots' options file, which the bot client reloads when it changes (see the docstring).
BOTS_OPTIONS_FILE = os.path.join(BOTS_LOG_DIR, "bot-options.yaml")
BOT_BEHAVIOUR_SECTION = "BotBehaviour:"

# The file in the harness's per-checkout state directory that records the bot client this script started.
BOTS_STATE_FILE = "local-bots"

# What the bots' log says that is worth echoing in the foreground: the SDK's bot count (BotCoordinator), the bots' tallies
# (BotClient.cs), their options (BotBehaviourOptions.cs), and the registry's refusal of an options change.
BOTS_IN_SESSION = re.compile(r"\] (\d+ bots, \d+ in session, \d+ max)")
ITEM_TRAFFIC = "Item traffic of all bots so far: "
ERRANDS = "Errands of all bots so far: "
BEHAVIOUR_CHANGED = "Bot behaviour changed: "
OPTIONS_ERROR = re.compile(r" ERR RuntimeOptionsRegistry\] (.*)")


def load_harness():
    """The E2E harness, run_e2e.py, as a module, for its state directory, port records and process helpers."""
    spec = importlib.util.spec_from_file_location("run_e2e", HARNESS)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


def by_name(options, what):
    """NAME=VALUE options with a later one replacing an earlier one of the same name (case-insensitively), in order."""
    chosen = {}
    for option in options:
        if "=" not in option:
            sys.exit("run-local.py: %s takes NAME=VALUE (got %r)" % (what, option))
        chosen[option.split("=", 1)[0].lower()] = option
    return list(chosen.values())


def enum_members(name):
    """The members of the bot client's enum NAME, in their order, read from its sources; none if it isn't found."""
    directory = os.path.dirname(BOT_BEHAVIOUR_OPTIONS)
    for file_name in sorted(os.listdir(directory)):
        if not file_name.endswith(".cs"):
            continue
        with open(os.path.join(directory, file_name), encoding="utf-8") as source:
            match = re.search(r"\benum\s+%s\s*\{(.*?)\}" % name, source.read(), re.S)
        if match:
            body = re.sub(r"//[^\n]*", "", match.group(1))
            return [member.split("=")[0].strip() for member in body.split(",") if member.strip()]
    return []


def bot_behaviour_defaults():
    """BotBehaviourOptions.cs's options, as (name, default as the options file writes it, description), in its order."""
    try:
        with open(BOT_BEHAVIOUR_OPTIONS, encoding="utf-8") as source:
            text = source.read()
    except OSError:
        return []
    declaration = (r'\[MetaDescription\("((?:[^"\\]|\\.)*)"\)\]\s*public\s+[\w.<>?\[\]]+\s+(\w+)\s*'
                   r'\{\s*get;\s*private set;\s*\}\s*=\s*([^;]+);')
    options = []
    for description, name, default in re.findall(declaration, text):
        default = default.strip()
        timespan = re.match(r"TimeSpan\.From(Milliseconds|Seconds|Minutes|Hours)\(([\d.]+)\)$", default)
        every_member = re.match(r"Enum\.GetValues<(\w+)>\(\)$", default)
        if timespan:
            seconds = float(timespan.group(2)) * {"Milliseconds": 0.001, "Seconds": 1, "Minutes": 60, "Hours": 3600}[timespan.group(1)]
            whole = int(seconds)
            millis = round((seconds - whole) * 1000)
            default = "%02d:%02d:%02d" % (whole // 3600, whole // 60 % 60, whole % 60) + (".%03d" % millis if millis else "")
        elif every_member:
            # A list of every member of an enum, such as Errands, as a YAML list.
            default = "[%s]" % ", ".join(enum_members(every_member.group(1)))
        elif default == "null":
            default = ""
        elif re.match(r"[A-Za-z_]\w*\.[A-Za-z_]\w*$", default):
            default = default.split(".")[1]
        options.append((name, default, description.replace('\\"', '"')))
    return options


def yaml_value(value):
    """VALUE as a YAML value: as it is when that can't be misread, or is a list of names such as [Farm, Chat], otherwise quoted."""
    return value if re.match(r"^[A-Za-z0-9_][A-Za-z0-9_.:+-]*$|^\[[\w, ]*\]$", value) else json.dumps(value)


def write_bot_options(behaviour):
    """
    Write the bots' options file: the BotBehaviour values given, each under its description, and then the rest under theirs,
    commented out at their defaults.
    """
    given = {}
    for option in behaviour:
        name, value = option.split("=", 1)
        given[name[len(BOT_BEHAVIOUR_SECTION):].lower()] = (name[len(BOT_BEHAVIOUR_SECTION):], value)
    defaults = bot_behaviour_defaults()
    # Always one value set, so that the section isn't empty: the activity, the first thing to change.
    if "activity" not in given:
        given["activity"] = ("Activity", next((default for name, default, _ in defaults if name == "Activity"), "Wander"))

    lines = [
        "# The bots' behaviour (BotBehaviour, Backend/BotClient/BotBehaviourOptions.cs), written by tools/run-local.py as it",
        "# started them. Edit and save this file while the bots run: the bot client reloads it, logs \"Bot behaviour changed\",",
        "# and the bots take the change at their next step: a new Activity at once, an interval at the next wait, TargetWorldId",
        "# and WorldChoice at their next choice of a world, TreasureHuntChance for the treasures they haven't decided on yet,",
        "# Errands as each errand comes due. A change the bot client refuses (a value it can't parse or allow, or a key it",
        "# doesn't know) is logged as an error, and the bots keep what they had. The next run writes this file afresh.",
        "BotBehaviour:",
    ]
    described = {name.lower(): description for name, _, description in defaults}
    for key, (name, value) in sorted(given.items(), key=lambda entry: [n.lower() for n, _, _ in defaults].index(entry[0]) if entry[0] in described else len(defaults)):
        lines += ["  # " + line for line in textwrap.wrap(described.get(key, "(Not an option the bot client has.)"), 112)]
        lines.append("  %s: %s" % (name, yaml_value(value)))
    rest = [(name, default, description) for name, default, description in defaults if name.lower() not in given]
    if rest:
        lines.append("")
        lines.append("  # The rest, at their defaults; uncomment a line to change it.")
        for name, default, description in rest:
            lines.append("")
            lines += ["  # " + line for line in textwrap.wrap(description, 112)]
            lines.append("  #%s: %s" % (name, yaml_value(default)))
    os.makedirs(BOTS_LOG_DIR, exist_ok=True)
    with open(BOTS_OPTIONS_FILE, "w", encoding="utf-8", newline="\n") as f:
        f.write("\n".join(lines) + "\n")


def options_path(path):
    """PATH as METAPLAY_OPTIONS takes it: a path with a ':' is refused, so a Windows path goes without its drive, which is
    the bot client's working directory's too (both are in this checkout)."""
    drive, rest = os.path.splitdrive(os.path.abspath(path))
    return rest.replace("\\", "/")


def parse_duration(text):
    """
    Returns the milliseconds in a duration written as the game config's sheets write one, such as "3m", "90s" or "1h 30m"
    (days, hours, minutes and seconds, in that order; only the seconds may have a fraction), or None if it isn't one.
    """
    match = re.fullmatch(r"\s*(?:(\d+)d)?\s*(?:(\d+)h)?\s*(?:(\d+)m)?\s*(?:(\d+(?:\.\d+)?)s)?\s*", text)
    if not match or not any(match.groups()):
        return None
    days, hours, minutes, seconds = match.groups()
    return ((int(days or 0) * 24 + int(hours or 0)) * 60 + int(minutes or 0)) * 60000 + round(float(seconds or 0) * 1000)


def admin_api_duration(milliseconds):
    """Returns a duration in the admin API's format, d.hh:mm:ss.fffffff, such as 0.00:03:00.0000000 for 3 minutes."""
    seconds, millis = divmod(milliseconds, 1000)
    minutes, seconds = divmod(seconds, 60)
    hours, minutes = divmod(minutes, 60)
    days, hours = divmod(hours, 24)
    return "%d.%02d:%02d:%02d.%07d" % (days, hours, minutes, seconds, millis * 10000)


def admin_request(ports, method, path, body=None):
    """Call the admin API of the stack; a local server lets every request in as game-admin."""
    data = json.dumps(body).encode("utf-8") if body is not None else None
    request = urllib.request.Request("http://localhost:%d%s" % (ports["ADMIN"], path), data=data, method=method,
                                     headers={"Content-Type": "application/json"})
    try:
        with urllib.request.urlopen(request, timeout=60) as response:
            text = response.read().decode("utf-8")
    except urllib.error.HTTPError as error:
        detail = error.read().decode("utf-8", "replace")
        sys.exit("run-local.py: %s %s failed with %d: %s" % (method, path, error.code, detail))
    return json.loads(text) if text else None


def start_bots(ports, count, world_id, options):
    """
    Start the bot client against the stack, in a process group of its own, logging to tmp/run-local/. The BotBehaviour
    options go into the bots' options file, which the bot client reads after its own Config/Options.base.yaml and
    Config/Options.local.yaml (METAPLAY_OPTIONS names all three), and the rest onto its command line.
    """
    os.makedirs(BOTS_LOG_DIR, exist_ok=True)
    log_path = os.path.join(BOTS_LOG_DIR, "bots-%s.log" % time.strftime("%Y%m%d-%H%M%S"))
    defaults = [
        "Bot:ServerHost=localhost",
        "Bot:ServerPort=%d" % ports["CLIENT_TCP"],
        "Bot:CdnBaseUrl=http://127.0.0.1:%d/" % ports["CDN"],
        "Bot:MaxBots=%d" % count,
        # Bot ids are drawn at random below this, so a large range keeps two bots from sharing a player.
        "Bot:MaxBotId=1000000000",
        # Sessions long enough that no bot leaves while the stack is up.
        "Bot:ExpectedSessionDuration=08:00:00",
    ]
    if world_id:
        defaults.append("BotBehaviour:TargetWorldId=%s" % world_id)
    chosen = by_name(defaults + options, "--bot-option")
    behaviour = [option for option in chosen if option.lower().startswith(BOT_BEHAVIOUR_SECTION.lower())]
    write_bot_options(behaviour)
    argv = ["dotnet", "run", "--no-build", "--project", os.path.join("Backend", "BotClient"), "--",
            "-LogLevel=Information"]
    argv += ["--" + option for option in chosen if option not in behaviour]
    # The bot client runs in its project directory (dotnet run), where its own options files are.
    env = dict(os.environ)
    env["METAPLAY_OPTIONS"] = "Config/Options.base.yaml;Config/Options.local.yaml;" + options_path(BOTS_OPTIONS_FILE)
    log_file = open(log_path, "wb")
    if os.name == "nt":
        popen_kwargs = {"creationflags": subprocess.CREATE_NEW_PROCESS_GROUP}
    else:
        popen_kwargs = {"start_new_session": True}
    proc = subprocess.Popen(argv, cwd=PROJECT_DIR, env=env, stdin=subprocess.DEVNULL, stdout=log_file,
                            stderr=subprocess.STDOUT, **popen_kwargs)
    return proc, log_path


def stop_bots(harness, state):
    path = os.path.join(state, BOTS_STATE_FILE)
    if not os.path.isfile(path):
        return
    try:
        with open(path) as f:
            record = json.load(f)
    except (OSError, ValueError):
        record = None
    if record:
        pid = record["pid"]
        live = harness.read_process_identity(pid)
        if live is not None and live == record.get("identity"):
            harness.kill_tree(pid)
            print("run-local.py: stopped the bots (log %s)" % record.get("log"))
        elif live is not None:
            print("run-local.py: pid %d no longer matches the bot client that was started (recycled?); "
                  "leaving it alone." % pid)
    os.remove(path)


def stop_all(harness, repo):
    stop_bots(harness, harness.state_dir(repo))
    harness.stop_stack(repo, quiet=True)


def follow_bots(proc, log_path):
    """
    Echo the bots' progress until Ctrl+C, or until the bot client stops on its own: how many are in session, their item
    traffic and errands, and each change to their options file, or the bot client's refusal of one.
    """
    in_session = None
    position = 0
    refusal_detail = False
    while True:
        time.sleep(1)
        try:
            with open(log_path, "rb") as f:
                f.seek(position)
                chunk = f.read()
        except OSError:
            chunk = b""
        if chunk:
            # Keep a partial last line for the next read.
            end = chunk.rfind(b"\n") + 1
            position += end
            for line in chunk[:end].decode("utf-8", "replace").splitlines():
                match = BOTS_IN_SESSION.search(line)
                refused = OPTIONS_ERROR.search(line)
                if match and match.group(1) != in_session:
                    in_session = match.group(1)
                    print("run-local.py: %s" % in_session)
                elif ITEM_TRAFFIC in line:
                    print("run-local.py: %s" % line[line.index(ITEM_TRAFFIC):])
                elif ERRANDS in line:
                    print("run-local.py: %s" % line[line.index(ERRANDS):])
                elif BEHAVIOUR_CHANGED in line:
                    print("run-local.py: %s" % line[line.index(BEHAVIOUR_CHANGED):])
                elif refused:
                    # The first error of a refusal says so; the rest of it, and the exception's message, follow indented.
                    if refusal_detail:
                        print("run-local.py:   %s" % refused.group(1)[:300])
                    else:
                        print("run-local.py: the bot client refused the change to its options, and the bots keep what they "
                              "had: %s" % refused.group(1)[:300])
                    refusal_detail = True
                    continue
                elif refusal_detail and line[:1].isspace():
                    # A line of the error's exception.
                    if line.startswith(" System."):
                        print("run-local.py:   %s" % line.strip()[:300])
                    continue
                refusal_detail = False
        if proc.poll() is not None:
            print("run-local.py: the bot client stopped (exit code %d); see %s. The stack is still up; Ctrl+C stops it."
                  % (proc.returncode, log_path))
            while True:
                time.sleep(3600)


def stop_on_signals():
    """Ctrl+Break (Windows) and a terminate signal stop everything as Ctrl+C does."""
    def interrupt(signum, frame):
        raise KeyboardInterrupt()
    for name in ("SIGBREAK", "SIGTERM"):
        if hasattr(signal, name):
            signal.signal(getattr(signal, name), interrupt)


def main():
    parser = argparse.ArgumentParser(add_help=False)
    parser.add_argument("--bots", type=int, default=20)
    parser.add_argument("--world", default="Bot Meadow")
    parser.add_argument("--layout", default="Meadow")
    parser.add_argument("--no-world", action="store_true")
    parser.add_argument("--treasure-every", metavar="DURATION")
    parser.add_argument("--walking-only", action="store_true")
    parser.add_argument("--trimmed", action="store_true")
    parser.add_argument("--test-timings", action="store_true")
    parser.add_argument("--bot-option", action="append", default=[])
    parser.add_argument("--detach", action="store_true")
    parser.add_argument("--stop", action="store_true")
    parser.add_argument("-h", "--help", action="store_true")
    args = parser.parse_args()
    if args.help:
        print(__doc__)
        return 0
    stop_on_signals()
    # Line by line even when redirected, so that a log or a pipe shows the bots' progress as it happens.
    sys.stdout.reconfigure(line_buffering=True)

    harness = load_harness()
    harness.ensure_dotnet_on_path()
    repo = PROJECT_DIR
    state = harness.state_dir(repo)

    if args.stop:
        running = os.path.isfile(os.path.join(state, "pids")) or os.path.isfile(os.path.join(state, BOTS_STATE_FILE))
        if not running:
            print("run-local.py: nothing is running for this checkout.")
            return 0
        stop_all(harness, repo)
        return 0

    if os.path.isfile(os.path.join(state, "pids")):
        sys.exit("run-local.py: a stack is already up for this checkout; stop it first with "
                 "`python tools/run-local.py --stop`.")
    if args.bots < 0:
        sys.exit("run-local.py: --bots must be 0 or more.")
    treasure_every = parse_duration(args.treasure_every) if args.treasure_every is not None else None
    if args.treasure_every is not None and (args.no_world or treasure_every is None
                                            or not 60 * 1000 <= treasure_every <= 7 * 24 * 60 * 60 * 1000):
        sys.exit("run-local.py: --treasure-every takes a duration from a minute to a week, such as 3m or 1h 30m, and needs the "
                 "world this script creates.")

    argv = [sys.executable, HARNESS, "--no-test"]
    if not args.test_timings:
        argv.append("--plain-server")
    if args.trimmed:
        argv.append("--trimmed")

    try:
        if subprocess.call(argv, cwd=repo) != 0:
            stop_all(harness, repo)
            return 1

        with open(os.path.join(state, "ports")) as f:
            ports = json.load(f)

        world_id = None
        if not args.no_world:
            created = admin_request(ports, "POST", "/api/worlds", {"name": args.world, "layoutId": args.layout})
            world_id = created["worldId"]
            print("run-local.py: created the world %r (%s) on the %s layout"
                  % (created["name"], world_id, created["layoutId"]))
            if treasure_every is not None:
                admin_request(ports, "POST", "/api/worlds/%s/treasure/interval" % world_id,
                              {"interval": admin_api_duration(treasure_every)})
                print("run-local.py: it buries a treasure every %s" % args.treasure_every.strip())

        proc = None
        log_path = None
        if args.bots > 0:
            bot_options = list(args.bot_option)
            if args.walking_only:
                bot_options.insert(0, "BotBehaviour:ItemTraffic=false")
            proc, log_path = start_bots(ports, args.bots, world_id, bot_options)
            with open(os.path.join(state, BOTS_STATE_FILE), "w") as f:
                json.dump({"pid": proc.pid, "identity": harness.read_process_identity(proc.pid), "log": log_path}, f)

        print()
        print("  game:      %s" % harness.browsable_url(ports))
        print("  dashboard: %s" % harness.server_admin_url(ports))
        if world_id:
            print("  world:     %s (%s): pick it in the game's list" % (args.world, world_id))
        if proc:
            print("  bots:      %d, logging to %s" % (args.bots, log_path))
            print("  behaviour: %s; edit it to change the bots' behaviour while they run" % BOTS_OPTIONS_FILE)
        print("  stop:      %s" % ("python tools/run-local.py --stop" if args.detach else "Ctrl+C"))
        print()

        if args.detach:
            return 0
        if proc:
            follow_bots(proc, log_path)
        while True:
            time.sleep(3600)
    except KeyboardInterrupt:
        print()
        print("run-local.py: stopping...")
        stop_all(harness, repo)
        return 130


if __name__ == "__main__":
    sys.exit(main())
