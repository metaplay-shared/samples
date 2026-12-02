using Game.Logic;
using Game.Logic.Tests;
using Metaplay.Core;

namespace Game.ClientCore.Tests;

/// <summary>
/// The playback of a recorded match: its clock, the recorded launches and arming, and the presenter showing it from one
/// nation's side.
/// </summary>
[TestFixture]
public class MatchReplayTests
{
    static readonly EntityId Self  = TestMatches.Nation(1);
    static readonly EntityId Rival = TestMatches.Nation(2);

    // The Mt10 starts charging on the round's first tick after the briefing and is ready 6 s later, at tick 111.
    const long ArmTick    = 115;
    const long LaunchTick = 120;
    const long EndTick    = 300;

    sealed class CountingListener : IMatchModelClientListener
    {
        public int Changes;
        public void MatchChanged() => Changes++;
    }

    /// <summary>A match of two players in its briefing, in which <see cref="Self"/> fires a Mt10 at the rival's first city.</summary>
    static MatchRecording CreateRecording()
    {
        MatchModel match = TestModels.StartTimeline(new MatchModel());
        match.EntityId = EntityId.Create(EntityKindGame.Match, 1);
        foreach (EntityId nation in new[] { Self, Rival })
            match.AddNation(nation, new MatchNationState($"Nation {nation.Value}", Enumerable.Repeat(MatchModel.PopulationPerCity, MatchModel.CitiesPerNation)));

        MatchLaunchMissile launch = new MatchLaunchMissile(WarheadType.Mt10, Rival, targetCityIndex: 0);
        launch.ValidateOnServer(Self);
        List<MatchRecordingAction> actions = new List<MatchRecordingAction> { new MatchRecordingAction(LaunchTick, launch, ArmTick) };
        return new MatchRecording(match, actions, EndTick, cameraLatitude: 10, cameraLongitude: -20);
    }

    [Test]
    public void TheClockRunsSixFramesATick()
    {
        MatchReplay replay = new MatchReplay(CreateRecording(), new CountingListener());
        Assert.That(replay.FrameCount, Is.EqualTo(EndTick * 6 + 1));

        replay.SeekToFrame(61);
        Assert.That(replay.CurrentTickFractional, Is.EqualTo(61 / 6.0));
        Assert.That(replay.Model.CurrentTick, Is.EqualTo(10));
        Assert.That(replay.Now - replay.Recording.InitialModel.TimeAtFirstTick, Is.EqualTo(MetaDuration.FromMilliseconds(1017)));

        replay.SeekToFrame(int.MaxValue / 2);
        Assert.That(replay.CurrentTickFractional, Is.EqualTo(EndTick), "the clock stops at the recording's end");
    }

    [Test]
    public void ARecordedLaunchRunsAtItsTickAndTellsTheListener()
    {
        CountingListener listener = new CountingListener();
        MatchReplay replay = new MatchReplay(CreateRecording(), listener);
        int changesAtStart = listener.Changes;

        replay.SeekToTick(LaunchTick - 0.5);
        Assert.That(replay.Model.Missiles, Is.Empty);
        Assert.That(replay.Model.Nations[Self].HasReady(WarheadType.Mt10), Is.True);

        replay.SeekToTick(LaunchTick);
        Assert.That(replay.Model.Missiles.Select(missile => (missile.Owner, missile.TargetNation)), Is.EqualTo(new[] { (Self, Rival) }));
        Assert.That(listener.Changes, Is.GreaterThan(changesAtStart));

        replay.SeekToTick(LaunchTick + MatchModel.MissileTravelTicks);
        Assert.That(replay.Model.Nations[Rival].Cities[0].Population, Is.EqualTo(MatchModel.PopulationPerCity - 10));
    }

    [Test]
    public void SeekingBackStartsTheMatchOver()
    {
        MatchReplay replay = new MatchReplay(CreateRecording(), new CountingListener());
        replay.SeekToTick(200);
        MatchModel later = replay.Model;

        replay.SeekToTick(100);
        Assert.That(replay.Model, Is.Not.SameAs(later));
        Assert.That(replay.Model.CurrentTick, Is.EqualTo(100));
        Assert.That(replay.Model.Missiles, Is.Empty);

        replay.SeekToTick(200);
        Assert.That(replay.Model.Nations[Rival].TotalPopulation, Is.EqualTo(later.Nations[Rival].TotalPopulation));
    }

    [Test]
    public void APlayerShowsTheWarheadArmedFromItsArmTickUntilTheLaunch()
    {
        MatchReplay replay = new MatchReplay(CreateRecording(), new CountingListener());

        replay.SeekToTick(ArmTick - 0.5);
        Assert.That(replay.ComputeArmedWarhead(Self), Is.Null);
        replay.SeekToTick(ArmTick);
        Assert.That(replay.ComputeArmedWarhead(Self), Is.EqualTo(WarheadType.Mt10));
        Assert.That(replay.ComputeArmedWarhead(Rival), Is.Null);
        replay.SeekToTick(LaunchTick - 0.1);
        Assert.That(replay.ComputeArmedWarhead(Self), Is.EqualTo(WarheadType.Mt10));
        replay.SeekToTick(LaunchTick);
        Assert.That(replay.ComputeArmedWarhead(Self), Is.Null);
    }

    [Test]
    public void ARecordingReadsBackFromItsBytes()
    {
        MatchRecording recording = MatchRecording.Deserialize(CreateRecording().Serialize());
        Assert.That((recording.EndTick, recording.CameraLatitude, recording.CameraLongitude), Is.EqualTo((EndTick, 10f, -20f)));
        Assert.That(recording.Actions.Select(action => (action.Tick, action.ArmTick, ((MatchLaunchMissile)action.Action).Owner)),
            Is.EqualTo(new[] { (LaunchTick, ArmTick, Self) }));

        MatchReplay replay = new MatchReplay(recording, new CountingListener());
        Assert.That(replay.FindNationInSeat(1), Is.EqualTo(Rival));
        Assert.That(replay.FindNationInSeat(2), Is.Null);
        replay.SeekToTick(EndTick);
        Assert.That(replay.Model.Nations[Rival].Cities[0].Population, Is.EqualTo(MatchModel.PopulationPerCity - 10));
    }

    [Test]
    public void ThePresenterShowsAPlaybackFromOneNationAtItsClock()
    {
        MatchmakingFlow flow = new MatchmakingFlow(new MatchClient(), _ => { }, new EmptyMatchModelClientListener());
        MatchPresenter presenter = new MatchPresenter(flow, TestMatches.Topology);
        MatchReplay replay = new MatchReplay(CreateRecording(), new CountingListener());

        replay.SeekToFrame(60);
        presenter.Update(replay, Self);
        Assert.That((presenter.Screen, presenter.SceneStartsOver), Is.EqualTo((ClientScreen.Briefing, true)));
        Assert.That(presenter.Hud.SecondsUntilStart, Is.EqualTo(4.0));

        replay.SeekToTick(ArmTick + 1);
        presenter.Update(replay, Self);
        Assert.That((presenter.Screen, presenter.Hud.ArmedWarhead), Is.EqualTo((ClientScreen.Match, (WarheadType?)WarheadType.Mt10)));
        Assert.That(presenter.CurrentTickFractional, Is.EqualTo(ArmTick + 1));
        Assert.That(presenter.Scene.Cities.Any(city => city.Targetable), Is.True);

        Assert.That(presenter.ToggleArmed(WarheadType.Mt10), Is.False, "a playback takes no taps");
        Assert.That(presenter.Hud.ArmedWarhead, Is.EqualTo((WarheadType?)WarheadType.Mt10));

        replay.SeekToTick(LaunchTick + 1);
        presenter.Update(replay, Self);
        Assert.That(presenter.Hud.ArmedWarhead, Is.Null);
        Assert.That(presenter.Scene.Missiles, Has.Count.EqualTo(1));
        Assert.That(presenter.Scene.Cities.Any(city => city.Targetable), Is.False);
    }

    /// <summary>
    /// The recording the clients play back for their videos still plays as recorded: every player's launch in it
    /// runs. A change to the match rules can break it, and <c>tools/MatchScript</c> then records it again.
    /// </summary>
    [Test]
    public void TheShowcaseRecordingRunsEveryLaunch()
    {
        string path = Path.Combine(TestContext.CurrentContext.TestDirectory, "Replays", "showcase.bin");
        MatchRecording recording = MatchRecording.Deserialize(File.ReadAllBytes(path));
        MatchReplay replay = new MatchReplay(recording, new CountingListener());
        replay.SeekToTick(recording.EndTick);

        foreach ((EntityId nationId, MatchNationState nation) in replay.Model.Nations)
        {
            if (MatchModel.IsCpuNation(nationId))
                continue;
            int recorded = recording.Actions.Count(action => action.Action is MatchLaunchMissile launch && launch.Owner == nationId);
            Assert.That(nation.LaunchCount, Is.EqualTo(recorded), nation.Name);
        }
        Assert.That(recording.Actions, Is.Not.Empty);
    }
}

/// <summary>A recorded match as a client shows it: the frame it is on, and where the camera faces.</summary>
[TestFixture]
public class ReplayPlaybackTests
{
    static MatchPresenter CreatePresenter() =>
        new MatchPresenter(new MatchmakingFlow(new MatchClient(), _ => { }, new EmptyMatchModelClientListener()), TestMatches.Topology);

    static byte[] ReadShowcase() => File.ReadAllBytes(Path.Combine(TestContext.CurrentContext.TestDirectory, "Replays", "showcase.bin"));

    static ReplayPlayback CreatePlayback(bool advancesByItself) =>
        new ReplayPlayback(ReadShowcase(), seatIndex: 1, advancesByItself, new EmptyMatchModelClientListener());

    [Test]
    public void TryCreateFromArguments_CreatesThePlaybackTheSwitchesAskFor()
    {
        EmptyMatchModelClientListener listener = new EmptyMatchModelClientListener();

        Assert.That(ReplayPlayback.TryCreateFromArguments(new[] { "--server-port", "1" }, _ => ReadShowcase(), listener, out _, out string noError), Is.Null);
        Assert.That(noError, Is.Null, "no replay switches is not an error");

        ReplayPlayback playback = ReplayPlayback.TryCreateFromArguments(new[] { "--megaton-replay", "showcase.bin", "--megaton-replay-seat", "2" }, _ => ReadShowcase(), listener, out string description, out string error);
        Assert.That(error, Is.Null);
        Assert.That(playback.NationId, Is.EqualTo(new ReplayPlayback(ReadShowcase(), seatIndex: 2, advancesByItself: true, listener).NationId));
        Assert.That(description, Is.EqualTo($"'showcase.bin' from seat 2, {playback.FrameCount} frames"));

        Assert.That(ReplayPlayback.TryCreateFromArguments(new[] { "-megaton-replay", "showcase.bin", "-megaton-replay-seat", "x" }, _ => ReadShowcase(), listener, out _, out string seatError), Is.Null);
        Assert.That(seatError, Does.StartWith("Invalid replay switches: "));

        Assert.That(ReplayPlayback.TryCreateFromArguments(new[] { "-megaton-replay", "none.bin" }, _ => throw new System.IO.FileNotFoundException("no such file"), listener, out _, out string fileError), Is.Null);
        Assert.That(fileError, Is.EqualTo("Cannot show the recorded match 'none.bin': no such file"));

        Assert.That(ReplayPlayback.TryCreateFromArguments(new[] { "-megaton-replay", "showcase.bin", "-megaton-replay-seat", "9" }, _ => ReadShowcase(), listener, out _, out string noSeatError), Is.Null);
        Assert.That(noSeatError, Does.Contain("no seat 9"));
    }

    [Test]
    public void AnEngineClientsPlaybackGoesOneFrameUpPerUpdateUntilAFrameIsSet()
    {
        ReplayPlayback playback = CreatePlayback(advancesByItself: true);
        MatchPresenter presenter = CreatePresenter();
        Assert.That(ReplayPlayback.CountFramesWhenShown(playback, presenter), Is.EqualTo(0), "the presenter does not show it yet");

        Assert.That(playback.Update(presenter), Is.True);
        Assert.That(playback.Update(presenter), Is.True);
        Assert.That(playback.ShownFrame, Is.EqualTo(1));
        Assert.That(ReplayPlayback.CountFramesWhenShown(playback, presenter), Is.EqualTo(playback.FrameCount));

        playback.SetFrame(40);
        Assert.That((playback.Update(presenter), playback.ShownFrame), Is.EqualTo((true, 40)));
        Assert.That((playback.Update(presenter), playback.ShownFrame), Is.EqualTo((false, 40)), "it stays on the frame it was given");
    }

    [Test]
    public void AWebClientsPlaybackStaysOnItsFirstFrame()
    {
        ReplayPlayback playback = CreatePlayback(advancesByItself: false);
        MatchPresenter presenter = CreatePresenter();

        playback.Update(presenter);
        Assert.That((playback.Update(presenter), playback.ShownFrame), Is.EqualTo((false, 0)));
    }

    [Test]
    public void ASeatTheRecordingLacksIsRefused() =>
        Assert.That(() => new ReplayPlayback(ReadShowcase(), seatIndex: 9, advancesByItself: true, new EmptyMatchModelClientListener()),
            Throws.ArgumentException);

    [Test]
    public void TheCameraFacesWhereTheSwitchSaysOrElseWhereTheRecordingSays()
    {
        ReplayPlayback playback = CreatePlayback(advancesByItself: true);

        Assert.That(ReplayOptions.ComputeCameraDirection(null, null, out string? warning), Is.Null);
        Assert.That(ReplayOptions.ComputeCameraDirection(null, playback, out warning), Is.EqualTo(playback.CameraDirection));
        Assert.That(ReplayOptions.ComputeCameraDirection("15,-10", playback, out warning), Is.EqualTo(WorldData.ComputeDirection(15, -10)));
        Assert.That(warning, Is.Null);

        Assert.That(ReplayOptions.ComputeCameraDirection("north", playback, out warning), Is.EqualTo(playback.CameraDirection));
        Assert.That(warning, Does.Contain("north"));
    }

    [Test]
    public void TheCameraSwitchIsReadWithOneDashOrTwoAndTakesANegativeLatitude()
    {
        Assert.That(ReplayOptions.FindCameraSwitch(new[] { "--megaton-camera", "-15,10" }), Is.EqualTo("-15,10"));
        Assert.That(ReplayOptions.FindCameraSwitch(new[] { "-megaton-replay", "a.bin", "-megaton-camera", "7,10" }), Is.EqualTo("7,10"));
        Assert.That(ReplayOptions.FindCameraSwitch(new[] { "megaton-camera", "7,10" }), Is.Null);
        Assert.That(ReplayOptions.FindCameraSwitch(new[] { "--megaton-camera" }), Is.Null);
    }
}

/// <summary>The engine clients' switches for showing a recorded match.</summary>
[TestFixture]
public class ReplayOptionsTests
{
    [Test]
    public void TheSwitchesAreReadWithOneDashOrTwo()
    {
        ReplayOptions? options = ReplayOptions.TryParse(new[] { "--megaton-replay", "showcase.bin", "-megaton-replay-seat", "2" });
        Assert.That(options, Is.Not.Null);
        Assert.That((options!.RecordingPath, options.SeatIndex), Is.EqualTo(("showcase.bin", 2)));

        options = ReplayOptions.TryParse(new[] { "--megaton-replay", "showcase.bin" });
        Assert.That(options!.SeatIndex, Is.EqualTo(0));
    }

    [Test]
    public void WithoutAReplayThereAreNoOptions() =>
        Assert.That(ReplayOptions.TryParse(new[] { "--megaton-capture", "frames", "--megaton-camera", "10,20" }), Is.Null);

    [TestCase("--megaton-replay")]
    [TestCase("--megaton-replay", "showcase.bin", "--megaton-replay-seat", "two")]
    [TestCase("--megaton-replay", "showcase.bin", "--megaton-replay-seat", "-1")]
    public void AMissingOrBadValueThrows(params string[] args) =>
        Assert.That(() => ReplayOptions.TryParse(args), Throws.ArgumentException);
}
