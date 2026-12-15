using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace WebClient.Tests;

/// <summary>
/// Runs the bot client (<c>Backend/BotClient</c>) as a process against the stack under test, for the length of a test.
/// <list type="bullet">
/// <item>It runs the bot client as it was built with the stack.
/// The harness builds the bot client with the stack (<c>tools/e2e-stack.slnx</c>).
/// Against a hand-started stack, build it first.</item>
/// <item>The bots connect to the stack's native TCP port and download the game config from the stack's CDN (<see cref="E2EStack"/>),
/// rather than use the bot client's own defaults, which are those of a hand-started server.</item>
/// <item>The bot client reads <c>Config/Options.base.yaml</c> but not <c>Config/Options.local.yaml</c>, because a developer may be
/// editing that file to change the behaviour of their own bots.
/// A test can add one options file of its own, which the bot client reloads when the test rewrites it
/// (<see cref="StartWithOptionsFile"/>).</item>
/// <item>Before the first bot client of a test run starts, the bot client's generated serializer is brought up to date
/// (<see cref="PrepareSerializer"/>), so that bot clients started together don't each compile it.</item>
/// <item>The bot client's output goes to a log file: in the harness's output directory (<see cref="HarnessOutputDirectory"/>), next to
/// the server's log, or else next to the test results.
/// The last lines of the output are kept for a failure message, and so are the latest reports of the bots' item traffic and
/// errands (<see cref="LastItemTallies"/>, <see cref="LastErrandTallies"/>).</item>
/// </list>
/// Disposing kills the whole process tree, so bots never outlive the test that started them.
/// </summary>
internal sealed class BotClientProcess : IDisposable
{
    private const int TailLines = 40;

    /// <summary>
    /// The text that the bot client writes before its report of all its bots' item traffic (<c>BotClient.TickMainState</c>).
    /// </summary>
    public const string ItemTrafficLine = "Item traffic of all bots so far: ";

    /// <summary>
    /// The item traffic of a bot client's bots, as the bot client reports it.
    /// This parses the text that <c>BotItemTallies.ToString</c> in <c>Backend/BotClient</c> writes.
    /// <list type="bullet">
    /// <item>Drops: those sent and the items in them, those that landed on the ground, those that the world refused (with the reasons,
    /// as the report lists them), and those that came due but were held back.</item>
    /// <item>Pick-ups: those sent, those refused (with the reasons), and those received and the items in them.</item>
    /// <item>Walks to a stack, and how many of them found the stack gone.</item>
    /// <item>For bots that drop and pick up a stack of their own: their stacks that others took.</item>
    /// </list>
    /// <c>At</c> is when the report's line arrived.
    /// </summary>
    public sealed record ItemTallies(DateTime At, long DropsSent, long ItemsDropped, long DropsLanded, long DropsRefused, string DropRefusals,
        long DropsHeldBack, long PickUpsSent, long PickUpsRefused, string PickUpRefusals, long PickUpsReceived, long ItemsReceived, long Seeks, long SeeksMissed,
        long StacksTaken)
    {
        private static readonly Regex Pattern = new Regex(
            @"drops sent (?<ds>\d+) \((?<di>\d+) items\), landed (?<dl>\d+), refused (?<dr>\d+)(?: \[(?<drr>[^\]]*)\])?, held back (?<dh>\d+); " +
            @"pick-ups sent (?<ps>\d+), refused (?<pr>\d+)(?: \[(?<prr>[^\]]*)\])?, received (?<pv>\d+) \((?<pi>\d+) items\); " +
            @"walks to a stack (?<ws>\d+), gone on arrival (?<wm>\d+)" +
            @"(?:; drop and pick up: stacks taken by others (?<st>\d+))?");

        /// <summary>Returns the tallies in <paramref name="line"/>, or null if it has none.</summary>
        public static ItemTallies? Parse(string line, DateTime at)
        {
            Match match = Pattern.Match(line);
            if (!match.Success)
                return null;
            long N(string group) => match.Groups[group].Success ? long.Parse(match.Groups[group].Value, CultureInfo.InvariantCulture) : 0;
            return new ItemTallies(at, N("ds"), N("di"), N("dl"), N("dr"), match.Groups["drr"].Value, N("dh"),
                N("ps"), N("pr"), match.Groups["prr"].Value, N("pv"), N("pi"), N("ws"), N("wm"), N("st"));
        }

        public override string ToString()
            => $"drops sent {DropsSent} ({ItemsDropped} items), landed {DropsLanded}, refused {DropsRefused}{(DropRefusals.Length > 0 ? $" [{DropRefusals}]" : "")}, held back {DropsHeldBack}; " +
               $"pick-ups sent {PickUpsSent}, refused {PickUpsRefused}{(PickUpRefusals.Length > 0 ? $" [{PickUpRefusals}]" : "")}, received {PickUpsReceived} ({ItemsReceived} items); " +
               $"walks to a stack {Seeks}, gone on arrival {SeeksMissed}; drop and pick up: stacks taken by others {StacksTaken}";
    }

    /// <summary>
    /// The text that the bot client writes before its report of all its bots' errands (<c>BotClient.TickMainState</c>).
    /// </summary>
    public const string ErrandsLine = "Errands of all bots so far: ";

    /// <summary>
    /// The "errands" of a bot client's bots, as the bot client reports them.
    /// Errands are what the bots do now and then besides walking and moving items: trading, farming, visiting the merchant, chatting
    /// and digging for treasure.
    /// This parses the text that <c>BotItemTallies.ErrandsText</c> in <c>Backend/BotClient</c> writes.
    /// <list type="bullet">
    /// <item>Trades: proposed, accepted, completed, ended otherwise (with the reasons), and given up.</item>
    /// <item>Farming: allotments bought, plantings and harvests.</item>
    /// <item>The merchant: sales and the items sold, purchases and the items bought, and handouts claimed.</item>
    /// <item>Chat: lines said and heard.</item>
    /// <item>Treasure: tiles dug, digs not made (with the reasons), treasures found and shovels bought.</item>
    /// <item>Errand actions that the world refused (with the reasons), and errand walks that didn't get there.</item>
    /// </list>
    /// <c>At</c> is when the report's line arrived.
    /// </summary>
    public sealed record ErrandTallies(DateTime At, long TradesProposed, long TradesAccepted, long TradesCompleted, long TradesEndedOtherwise,
        string TradeEndings, long TradesGivenUp, long AllotmentsBought, long Plantings, long Harvests, long Sales, long ItemsSold, long Purchases,
        long ItemsBought, long Handouts, long ChatSaid, long ChatHeard, long Digs, long NotDug, string DigRefusals, long TreasuresFound,
        long ShovelsBought, long Refused, string Refusals, long WalksFailed)
    {
        private static readonly Regex Pattern = new Regex(
            @"trades proposed (?<tp>\d+), accepted (?<ta>\d+), completed (?<tc>\d+), ended otherwise (?<te>\d+)(?: \[(?<ter>[^\]]*)\])?, given up (?<tg>\d+); " +
            @"allotments bought (?<ab>\d+), plantings (?<pl>\d+), harvests (?<hv>\d+); " +
            @"merchant sales (?<ts>\d+) \((?<tsi>\d+) items\), purchases (?<tu>\d+) \((?<tui>\d+) items\), handouts (?<th>\d+); " +
            @"chat said (?<cs>\d+), heard (?<ch>\d+); " +
            @"treasure digs (?<dg>\d+), not dug (?<nd>\d+)(?: \[(?<ndr>[^\]]*)\])?, found (?<tf>\d+), shovels bought (?<sb>\d+); " +
            @"refused (?<rf>\d+)(?: \[(?<rfr>[^\]]*)\])?, walks failed (?<wf>\d+)");

        /// <summary>Returns the tallies in <paramref name="line"/>, or null if it has none.</summary>
        public static ErrandTallies? Parse(string line, DateTime at)
        {
            Match match = Pattern.Match(line);
            if (!match.Success)
                return null;
            long N(string group) => long.Parse(match.Groups[group].Value, CultureInfo.InvariantCulture);
            return new ErrandTallies(at, N("tp"), N("ta"), N("tc"), N("te"), match.Groups["ter"].Value, N("tg"), N("ab"), N("pl"), N("hv"),
                N("ts"), N("tsi"), N("tu"), N("tui"), N("th"), N("cs"), N("ch"), N("dg"), N("nd"), match.Groups["ndr"].Value, N("tf"), N("sb"),
                N("rf"), match.Groups["rfr"].Value, N("wf"));
        }

        public override string ToString()
            => $"trades proposed {TradesProposed}, accepted {TradesAccepted}, completed {TradesCompleted}, ended otherwise {TradesEndedOtherwise}{(TradeEndings.Length > 0 ? $" [{TradeEndings}]" : "")}, given up {TradesGivenUp}; " +
               $"allotments bought {AllotmentsBought}, plantings {Plantings}, harvests {Harvests}; " +
               $"merchant sales {Sales} ({ItemsSold} items), purchases {Purchases} ({ItemsBought} items), handouts {Handouts}; " +
               $"chat said {ChatSaid}, heard {ChatHeard}; " +
               $"treasure digs {Digs}, not dug {NotDug}{(DigRefusals.Length > 0 ? $" [{DigRefusals}]" : "")}, found {TreasuresFound}, shovels bought {ShovelsBought}; " +
               $"refused {Refused}{(Refusals.Length > 0 ? $" [{Refusals}]" : "")}, walks failed {WalksFailed}";
    }

    /// <summary>
    /// How many bot clients this test run has started.
    /// The count goes into each log file's name, which keeps the names apart.
    /// </summary>
    private static int _numStarted;

    /// <summary>
    /// The harness's output directory (<c>E2E_OUTPUT_DIR</c>), which holds the server's and the web client's logs, or null for a
    /// hand-started stack.
    /// </summary>
    private static readonly string? HarnessOutputDirectory = E2EStack.Setting("E2E_OUTPUT_DIR");

    /// <summary>How long the bot client may take to bring its serializer up to date, including compiling it.</summary>
    private static readonly TimeSpan PrepareTimeout = TimeSpan.FromMinutes(5);

    private static readonly object SerializerGate = new object();
    /// <summary>Whether this test run has brought the bot client's serializer up to date (<see cref="PrepareSerializer"/>).</summary>
    private static bool _serializerPrepared;

    private readonly Process           _process;
    private readonly StreamWriter      _log;
    private readonly Queue<string>     _tail = new Queue<string>();
    private readonly object            _gate = new object();
    private ItemTallies?               _lastItemTallies;
    private ErrandTallies?             _lastErrandTallies;

    /// <summary>Where the bot client's output is written.</summary>
    public string LogPath { get; }

    private BotClientProcess(Process process, string logPath)
    {
        _process = process;
        LogPath  = logPath;
        _log     = new StreamWriter(logPath, append: false, Encoding.UTF8) { AutoFlush = true };
    }

    /// <summary>
    /// Starts <paramref name="numBots"/> bots against the stack under test.
    /// <paramref name="options"/> are runtime options in the form the bot client takes them (<c>--Section:Key=value</c>), and they
    /// override the options files.
    /// The bots connect to <see cref="ServerUnderTest.ClientTcpPort"/> and download the game config from <see cref="E2EStack.CdnPort"/>.
    /// </summary>
    public static BotClientProcess Start(int numBots, params string[] options) => StartWithOptionsFile(numBots, optionsFile: null, options);

    /// <summary>
    /// Like <see cref="Start"/>, but the bot client also reads the options file <paramref name="optionsFile"/>, after
    /// <c>Config/Options.base.yaml</c>.
    /// The bot client reloads that file when it changes, which is how a test changes the bots' behaviour while they run.
    /// A key that is also given in <paramref name="options"/> keeps the value given there.
    /// </summary>
    public static BotClientProcess StartWithOptionsFile(int numBots, string? optionsFile, params string[] options)
    {
        PrepareSerializer();

        ProcessStartInfo start = BotClientStartInfo(optionsFile);
        start.ArgumentList.Add("-LogLevel=Information");
        start.ArgumentList.Add("--Bot:ServerHost=localhost");
        start.ArgumentList.Add($"--Bot:ServerPort={ServerUnderTest.ClientTcpPort}");
        start.ArgumentList.Add($"--Bot:CdnBaseUrl=http://127.0.0.1:{E2EStack.CdnPort}/");
        start.ArgumentList.Add($"--Bot:MaxBots={numBots}");
        foreach (string option in options)
            start.ArgumentList.Add(option);

        string  logPath = Path.Combine(HarnessOutputDirectory ?? TestContext.CurrentContext.WorkDirectory, $"botclient-{TestContext.CurrentContext.Test.Name}-{DateTime.UtcNow:HHmmss}-{Interlocked.Increment(ref _numStarted)}.log");
        Process process = new Process { StartInfo = start };
        BotClientProcess bots = new BotClientProcess(process, logPath);
        process.OutputDataReceived += (_, args) => bots.OnOutput(args.Data);
        process.ErrorDataReceived  += (_, args) => bots.OnOutput(args.Data);
        process.Start();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        TestContext.Progress.WriteLine($"Started {numBots} bots (pid {process.Id}), logging to {logPath}: dotnet {string.Join(' ', start.ArgumentList)}");
        return bots;
    }

    /// <summary>
    /// Brings the bot client's generated serializer (<c>Metaplay.Generated.BotClient.dll</c>, next to its assembly) up to date, once
    /// in a test run, before any bot client starts.
    /// <para>
    /// A bot client that finds the serializer out of date as it starts (after a <c>[MetaSerializable]</c> change, or in a fresh
    /// build) compiles it into that file.
    /// Nothing in the SDK keeps two processes from doing that at the same time, so when bot clients start together, one of them can
    /// fail on the file that another is writing.
    /// To avoid that race, this runs the bot client alone with the SDK's <c>--MetaplayBakeForContainer</c>, which compiles the
    /// serializer if it is out of date and exits.
    /// </para>
    /// </summary>
    private static void PrepareSerializer()
    {
        lock (SerializerGate)
        {
            if (_serializerPrepared)
                return;

            ProcessStartInfo start = BotClientStartInfo(optionsFile: null);
            start.ArgumentList.Add("--MetaplayBakeForContainer");

            StringBuilder output    = new StringBuilder();
            Stopwatch     stopwatch = Stopwatch.StartNew();
            using Process process   = new Process { StartInfo = start };
            void OnPrepareOutput(string? line)
            {
                if (line != null)
                {
                    lock (output)
                        output.AppendLine(line);
                }
            }
            process.OutputDataReceived += (_, args) => OnPrepareOutput(args.Data);
            process.ErrorDataReceived  += (_, args) => OnPrepareOutput(args.Data);
            process.Start();
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            if (!process.WaitForExit(PrepareTimeout))
            {
                process.Kill(entireProcessTree: true);
                throw new TimeoutException($"The bot client didn't bring its serializer up to date within {PrepareTimeout}: dotnet {string.Join(' ', start.ArgumentList)}");
            }
            process.WaitForExit(); // Waits until all of the output has been read.
            if (process.ExitCode != 0)
            {
                string written;
                lock (output)
                    written = output.ToString();
                throw new InvalidOperationException($"The bot client failed to bring its serializer up to date (exit code {process.ExitCode}): dotnet {string.Join(' ', start.ArgumentList)}{Environment.NewLine}{written}");
            }

            TestContext.Progress.WriteLine($"Brought the bot client's serializer up to date in {stopwatch.Elapsed.TotalSeconds:0.0} s");
            _serializerPrepared = true;
        }
    }

    /// <summary>
    /// Returns how to run the built bot client, with the arguments after its assembly left to the caller.
    /// The bot client runs in its project directory, as <c>dotnet run</c> would run it, because that is where it reads its options
    /// files and keeps its game config cache.
    /// It reads <c>Config/Options.base.yaml</c>, and then <paramref name="optionsFile"/>, if given.
    /// </summary>
    private static ProcessStartInfo BotClientStartInfo(string? optionsFile)
    {
        DirectoryInfo projectRoot = TestBuild.FindProjectRoot()
            ?? throw new InvalidOperationException($"Found no checkout above {AppContext.BaseDirectory} to run the bot client from.");
        string projectDirectory = Path.Combine(projectRoot.FullName, "Backend", "BotClient");
        string assembly         = Path.Combine(projectDirectory, "bin", TestBuild.Configuration(), "net10.0", "BotClient.dll");
        if (!File.Exists(assembly))
        {
            throw new InvalidOperationException(
                $"The bot client is not built: {assembly} does not exist. Build it with " +
                "'dotnet build Backend/BotClient/BotClient.csproj' (run_e2e.py builds it with the stack).");
        }

        ProcessStartInfo start = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory       = projectDirectory,
            UseShellExecute        = false,
            RedirectStandardOutput = true,
            RedirectStandardError  = true,
            RedirectStandardInput  = true,
        };
        // METAPLAY_OPTIONS replaces the default list of options files.
        // A path in it is relative to the working directory unless it is rooted, and a path with a ':' is refused.
        // So a Windows path goes without its drive letter, which assumes that the file is on the same drive as the checkout.
        start.Environment["METAPLAY_OPTIONS"] = "Config/Options.base.yaml" + (optionsFile != null ? ";" + WithoutDrive(Path.GetFullPath(optionsFile)) : "");
        start.ArgumentList.Add(assembly);
        return start;
    }

    /// <summary>
    /// Returns a full path without its drive letter and with forward slashes, which is the form <c>METAPLAY_OPTIONS</c> takes.
    /// </summary>
    private static string WithoutDrive(string fullPath)
        => (fullPath.Length >= 2 && fullPath[1] == ':' ? fullPath[2..] : fullPath).Replace('\\', '/');

    /// <summary>Whether the bot client process has stopped, which during a test means it crashed.</summary>
    public bool HasExited => _process.HasExited;

    /// <summary>How many of the lines the bot client has written so far contain <paramref name="text"/>.</summary>
    public int CountLines(string text)
    {
        lock (_gate)
            _log.Flush();
        using FileStream    stream = new FileStream(LogPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using StreamReader  reader = new StreamReader(stream, Encoding.UTF8);
        int count = 0;
        for (string? line = reader.ReadLine(); line != null; line = reader.ReadLine())
        {
            if (line.Contains(text, StringComparison.Ordinal))
                count++;
        }
        return count;
    }

    /// <summary>
    /// The item traffic of all the bot client's bots so far, from the bot client's latest report, or null before its first report.
    /// The bot client reports it every <c>BotBehaviour:ItemTallyInterval</c>.
    /// </summary>
    public ItemTallies? LastItemTallies
    {
        get
        {
            lock (_gate)
                return _lastItemTallies;
        }
    }

    /// <summary>
    /// The errands of all the bot client's bots so far, from the bot client's latest report, or null before its first report.
    /// The bot client reports them every <c>BotBehaviour:ItemTallyInterval</c>, once there are any to report.
    /// </summary>
    public ErrandTallies? LastErrandTallies
    {
        get
        {
            lock (_gate)
                return _lastErrandTallies;
        }
    }

    /// <summary>The last lines the bot client wrote, for a failure message.</summary>
    public string Tail()
    {
        lock (_gate)
            return string.Join(Environment.NewLine, _tail);
    }

    private void OnOutput(string? line)
    {
        if (line == null)
            return;
        lock (_gate)
        {
            _log.WriteLine(line);
            _tail.Enqueue(line);
            while (_tail.Count > TailLines)
                _tail.Dequeue();
            if (line.Contains(ItemTrafficLine, StringComparison.Ordinal) && ItemTallies.Parse(line, DateTime.UtcNow) is ItemTallies tallies)
                _lastItemTallies = tallies;
            if (line.Contains(ErrandsLine, StringComparison.Ordinal) && ErrandTallies.Parse(line, DateTime.UtcNow) is ErrandTallies errands)
                _lastErrandTallies = errands;
        }
    }

    /// <summary>Kills the bot client and every process it started, and waits for it to exit.</summary>
    public void Dispose()
    {
        try
        {
            if (!_process.HasExited)
            {
                _process.Kill(entireProcessTree: true);
                _process.WaitForExit(10_000);
            }
        }
        catch (InvalidOperationException)
        {
            // Already gone.
        }
        finally
        {
            _process.Dispose();
            lock (_gate)
                _log.Dispose();
        }
    }
}
