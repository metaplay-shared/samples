// TEST CODE. Not part of the game: see ClientTesting/README.md.

// The test project that plays the web client compiles this file too, with nullable annotations on.
#nullable disable

using System.Threading.Tasks;
using Game.ClientCore;

namespace Game.ClientTesting
{
    /// <summary>Test code: press Play, wait in the queue, press Leave queue, and be back on the menu with Play ready.</summary>
    public static class QueueScenario
    {
        public static async Task<string> PlayAsync(AutoplayRun run)
        {
            await run.WaitUntilAsync("the menu", AutoplayRun.StepTimeoutSeconds, s => s.IsOnMenuReadyToPlay);
            await run.WaitForPlaySignalAsync();
            await run.PressAsync(AutoplayButton.Play);

            await run.WaitUntilAsync("the queue", AutoplayRun.StepTimeoutSeconds,
                s => s.Screen == ClientScreen.FindingMatch && s.IsInQueue && s.CanActInQueue);
            await run.CaptureAsync("1-queued");
            await run.PressAsync(AutoplayButton.LeaveQueue);

            await run.WaitUntilAsync("the menu after leaving the queue", AutoplayRun.StepTimeoutSeconds, s => s.IsOnMenuReadyToPlay && !s.IsInQueue);
            return "queued and left the queue";
        }
    }
}
