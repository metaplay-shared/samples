using Game.ClientTesting;
using WebClient.Tests.Autoplay;

namespace WebClient.Tests;

/// <summary>What the fixtures that play autoplay scenarios on Megaton's clients share: starting the clients.</summary>
public abstract class AutoplayTestBase : MegatonPageTest
{
    /// <summary>
    /// How long a run that failed while queued holds <see cref="QueueLock"/>, so that its player is not matched with
    /// the next test's. It is longer than the search timeout of the end-to-end stack
    /// (<c>MatchmakingOptions.SearchTimeout</c>: the fill wait, a match setup of 10 s and 20 s more), which is the
    /// longest the game server keeps a player queued after their client is gone.
    /// </summary>
    static readonly TimeSpan QueueLingerAfterFailure = TimeSpan.FromMilliseconds(FillWaitMs) + TimeSpan.FromSeconds(35);

    /// <summary>Set <c>E2E_AUTOPLAY_CAPTURE=1</c> to have each client save a screenshot of each screen. An engine client then needs a display.</summary>
    static readonly bool Captures = E2EStack.Setting("E2E_AUTOPLAY_CAPTURE") == "1";

    /// <summary>Where the run of one client in one test keeps its log and screenshots.</summary>
    static string OutputDirectoryOf(string runName, ClientLauncher launcher) =>
        Path.Combine(MegatonStack.OutputDirectory, "autoplay", $"{runName}-{launcher.Name}");

    /// <summary>
    /// Start a client on the scenario of <paramref name="options"/>, with the test's signals to it in
    /// <paramref name="signalDirectory"/> when that is not null. The task ends when the run has, with the run's lines
    /// in <c>autoplay.log</c> in its output directory.
    /// </summary>
    private protected async Task StartAsync(string runName, ClientLauncher launcher, AutoplayOptions options, AutoplayReport report, string? signalDirectory = null)
    {
        string outputDirectory = OutputDirectoryOf(runName, launcher);
        AutoplayOptions own = options.Copy();
        own.SignalDirectory  = signalDirectory;
        own.CaptureDirectory = Captures ? outputDirectory : null;
        try
        {
            await launcher.RunAsync(own, report, new ClientRunContext(Browser, Watch, outputDirectory));
        }
        finally
        {
            Directory.CreateDirectory(outputDirectory);
            await File.WriteAllLinesAsync(Path.Combine(outputDirectory, "autoplay.log"), report.Lines);
        }
    }

    /// <summary>
    /// Play a scenario that queues on each of <paramref name="launchers"/>' clients at once, in one match when it is the
    /// match scenario. The clients start first and wait on the menu (<see cref="AutoplayOptions.SignalDirectory"/>).
    /// <see cref="QueueLock"/> is held only while they are queued: from the signal to press Play until every client has
    /// a seat in a match when <paramref name="releaseQueueAtSeat"/>, and otherwise until the runs are over. A run that
    /// ends early counts as having got to where the test waits for it, so that the others go on.
    /// </summary>
    private protected async Task<IReadOnlyList<AutoplayReport>> PlayQueueingAsync(
        string runName, IReadOnlyList<ClientLauncher> launchers, bool releaseQueueAtSeat, AutoplayOptions options)
    {
        AutoplayReport[] reports          = launchers.Select(launcher => new AutoplayReport(launcher.Name)).ToArray();
        string[]         signalDirectories = launchers.Select(launcher => CreateSignalDirectory(runName, launcher)).ToArray();
        Task[]           runs             = launchers.Select((launcher, ndx) => StartAsync(runName, launcher, options, reports[ndx], signalDirectories[ndx])).ToArray();
        await Task.WhenAll(reports.Select(report => report.WaitForMilestoneAsync(AutoplayLog.OnMenuMilestone)));

        bool leftQueued = false;
        await using (await QueueLock.AcquireAsync(() => leftQueued ? Task.Delay(QueueLingerAfterFailure) : Task.CompletedTask))
        {
            foreach (string directory in signalDirectories)
                File.WriteAllText(Path.Combine(directory, AutoplayOptions.PlaySignal), "");

            if (releaseQueueAtSeat)
            {
                // Once every run is queued, the first presses Start now, which seats every queued player.
                await Task.WhenAll(reports.Select(report => Task.WhenAny(
                    report.WaitForMilestoneAsync(AutoplayLog.QueuedMilestone),
                    report.WaitForMilestoneAsync(AutoplayLog.SeatedMilestone))));
                File.WriteAllText(Path.Combine(signalDirectories[0], AutoplayOptions.StartNowSignal), "");

                bool[] seated = await Task.WhenAll(reports.Select(report => report.WaitForMilestoneAsync(AutoplayLog.SeatedMilestone)));
                leftQueued = seated.Contains(false);
            }
            else
            {
                await Task.WhenAll(runs);
                leftQueued = reports.Any(report => report.Passed != true);
            }
        }

        await Task.WhenAll(runs);
        return reports;
    }

    /// <summary>An empty directory for the test's signals to one client's run, without the files of an earlier run.</summary>
    static string CreateSignalDirectory(string runName, ClientLauncher launcher)
    {
        string directory = Path.Combine(OutputDirectoryOf(runName, launcher), "signals");
        if (Directory.Exists(directory))
            Directory.Delete(directory, recursive: true);
        Directory.CreateDirectory(directory);
        return directory;
    }
}
