// TEST CODE. Not part of the game: see ClientTesting/README.md.

// The test project that plays the web client compiles this file too, with nullable annotations on.
#nullable disable

using System;
using System.Collections.Generic;
using System.Globalization;
using Game.ClientCore;

namespace Game.ClientTesting
{
    /// <summary>
    /// Test code: what an autoplay run is asked to do. An engine client reads it from its command line
    /// (<see cref="TryParse"/>), and runs nothing without <c>megaton-autoplay</c> there.
    /// </summary>
    public sealed class AutoplayOptions
    {
        /// <summary>The scenario to play: <c>match</c>, <c>queue</c>, <c>reconnect</c> or <c>video</c>.</summary>
        public string Scenario = "match";

        /// <summary>
        /// Where the client saves a screenshot of each screen on the way, or null for none. The video scenario saves
        /// its frames here.
        /// </summary>
        public string CaptureDirectory;

        /// <summary>In the video scenario, how many of the recording's frames to save, from the first, or null for all.</summary>
        public int? FrameLimit;

        /// <summary>The run fails when it takes longer than this many seconds.</summary>
        public double TimeoutSeconds = double.PositiveInfinity;

        /// <summary>
        /// In the match scenario, the directory the test signals the run through, or null, so that clients started
        /// separately join the same match. The scenario then presses Play only when the file <see cref="PlaySignal"/>
        /// is there, and Start now only when <see cref="StartNowSignal"/> is, unless the matchmaker seats the player
        /// first. It logs <see cref="AutoplayLog.OnMenuMilestone"/> and <see cref="AutoplayLog.QueuedMilestone"/> as it
        /// starts to wait for each.
        /// </summary>
        public string SignalDirectory;

        /// <summary>The file in <see cref="SignalDirectory"/> that tells the match and queue scenarios to press Play.</summary>
        public const string PlaySignal = "play";

        /// <summary>The file in <see cref="SignalDirectory"/> that tells the match scenario to press Start now.</summary>
        public const string StartNowSignal = "start-now";

        /// <summary>A copy of these options, to change for one run.</summary>
        public AutoplayOptions Copy() => (AutoplayOptions)MemberwiseClone();

        /// <summary>
        /// The options on a client's command line (<see cref="CommandLineSwitches"/>), or null when it has no
        /// <c>megaton-autoplay</c>: <c>megaton-autoplay [scenario]</c>, <c>megaton-capture &lt;directory&gt;</c>,
        /// <c>megaton-timeout &lt;seconds&gt;</c>, <c>megaton-signals &lt;directory&gt;</c> and
        /// <c>megaton-frames &lt;count&gt;</c>.
        /// Throws <see cref="ArgumentException"/> for a value that does not parse.
        /// </summary>
        public static AutoplayOptions TryParse(string[] args)
        {
            Dictionary<string, string> switches = CommandLineSwitches.Parse(args);
            if (!switches.TryGetValue("megaton-autoplay", out string scenario))
                return null;

            AutoplayOptions options = new AutoplayOptions();
            if (scenario != null)
                options.Scenario = scenario;
            switches.TryGetValue("megaton-capture", out string capture);
            switches.TryGetValue("megaton-timeout", out string timeout);
            switches.TryGetValue("megaton-signals", out string signals);
            switches.TryGetValue("megaton-frames", out string frames);
            options.CaptureDirectory = capture;
            options.SignalDirectory  = signals;
            if (timeout != null)
            {
                if (!double.TryParse(timeout, NumberStyles.Float, CultureInfo.InvariantCulture, out double seconds) || seconds <= 0)
                    throw new ArgumentException($"megaton-timeout takes a positive number of seconds, not '{timeout}'");
                options.TimeoutSeconds = seconds;
            }
            if (frames != null)
            {
                if (!int.TryParse(frames, NumberStyles.None, CultureInfo.InvariantCulture, out int frameLimit) || frameLimit <= 0)
                    throw new ArgumentException($"megaton-frames takes a positive number of frames, not '{frames}'");
                options.FrameLimit = frameLimit;
            }
            return options;
        }

        /// <summary>
        /// The command line that <see cref="TryParse"/> reads back as these options, for a test that starts a client.
        /// <paramref name="formatPath"/> turns a directory of this machine into one the client takes.
        /// </summary>
        public List<string> FormatArguments(Func<string, string> formatPath)
        {
            List<string> args = new List<string> { "--megaton-autoplay", Scenario };
            if (!double.IsPositiveInfinity(TimeoutSeconds))
                args.AddRange(new[] { "--megaton-timeout", TimeoutSeconds.ToString(CultureInfo.InvariantCulture) });
            if (CaptureDirectory != null)
                args.AddRange(new[] { "--megaton-capture", formatPath(CaptureDirectory) });
            if (SignalDirectory != null)
                args.AddRange(new[] { "--megaton-signals", formatPath(SignalDirectory) });
            if (FrameLimit is int frameLimit)
                args.AddRange(new[] { "--megaton-frames", frameLimit.ToString(CultureInfo.InvariantCulture) });
            return args;
        }
    }
}
