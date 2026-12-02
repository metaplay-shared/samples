// TEST CODE. Not part of the game: see ClientTesting/README.md.

// The test project that plays the web client compiles this file too, with nullable annotations on.
#nullable disable

using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;

namespace Game.ClientTesting
{
    /// <summary>A step of an autoplay scenario failed.</summary>
    public sealed class AutoplayFailedException : Exception
    {
        public AutoplayFailedException(string message) : base(message) { }
    }

    /// <summary>
    /// Test code: one run of a scenario on a client, with what every scenario's steps share: the waits and their
    /// timeouts, the run's own timeout, the presses and the log.
    /// </summary>
    public sealed class AutoplayRun
    {
        /// <summary>How long a step that needs only the server's answer may take, in seconds.</summary>
        public const double StepTimeoutSeconds = 60;

        /// <summary>How often a wait reads the client's state, in seconds.</summary>
        const double PollIntervalSeconds = 0.1;

        readonly IAutoplayClient _client;
        readonly Func<double>    _readSeconds;
        readonly double          _deadline;
        string                   _loggedInFlight = "";
        bool                     _hasCreatedCaptureDirectory;

        public AutoplayOptions Options { get; }

        /// <param name="readSeconds">
        /// The clock the timeouts are measured by, in seconds, or null for the time since the run started.
        /// </param>
        public AutoplayRun(IAutoplayClient client, AutoplayOptions options, Func<double> readSeconds = null)
        {
            _client = client;
            Options = options;
            if (readSeconds == null)
            {
                Stopwatch elapsed = Stopwatch.StartNew();
                readSeconds = () => elapsed.Elapsed.TotalSeconds;
            }
            _readSeconds = readSeconds;
            _deadline    = _readSeconds() + options.TimeoutSeconds;
        }

        /// <summary>Reads the client's state, and logs the missiles in flight when they have changed.</summary>
        public async Task<AutoplayState> ReadStateAsync()
        {
            AutoplayState state = await _client.ReadStateAsync();
            string inFlight = string.Join(", ", state.MissilesInFlight);
            if (state.ShowsMatch && inFlight != _loggedInFlight)
            {
                _loggedInFlight = inFlight;
                Log($"in flight: [{inFlight}]");
            }
            return state;
        }

        /// <summary>
        /// Wait until the client's state satisfies <paramref name="condition"/>, and return that state. Fails with
        /// the name of the step and the last state when it takes longer than <paramref name="timeoutSeconds"/> or
        /// the run's timeout, and, unless <paramref name="toleratesLostConnection"/>, when the client waits for the
        /// player to reconnect.
        /// </summary>
        public async Task<AutoplayState> WaitUntilAsync(string step, double timeoutSeconds, Func<AutoplayState, bool> condition, bool toleratesLostConnection = false)
        {
            double stepDeadline = _readSeconds() + timeoutSeconds;
            while (true)
            {
                AutoplayState state = await ReadStateAsync();
                if (condition(state))
                {
                    Log($"reached {step}");
                    return state;
                }
                if (state.Connection == AutoplayConnection.Lost && !toleratesLostConnection)
                    throw new AutoplayFailedException($"lost the connection waiting for {step} ({state.Describe()})");
                double now = _readSeconds();
                if (now > stepDeadline || now > _deadline)
                    throw new AutoplayFailedException($"timed out waiting for {step} ({state.Describe()})");
                await _client.WaitAsync(PollIntervalSeconds);
            }
        }

        /// <summary>Whether the test has given the signal <paramref name="name"/> (<see cref="AutoplayOptions.SignalDirectory"/>).</summary>
        public bool HasSignal(string name) =>
            Options.SignalDirectory != null && File.Exists(Path.Combine(Options.SignalDirectory, name));

        /// <summary>Wait until the test gives the signal <paramref name="name"/>. Fails when the run times out first.</summary>
        public async Task WaitForSignalAsync(string name)
        {
            while (!HasSignal(name))
            {
                CheckRunTimeout($"waiting for the test's signal '{name}'");
                await _client.WaitAsync(PollIntervalSeconds);
            }
            Log($"got the signal '{name}'");
        }

        /// <summary>
        /// With a signal directory, tell the test that the client is on the menu, and wait for its signal to press Play.
        /// A test starts its clients first and has them queue only while it holds the queue.
        /// </summary>
        public async Task WaitForPlaySignalAsync()
        {
            if (Options.SignalDirectory == null)
                return;
            LogMilestone(AutoplayLog.OnMenuMilestone);
            await WaitForSignalAsync(AutoplayOptions.PlaySignal);
        }

        /// <summary>Fail when the run has taken longer than its timeout.</summary>
        public void CheckRunTimeout(string step)
        {
            if (_readSeconds() > _deadline)
                throw new AutoplayFailedException($"the run timed out {step}");
        }

        /// <summary>The time on the clock the timeouts are measured by, in seconds.</summary>
        public double ReadSeconds() => _readSeconds();

        public Task PressAsync(AutoplayButton button)
        {
            Log($"press {button}");
            return _client.PressAsync(button);
        }

        public Task PressWarheadAsync(int megatons)
        {
            Log($"press the {megatons} MT warhead");
            return _client.PressWarheadAsync(megatons);
        }

        public Task TapCityAsync(int cityId)
        {
            Log($"tap city {cityId}");
            return _client.TapCityAsync(cityId);
        }

        public Task WaitAsync(double seconds) => _client.WaitAsync(seconds);

        /// <summary>Save a screenshot once the screen has had <paramref name="settleSeconds"/> to finish its transition.</summary>
        public async Task CaptureAsync(string name, double settleSeconds = 0.5)
        {
            if (Options.CaptureDirectory == null)
                return;
            if (settleSeconds > 0)
                await _client.WaitAsync(settleSeconds);
            await SaveFrameAsync(name);
        }

        /// <summary>
        /// Wait until the client shows a recorded match, and return how many frames it has. Fails when the client
        /// shows none within <paramref name="timeoutSeconds"/>.
        /// </summary>
        public async Task<int> WaitForReplayAsync(double timeoutSeconds)
        {
            double stepDeadline = _readSeconds() + timeoutSeconds;
            while (true)
            {
                int frameCount = await _client.ReadReplayFrameCountAsync();
                if (frameCount > 0)
                    return frameCount;
                double now = _readSeconds();
                if (now > stepDeadline || now > _deadline)
                    throw new AutoplayFailedException("timed out waiting for the client to show a recorded match: it shows one when started with megaton-replay");
                await _client.WaitAsync(PollIntervalSeconds);
            }
        }

        public Task ShowReplayFrameAsync(int frame) => _client.ShowReplayFrameAsync(frame);

        /// <summary>
        /// Save what the screen shows now as <c>&lt;name&gt;.png</c> in the capture directory, with no time to settle:
        /// a video frame.
        /// </summary>
        public Task SaveFrameAsync(string name)
        {
            if (!_hasCreatedCaptureDirectory)
            {
                Directory.CreateDirectory(Options.CaptureDirectory);
                _hasCreatedCaptureDirectory = true;
            }
            return _client.CaptureAsync(Path.Combine(Options.CaptureDirectory, name + ".png"));
        }

        public void Log(string text) => _client.WriteLogLine(AutoplayLog.FormatStep(text));

        public void LogMilestone(string name) => _client.WriteLogLine(AutoplayLog.FormatMilestone(name));

        public void LogFact(string name, string value) => _client.WriteLogLine(AutoplayLog.FormatFact(name, value));
    }
}
