using Game.ClientCore;
using Game.ClientTesting;

namespace Game.ClientCore.Tests.ClientTesting;

/// <summary>
/// A client for the scenario tests: a small imitation of the game's screens that the scenarios press through, on a
/// clock that only <see cref="WaitAsync"/> moves, so a five-minute round takes no time.
/// </summary>
internal sealed class FakeAutoplayClient : IAutoplayClient
{
    public const double BriefingSeconds = 3;
    public const double RoundSeconds    = 300;

    public readonly AutoplayState State = new AutoplayState { Connection = AutoplayConnection.Connected, CanPressPlay = true };
    public readonly List<string>  Lines = new List<string>();
    public readonly List<string>  Presses = new List<string>();
    public readonly List<string>  Captures = new List<string>();

    /// <summary>Whether a tap on a city launches the armed warhead.</summary>
    public bool TapsLaunch = true;

    /// <summary>Whether the matchmaker seats the player by itself after a second in the queue, as its fill wait does.</summary>
    public bool MatchmakerSeatsByItself;

    /// <summary>Whether the game server answers. Off, a session is lost and Reconnect fails.</summary>
    public bool ServerIsUp = true;

    /// <summary>When on the clock a server that is down comes back.</summary>
    public double ServerComesBackAt = double.PositiveInfinity;

    /// <summary>How many frames the recorded match has that the client shows, or 0 when it shows none.</summary>
    public int ReplayFrameCount;

    /// <summary>When on the clock the client has loaded its recorded match.</summary>
    public double ReplayLoadsAt;

    public readonly List<int> ShownReplayFrames = new List<int>();

    /// <summary>Runs after each line the scenario logs, for a test that acts on a milestone.</summary>
    public Action<string>? OnLine;

    public double Now { get; private set; }

    double _queuedAt     = double.PositiveInfinity;
    double _roundStartAt = double.PositiveInfinity;
    double _rechargedAt;

    public Task<AutoplayState> ReadStateAsync()
    {
        Update();
        return Task.FromResult(State);
    }

    void Update()
    {
        if (Now >= ServerComesBackAt)
            ServerIsUp = true;
        if (!ServerIsUp && State.Connection == AutoplayConnection.Connected)
        {
            State.Connection        = AutoplayConnection.Lost;
            State.CanPressReconnect = true;
            State.CanPressPlay      = false;
        }
        if (State.Screen == ClientScreen.FindingMatch && MatchmakerSeatsByItself && Now >= _queuedAt + 1)
            TakeSeat();
        if (State.Screen == ClientScreen.Briefing && Now >= _roundStartAt)
            State.Screen = ClientScreen.Match;
        if (State.Screen == ClientScreen.Match || State.Screen == ClientScreen.Eliminated)
        {
            State.SecondsUntilRoundEnd = _roundStartAt + RoundSeconds - Now;
            State.ReadyWarheads        = Now >= _rechargedAt && State.ArmedWarhead == null ? new[] { 10, 50 } : Array.Empty<int>();
            if (Now >= _roundStartAt + RoundSeconds)
            {
                State.Screen               = ClientScreen.RoundOver;
                State.Result               = "Won";
                State.SecondsUntilRoundEnd = null;
                State.ArmedWarhead         = null;
                State.ReadyWarheads        = Array.Empty<int>();
                State.TargetableCities     = Array.Empty<int>();
            }
        }
    }

    /// <summary>Put the player in a match whose round started <paramref name="secondsIntoRound"/> ago.</summary>
    public void StartInMatch(double secondsIntoRound)
    {
        TakeSeat();
        _roundStartAt = Now - secondsIntoRound;
        State.Screen  = ClientScreen.Match;
    }

    void TakeSeat()
    {
        State.Screen        = ClientScreen.Briefing;
        State.MatchId       = "Match:0000000001";
        State.Nations       = new[] { "Guest 1 (you)", "CPU Alpha", "CPU Beta", "CPU Gamma" };
        State.IsInQueue     = false;
        State.CanActInQueue = false;
        _roundStartAt       = Now + BriefingSeconds;
    }

    public Task PressAsync(AutoplayButton button)
    {
        Update();
        Presses.Add(button.ToString());
        switch (button)
        {
            case AutoplayButton.Play when State.IsOnMenuReadyToPlay:
                State.Screen        = ClientScreen.FindingMatch;
                State.CanPressPlay  = false;
                State.IsInQueue     = true;
                State.CanActInQueue = true;
                _queuedAt           = Now;
                break;
            case AutoplayButton.StartNow when State.Screen == ClientScreen.FindingMatch && State.CanActInQueue:
                TakeSeat();
                break;
            case AutoplayButton.LeaveQueue when State.Screen == ClientScreen.FindingMatch && State.CanActInQueue:
                ReturnToMenu();
                break;
            case AutoplayButton.ReturnToMenu when State.Screen == ClientScreen.RoundOver:
                ReturnToMenu();
                break;
            case AutoplayButton.Reconnect when State.CanPressReconnect:
                if (ServerIsUp)
                {
                    State.Connection        = AutoplayConnection.Connected;
                    State.CanPressReconnect = false;
                    ReturnToMenu();
                }
                break;
            default:
                throw new InvalidOperationException($"{button} cannot be pressed on {State.Screen}");
        }
        return Task.CompletedTask;
    }

    void ReturnToMenu()
    {
        State.Screen        = ClientScreen.Menu;
        State.CanPressPlay  = true;
        State.IsInQueue     = false;
        State.CanActInQueue = false;
        State.MatchId       = null;
        State.Result        = null;
        State.Nations       = Array.Empty<string>();
    }

    public Task PressWarheadAsync(int megatons)
    {
        Update();
        if (State.Screen != ClientScreen.Match || !State.ReadyWarheads.Contains(megatons))
            throw new InvalidOperationException($"The {megatons} MT warhead cannot be pressed");
        Presses.Add($"Warhead{megatons}");
        State.ArmedWarhead     = megatons;
        State.ReadyWarheads    = Array.Empty<int>();
        State.TargetableCities = new[] { 11, 12, 13 };
        return Task.CompletedTask;
    }

    public Task TapCityAsync(int cityId)
    {
        Update();
        if (!State.TargetableCities.Contains(cityId))
            throw new InvalidOperationException($"City {cityId} is not a target");
        Presses.Add($"City{cityId}");
        if (TapsLaunch)
        {
            State.ArmedWarhead     = null;
            State.TargetableCities = Array.Empty<int>();
            State.MissilesInFlight = new[] { $"{Presses.Count} from Guest 1" };
            _rechargedAt           = Now + 20;
        }
        return Task.CompletedTask;
    }

    public Task WaitAsync(double seconds)
    {
        Now += seconds;
        return Task.CompletedTask;
    }

    public Task CaptureAsync(string path)
    {
        Captures.Add(Path.GetFileNameWithoutExtension(path));
        return Task.CompletedTask;
    }

    public Task<int> ReadReplayFrameCountAsync() => Task.FromResult(Now >= ReplayLoadsAt ? ReplayFrameCount : 0);

    public Task ShowReplayFrameAsync(int frame)
    {
        if (frame < 0 || frame >= ReplayFrameCount)
            throw new InvalidOperationException($"The recording has no frame {frame}");
        ShownReplayFrames.Add(frame);
        return Task.CompletedTask;
    }

    public void WriteLogLine(string line)
    {
        Lines.Add(line);
        OnLine?.Invoke(line);
    }

    /// <summary>The run's verdict line, or a failure of the test when the run wrote none.</summary>
    public (bool Passed, string Detail) ReadVerdict()
    {
        foreach (string line in Lines)
        {
            if (AutoplayLog.TryParseVerdict(line, out bool passed, out string detail))
                return (passed, detail);
        }
        Assert.Fail("The run wrote no verdict. It logged:\n" + string.Join("\n", Lines));
        return default;
    }
}
