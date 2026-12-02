// TEST CODE. Not part of the game: see ClientTesting/README.md.

// The test project that plays the web client compiles this file too, with nullable annotations on.
#nullable disable

using System.Threading.Tasks;

namespace Game.ClientTesting
{
    /// <summary>
    /// Test code: lose the game server on the menu and reconnect. The test that runs the scenario stops the server at
    /// <see cref="AutoplayLog.ServerMayStopMilestone"/> and starts it again at
    /// <see cref="AutoplayLog.ServerMayStartMilestone"/>. Meanwhile the scenario presses Reconnect whenever the
    /// connection overlay offers it, until the client is back on the menu.
    /// </summary>
    public static class ReconnectScenario
    {
        /// <summary>How long the game server may take to start again, in seconds.</summary>
        const double ServerStartTimeoutSeconds = 300;

        public static async Task<string> PlayAsync(AutoplayRun run)
        {
            await run.WaitUntilAsync("the menu", AutoplayRun.StepTimeoutSeconds, s => s.IsOnMenuReadyToPlay);
            await run.CaptureAsync("1-menu");
            run.LogMilestone(AutoplayLog.ServerMayStopMilestone);

            // The client may first reconnect on its own, and then waits for the player.
            await run.WaitUntilAsync("the connection overlay's Reconnect", 2 * AutoplayRun.StepTimeoutSeconds,
                s => s.Connection == AutoplayConnection.Lost && s.CanPressReconnect, toleratesLostConnection: true);
            await run.CaptureAsync("2-connection-lost");
            run.LogMilestone(AutoplayLog.ServerMayStartMilestone);

            int    presses  = 0;
            double deadline = run.ReadSeconds() + ServerStartTimeoutSeconds;
            while (true)
            {
                run.CheckRunTimeout("reconnecting");
                AutoplayState state = await run.ReadStateAsync();
                if (state.IsOnMenuReadyToPlay)
                    break;
                if (run.ReadSeconds() > deadline)
                    throw new AutoplayFailedException($"timed out reconnecting ({state.Describe()})");
                if (state.Connection == AutoplayConnection.Lost && state.CanPressReconnect)
                {
                    await run.PressAsync(AutoplayButton.Reconnect);
                    presses++;
                }
                await run.WaitAsync(1);
            }
            run.Log("reached the menu after reconnecting");
            await run.CaptureAsync("3-reconnected");
            return $"reconnected after {presses} presses of Reconnect";
        }
    }
}
