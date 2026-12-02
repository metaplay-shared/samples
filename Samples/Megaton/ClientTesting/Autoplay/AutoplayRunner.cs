// TEST CODE. Not part of the game: see ClientTesting/README.md.

// The test project that plays the web client compiles this file too, with nullable annotations on.
#nullable disable

using System;
using System.Threading.Tasks;

namespace Game.ClientTesting
{
    /// <summary>
    /// Test code: plays one scenario on a client and writes the run's verdict (<see cref="AutoplayLog"/>). An engine
    /// client quits with exit code 0 when <see cref="RunAsync"/> returns true, and with 1 otherwise.
    /// </summary>
    public static class AutoplayRunner
    {
        /// <summary>
        /// The scenario an engine client's command line asks for (<see cref="AutoplayOptions.TryParse"/>), or null when
        /// it asks for none. When the switches are wrong, writes the run's failed verdict through
        /// <paramref name="writeLogLine"/>, sets <paramref name="isInvalid"/> and returns null: the client then quits
        /// with exit code 1.
        /// </summary>
        public static AutoplayOptions ReadOptions(string[] args, Action<string> writeLogLine, out bool isInvalid)
        {
            isInvalid = false;
            try
            {
                return AutoplayOptions.TryParse(args);
            }
            catch (ArgumentException ex)
            {
                writeLogLine(AutoplayLog.FormatVerdict(false, ex.Message));
                isInvalid = true;
                return null;
            }
        }

        /// <param name="readSeconds">The clock of the timeouts, as for <see cref="AutoplayRun"/>.</param>
        public static async Task<bool> RunAsync(IAutoplayClient client, AutoplayOptions options, Func<double> readSeconds = null)
        {
            AutoplayRun run = new AutoplayRun(client, options, readSeconds);
            run.Log($"scenario {options.Scenario}, capture {options.CaptureDirectory ?? "off"}, timeout {options.TimeoutSeconds} s");
            try
            {
                string summary;
                switch (options.Scenario)
                {
                    case "match":     summary = await MatchScenario.PlayAsync(run); break;
                    case "queue":     summary = await QueueScenario.PlayAsync(run); break;
                    case "reconnect": summary = await ReconnectScenario.PlayAsync(run); break;
                    case "video":     summary = await VideoScenario.PlayAsync(run); break;
                    default:
                        throw new AutoplayFailedException($"unknown scenario '{options.Scenario}': there are match, queue, reconnect and video");
                }
                client.WriteLogLine(AutoplayLog.FormatVerdict(true, summary));
                return true;
            }
            catch (Exception ex)
            {
                // A step's own failure says what it waited for. Anything else is a defect of the client or of its
                // autoplay code, so it is reported whole.
                string reason = ex is AutoplayFailedException ? ex.Message : ex.ToString();
                try
                {
                    await run.CaptureAsync("failure", settleSeconds: 0);
                }
                catch (Exception captureFailure)
                {
                    run.Log($"could not save a screenshot of the failure: {captureFailure.Message}");
                }
                client.WriteLogLine(AutoplayLog.FormatVerdict(false, reason));
                return false;
            }
        }
    }
}
