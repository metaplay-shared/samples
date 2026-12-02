// TEST CODE. Not part of the game: see ClientTesting/README.md.

// The test project that plays the web client compiles this file too, with nullable annotations on.
#nullable disable

using System;
using System.Linq;
using System.Threading.Tasks;
using Game.ClientCore;

namespace Game.ClientTesting
{
    /// <summary>
    /// Test code: play one match as a player would. Press Play and Start now, arm the smallest ready warhead and tap
    /// an enemy city with it until the round is over for the player, and return to the menu from the round's result.
    /// With <see cref="AutoplayOptions.SignalDirectory"/> it presses Play and Start now when the test signals it to,
    /// so that several clients join one match.
    /// </summary>
    public static class MatchScenario
    {
        /// <summary>How long after the round's end the client may take to show the result, in seconds.</summary>
        const double RoundEndMarginSeconds = 60;

        public static async Task<string> PlayAsync(AutoplayRun run)
        {
            // A session starts in the match an earlier run of the same player left, until its round has ended. Play stays
            // disabled while that match loads.
            AutoplayState state = await run.WaitUntilAsync("the menu or an earlier match", AutoplayRun.StepTimeoutSeconds,
                s => s.IsOnMenuReadyToPlay || (s.Connection == AutoplayConnection.Connected && s.ShowsMatch));
            if (state.ShowsMatch)
            {
                run.Log("the session starts in an earlier match");
                await WaitForRoundOverAsync(run, state);
                await run.PressAsync(AutoplayButton.ReturnToMenu);
            }

            await run.WaitUntilAsync("the menu", AutoplayRun.StepTimeoutSeconds, s => s.IsOnMenuReadyToPlay);
            await run.CaptureAsync("1-menu", settleSeconds: 2);
            bool signalled = run.Options.SignalDirectory != null;
            await run.WaitForPlaySignalAsync();
            await run.PressAsync(AutoplayButton.Play);

            // When another client starts the match, the matchmaker may seat the player before a read sees the dialog.
            state = await run.WaitUntilAsync("the match-finding dialog", AutoplayRun.StepTimeoutSeconds,
                s => s.ShowsMatch || (s.Screen == ClientScreen.FindingMatch && s.CanActInQueue));
            if (!state.ShowsMatch)
            {
                await run.CaptureAsync("2-finding-match");
                if (signalled)
                {
                    run.LogMilestone(AutoplayLog.QueuedMilestone);
                    state = await run.WaitUntilAsync("a seat or the signal to start", AutoplayRun.StepTimeoutSeconds,
                        s => s.ShowsMatch || (s.CanActInQueue && run.HasSignal(AutoplayOptions.StartNowSignal)));
                }
                if (!state.ShowsMatch)
                    await run.PressAsync(AutoplayButton.StartNow);
            }

            state = await run.WaitUntilAsync("a seat in a match", AutoplayRun.StepTimeoutSeconds, s => s.ShowsMatch && s.MatchId != null);
            run.LogFact(AutoplayLog.MatchFact, state.MatchId);
            run.LogMilestone(AutoplayLog.SeatedMilestone);
            run.Log($"nations: {string.Join(", ", state.Nations)}");
            if (state.Screen == ClientScreen.Briefing)
                await run.CaptureAsync("3-briefing", settleSeconds: 1);

            state = await run.WaitUntilAsync("the round", AutoplayRun.StepTimeoutSeconds, s => s.Screen != ClientScreen.Briefing);
            await run.CaptureAsync("4-match", settleSeconds: 1);
            int launches = await PlayRoundAsync(run);

            state = await run.ReadStateAsync();
            if (state.Screen == ClientScreen.Eliminated)
                await run.CaptureAsync("7-eliminated");
            state = await WaitForRoundOverAsync(run, state);
            string result = state.Result;
            await run.CaptureAsync("8-round-over", settleSeconds: 1);
            await run.PressAsync(AutoplayButton.ReturnToMenu);

            await run.WaitUntilAsync("the menu after the match", AutoplayRun.StepTimeoutSeconds, s => s.IsOnMenuReadyToPlay);
            await run.CaptureAsync("9-menu-after-match", settleSeconds: 2);
            if (launches == 0)
                throw new AutoplayFailedException("the round ended without a launch");
            return $"{launches} launches, result {result}";
        }

        /// <summary>
        /// Press the tile of a warhead that the last read state had ready. The round goes on between the read and the
        /// press, so the tile can be gone by then: the player's nation fell, or the round ended. The press then fails,
        /// and that is not a failure of the scenario. A press that fails while the warhead is still ready is one.
        /// </summary>
        static async Task PressReadyWarheadAsync(AutoplayRun run, int megatons)
        {
            try
            {
                await run.PressWarheadAsync(megatons);
            }
            catch (Exception ex)
            {
                AutoplayState state = await run.ReadStateAsync();
                if (state.Screen == ClientScreen.Match && state.ReadyWarheads.Contains(megatons))
                    throw;
                run.Log($"the {megatons} MT warhead could not be pressed, and is not ready any more ({ex.GetType().Name})");
            }
        }

        /// <summary>
        /// Arm the smallest ready warhead and tap a city the globe offers as a target, until the round is over for the
        /// player. Returns how many taps launched a missile.
        /// </summary>
        static async Task<int> PlayRoundAsync(AutoplayRun run)
        {
            int  launches         = 0;
            int  nextTarget       = 0;
            bool capturedArmed    = false;
            bool capturedMissiles = false;
            while (true)
            {
                run.CheckRunTimeout("playing the round");
                AutoplayState state = await run.ReadStateAsync();
                if (state.Connection == AutoplayConnection.Lost)
                    throw new AutoplayFailedException($"lost the connection playing the round ({state.Describe()})");
                if (state.Screen != ClientScreen.Match)
                    return launches;

                if (state.ArmedWarhead == null)
                {
                    if (state.ReadyWarheads.Count > 0)
                        await PressReadyWarheadAsync(run, state.ReadyWarheads[0]);
                    await run.WaitAsync(0.2);
                    continue;
                }
                if (state.TargetableCities.Count == 0)
                {
                    await run.WaitAsync(0.2);
                    continue;
                }

                if (!capturedArmed)
                {
                    capturedArmed = true;
                    await run.CaptureAsync("5-armed");
                }

                // A different city each time, so that the launches do not all go at one nation.
                await run.TapCityAsync(state.TargetableCities[nextTarget++ % state.TargetableCities.Count]);
                await run.WaitAsync(0.5);
                AutoplayState afterTap = await run.ReadStateAsync();
                if (afterTap.Screen == ClientScreen.Match && afterTap.ArmedWarhead == null)
                    launches++;

                if (!capturedMissiles && afterTap.MissilesInFlight.Count >= 3)
                {
                    capturedMissiles = true;
                    await run.CaptureAsync("6-missiles");
                }
            }
        }

        /// <summary>Wait for the round's result, for as long as the round has left.</summary>
        static Task<AutoplayState> WaitForRoundOverAsync(AutoplayRun run, AutoplayState state)
        {
            double timeout = (state.SecondsUntilRoundEnd ?? 0) + AutoplayRun.StepTimeoutSeconds + RoundEndMarginSeconds;
            return run.WaitUntilAsync("the round's result", timeout, s => s.Screen == ClientScreen.RoundOver);
        }
    }
}
