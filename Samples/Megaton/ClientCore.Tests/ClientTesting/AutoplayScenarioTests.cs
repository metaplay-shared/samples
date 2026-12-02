using Game.ClientTesting;

namespace Game.ClientCore.Tests.ClientTesting;

/// <summary>
/// The autoplay scenarios of <c>ClientTesting/</c>, which the end-to-end tests play on every client, played here on
/// an imitation of a client: that each one presses its way through, and that it fails where a client would be broken.
/// </summary>
[TestFixture]
public class AutoplayScenarioTests
{
    static async Task<(bool Passed, string Detail)> RunAsync(FakeAutoplayClient client, AutoplayOptions options)
    {
        bool passed = await AutoplayRunner.RunAsync(client, options, readSeconds: () => client.Now);
        (bool Passed, string Detail) verdict = client.ReadVerdict();
        Assert.That(verdict.Passed, Is.EqualTo(passed), "the verdict line says what RunAsync returns");
        return verdict;
    }

    [Test]
    public async Task Match_PlaysARoundAndReturnsToTheMenu()
    {
        FakeAutoplayClient client = new FakeAutoplayClient();

        (bool passed, string detail) = await RunAsync(client, new AutoplayOptions { Scenario = "match" });

        Assert.That(passed, Is.True, detail);
        Assert.That(detail, Does.Match(@"^\d+ launches, result Won$"));
        Assert.That(client.Presses.Take(4), Is.EqualTo(new[] { "Play", "StartNow", "Warhead10", "City11" }));
        Assert.That(client.Presses.Last(), Is.EqualTo("ReturnToMenu"));
        Assert.That(client.Presses.Count(press => press.StartsWith("City")), Is.GreaterThan(5), "it launches again whenever a warhead has charged");
        Assert.That(client.State.IsOnMenuReadyToPlay, Is.True);
        Assert.That(client.Lines, Has.Member(AutoplayLog.FormatFact(AutoplayLog.MatchFact, "Match:0000000001")));
        Assert.That(client.Lines, Has.Member(AutoplayLog.FormatMilestone(AutoplayLog.SeatedMilestone)));
        Assert.That(client.Captures, Is.Empty, "it saves no screenshots without a capture directory");
    }

    [Test]
    public async Task Match_WithACaptureDirectory_SavesEachScreen()
    {
        FakeAutoplayClient client = new FakeAutoplayClient();

        (bool passed, string detail) = await RunAsync(client, new AutoplayOptions { Scenario = "match", CaptureDirectory = "out" });

        Assert.That(passed, Is.True, detail);
        Assert.That(client.Captures, Is.EqualTo(new[] { "1-menu", "2-finding-match", "3-briefing", "4-match", "5-armed", "8-round-over", "9-menu-after-match" }));
    }

    [Test]
    public async Task Match_WithSignals_PressesPlayAndStartNowWhenSignalled()
    {
        string signals = CreateSignalDirectory(AutoplayOptions.PlaySignal, AutoplayOptions.StartNowSignal);
        FakeAutoplayClient client = new FakeAutoplayClient();

        (bool passed, string detail) = await RunAsync(client, new AutoplayOptions { Scenario = "match", SignalDirectory = signals });

        Assert.That(passed, Is.True, detail);
        Assert.That(client.Presses.Take(2), Is.EqualTo(new[] { "Play", "StartNow" }));
        Assert.That(client.Lines, Has.Some.EqualTo(AutoplayLog.FormatMilestone(AutoplayLog.OnMenuMilestone)));
        Assert.That(client.Lines, Has.Some.EqualTo(AutoplayLog.FormatMilestone(AutoplayLog.QueuedMilestone)));
    }

    [Test]
    public async Task Match_WithSignals_LeavesTheStartToTheMatchmakerUntilSignalled()
    {
        string signals = CreateSignalDirectory(AutoplayOptions.PlaySignal);
        FakeAutoplayClient client = new FakeAutoplayClient { MatchmakerSeatsByItself = true };

        (bool passed, string detail) = await RunAsync(client, new AutoplayOptions { Scenario = "match", SignalDirectory = signals });

        Assert.That(passed, Is.True, detail);
        Assert.That(client.Presses, Has.No.Member("StartNow"));
    }

    [Test]
    public async Task Match_WithSignals_WaitsOnTheMenuForThePlaySignal()
    {
        string signals = CreateSignalDirectory();
        FakeAutoplayClient client = new FakeAutoplayClient();

        (bool passed, string detail) = await RunAsync(client, new AutoplayOptions { Scenario = "match", SignalDirectory = signals, TimeoutSeconds = 30 });

        Assert.That(passed, Is.False);
        Assert.That(detail, Does.Contain("'play'"));
        Assert.That(client.Presses, Has.No.Member("Play"));
    }

    /// <summary>A new directory with the signal files <paramref name="signals"/> in it.</summary>
    static string CreateSignalDirectory(params string[] signals)
    {
        string directory = Path.Combine(Path.GetTempPath(), "megaton-autoplay-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        foreach (string signal in signals)
            File.WriteAllText(Path.Combine(directory, signal), "");
        return directory;
    }

    [Test]
    public async Task Match_StartingInAnEarlierMatch_WaitsOutItsRoundFirst()
    {
        FakeAutoplayClient client = new FakeAutoplayClient();
        client.StartInMatch(secondsIntoRound: 100);

        (bool passed, string detail) = await RunAsync(client, new AutoplayOptions { Scenario = "match" });

        Assert.That(passed, Is.True, detail);
        Assert.That(client.Presses.Take(2), Is.EqualTo(new[] { "ReturnToMenu", "Play" }));
    }

    [Test]
    public async Task Match_FailsWhenNoTapLaunches()
    {
        FakeAutoplayClient client = new FakeAutoplayClient { TapsLaunch = false };

        (bool passed, string detail) = await RunAsync(client, new AutoplayOptions { Scenario = "match" });

        Assert.That(passed, Is.False);
        Assert.That(detail, Does.Contain("without a launch"));
    }

    [Test]
    public async Task Match_FailsWithTheStepItWaitedFor_WhenTheClientNeverGetsThere()
    {
        FakeAutoplayClient client = new FakeAutoplayClient();
        client.State.CanPressPlay = false;

        (bool passed, string detail) = await RunAsync(client, new AutoplayOptions { Scenario = "match", CaptureDirectory = "captures" });

        Assert.That(passed, Is.False);
        Assert.That(detail, Does.StartWith("timed out waiting for the menu or an earlier match (connection Connected, screen Menu"));
        Assert.That(client.Captures, Is.EqualTo(new[] { "failure" }));
        Assert.That(client.Now, Is.EqualTo(AutoplayRun.StepTimeoutSeconds).Within(2));
    }

    [Test]
    public async Task Match_FailsAtOnce_WhenTheConnectionIsLost()
    {
        FakeAutoplayClient client = new FakeAutoplayClient();
        client.OnLine = line =>
        {
            if (AutoplayLog.TryParseMilestone(line, out string name) && name == AutoplayLog.SeatedMilestone)
                client.ServerIsUp = false;
        };

        (bool passed, string detail) = await RunAsync(client, new AutoplayOptions { Scenario = "match" });

        Assert.That(passed, Is.False);
        Assert.That(detail, Does.StartWith("lost the connection"));
        Assert.That(client.Now, Is.LessThan(10));
    }

    [Test]
    public async Task Run_FailsWhenItTakesLongerThanItsTimeout()
    {
        FakeAutoplayClient client = new FakeAutoplayClient();

        (bool passed, string detail) = await RunAsync(client, new AutoplayOptions { Scenario = "match", TimeoutSeconds = 100 });

        Assert.That(passed, Is.False);
        Assert.That(detail, Does.Contain("timed out"));
        Assert.That(client.Now, Is.EqualTo(100).Within(2));
    }

    [Test]
    public async Task Queue_QueuesAndLeavesTheQueue()
    {
        FakeAutoplayClient client = new FakeAutoplayClient();

        (bool passed, string detail) = await RunAsync(client, new AutoplayOptions { Scenario = "queue" });

        Assert.That(passed, Is.True, detail);
        Assert.That(client.Presses, Is.EqualTo(new[] { "Play", "LeaveQueue" }));
    }

    [Test]
    public async Task Reconnect_PressesReconnectUntilTheServerIsBack()
    {
        FakeAutoplayClient client = new FakeAutoplayClient();
        client.OnLine = line =>
        {
            if (!AutoplayLog.TryParseMilestone(line, out string name))
                return;
            if (name == AutoplayLog.ServerMayStopMilestone)
                client.ServerIsUp = false;
            else if (name == AutoplayLog.ServerMayStartMilestone)
                client.ServerComesBackAt = client.Now + 5;
        };

        (bool passed, string detail) = await RunAsync(client, new AutoplayOptions { Scenario = "reconnect" });

        Assert.That(passed, Is.True, detail);
        Assert.That(client.Presses.Count(press => press == "Reconnect"), Is.GreaterThan(1), "it presses again after a Reconnect that failed");
        Assert.That(client.State.IsOnMenuReadyToPlay, Is.True);
    }

    [Test]
    public async Task UnknownScenario_Fails()
    {
        FakeAutoplayClient client = new FakeAutoplayClient();

        (bool passed, string detail) = await RunAsync(client, new AutoplayOptions { Scenario = "dance" });

        Assert.That(passed, Is.False);
        Assert.That(detail, Does.Contain("unknown scenario 'dance'"));
    }

    [Test]
    public async Task Video_SavesEveryFrameOfTheRecordingInOrder()
    {
        FakeAutoplayClient client = new FakeAutoplayClient { ReplayFrameCount = 130, ReplayLoadsAt = 5 };

        (bool passed, string detail) = await RunAsync(client, new AutoplayOptions { Scenario = "video", CaptureDirectory = "frames" });

        Assert.That(passed, Is.True, detail);
        Assert.That(detail, Is.EqualTo("130 frames"));
        Assert.That(client.ShownReplayFrames, Is.EqualTo(Enumerable.Range(0, 130)), "each frame is shown once, in order");
        Assert.That(client.Captures, Is.EqualTo(Enumerable.Range(0, 130).Select(VideoScenario.FormatFrameName)), "each frame is saved after it is shown");
        Assert.That(client.Captures.First(), Is.EqualTo("00000"));
        Assert.That(client.Presses, Is.Empty, "a playback takes no input");
    }

    [Test]
    public async Task Video_WithAFrameLimit_SavesOnlyTheFirstFrames()
    {
        FakeAutoplayClient client = new FakeAutoplayClient { ReplayFrameCount = 130 };

        (bool passed, string detail) = await RunAsync(client, new AutoplayOptions { Scenario = "video", CaptureDirectory = "frames", FrameLimit = 12 });

        Assert.That(passed, Is.True, detail);
        Assert.That(client.Captures.Count, Is.EqualTo(12));
        Assert.That(client.Captures.Last(), Is.EqualTo("00011"));
    }

    [Test]
    public async Task Video_FailsWithoutARecordingOrADirectory()
    {
        FakeAutoplayClient noRecording = new FakeAutoplayClient();
        (bool passed, string detail) = await RunAsync(noRecording, new AutoplayOptions { Scenario = "video", CaptureDirectory = "frames" });
        Assert.That(passed, Is.False);
        Assert.That(detail, Does.Contain("megaton-replay"));

        FakeAutoplayClient noDirectory = new FakeAutoplayClient { ReplayFrameCount = 130 };
        (passed, detail) = await RunAsync(noDirectory, new AutoplayOptions { Scenario = "video" });
        Assert.That(passed, Is.False);
        Assert.That(detail, Does.Contain("megaton-capture"));
        Assert.That(noDirectory.ShownReplayFrames, Is.Empty);
    }

    [Test]
    public void Options_AreReadFromACommandLine_WithOneDashOrTwo()
    {
        AutoplayOptions? godot = AutoplayOptions.TryParse(new[] { "--server-port", "9339", "--megaton-autoplay", "reconnect", "--megaton-timeout", "150", "--megaton-capture", "out/dir" });
        AutoplayOptions? unity = AutoplayOptions.TryParse(new[] { "-batchmode", "-megaton-autoplay", "-megaton-signals", "C:/out/signals" });

        Assert.That(godot!.Scenario, Is.EqualTo("reconnect"));
        Assert.That(godot.TimeoutSeconds, Is.EqualTo(150));
        Assert.That(godot.CaptureDirectory, Is.EqualTo("out/dir"));
        Assert.That(godot.SignalDirectory, Is.Null);
        Assert.That(unity!.Scenario, Is.EqualTo("match"), "the scenario defaults to match");
        Assert.That(unity.SignalDirectory, Is.EqualTo("C:/out/signals"));
        Assert.That(AutoplayOptions.TryParse(new[] { "--megaton-autoplay", "video", "--megaton-frames", "120" })!.FrameLimit, Is.EqualTo(120));
        Assert.That(() => AutoplayOptions.TryParse(new[] { "--megaton-autoplay", "video", "--megaton-frames", "0" }), Throws.ArgumentException);
        Assert.That(AutoplayOptions.TryParse(new[] { "--megaton-timeout", "150" }), Is.Null, "nothing runs without megaton-autoplay");
        Assert.That(() => AutoplayOptions.TryParse(new[] { "--megaton-autoplay", "--megaton-timeout", "soon" }), Throws.ArgumentException);
    }

    [Test]
    public void Options_ReadBackFromTheCommandLineTheyFormat()
    {
        AutoplayOptions options = new AutoplayOptions { Scenario = "video", TimeoutSeconds = 90.5, CaptureDirectory = "out/frames", SignalDirectory = "out/signals", FrameLimit = 30 };

        AutoplayOptions? read = AutoplayOptions.TryParse(options.FormatArguments(path => "/client/" + path).ToArray());

        Assert.That((read!.Scenario, read.TimeoutSeconds, read.CaptureDirectory, read.SignalDirectory, read.FrameLimit),
            Is.EqualTo(("video", 90.5, "/client/out/frames", "/client/out/signals", (int?)30)));
        Assert.That(AutoplayOptions.TryParse(new AutoplayOptions().FormatArguments(path => path).ToArray())!.TimeoutSeconds, Is.EqualTo(double.PositiveInfinity));
    }

    [Test]
    public void LogLines_AreParsedBehindAnEnginesOwnPrefix()
    {
        Assert.That(AutoplayLog.TryParseVerdict("12:00:01 INFO " + AutoplayLog.FormatVerdict(true, "3 launches, result Lost"), out bool passed, out string detail), Is.True);
        Assert.That(passed, Is.True);
        Assert.That(detail, Is.EqualTo("3 launches, result Lost"));
        Assert.That(AutoplayLog.TryParseVerdict(AutoplayLog.FormatVerdict(false, "timed out"), out passed, out detail), Is.True);
        Assert.That(passed, Is.False);
        Assert.That(detail, Is.EqualTo("timed out"));
        Assert.That(AutoplayLog.TryParseVerdict(AutoplayLog.FormatStep("reached the menu"), out _, out _), Is.False);

        Assert.That(AutoplayLog.TryParseMilestone(AutoplayLog.FormatMilestone(AutoplayLog.ServerMayStopMilestone) + "\r", out string milestone), Is.True);
        Assert.That(milestone, Is.EqualTo(AutoplayLog.ServerMayStopMilestone));
        Assert.That(AutoplayLog.TryParseFact(AutoplayLog.FormatFact(AutoplayLog.MatchFact, "Match:12=34"), out string name, out string value), Is.True);
        Assert.That((name, value), Is.EqualTo((AutoplayLog.MatchFact, "Match:12=34")));
    }
}
