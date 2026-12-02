// TEST CODE. Not part of the game: see ClientTesting/README.md.

// The test project that plays the web client compiles this file too, with nullable annotations on.
#nullable disable

using System;
using System.Globalization;
using System.Threading.Tasks;

namespace Game.ClientTesting
{
    /// <summary>
    /// Test code: save a recorded match as the frames of a video that runs at an even 60 frames a second
    /// (<c>docs/video-capture.md</c>). The client shows the recording in place of a live match
    /// (<c>megaton-replay</c>), and the scenario steps it one frame at a time: show frame <c>n</c>, save it, and go on
    /// to the next, however long the client takes to draw each. Every client saves the same frames of the same
    /// recording, so their videos are in step with each other.
    /// </summary>
    public static class VideoScenario
    {
        /// <summary>The size of every client's video frames, in pixels, 1:2.</summary>
        public const int FrameWidth = 896, FrameHeight = 1792;

        /// <summary>How long the client may take to start and load the recording, in seconds.</summary>
        const double LoadTimeoutSeconds = 2 * AutoplayRun.StepTimeoutSeconds;

        public static async Task<string> PlayAsync(AutoplayRun run)
        {
            if (run.Options.CaptureDirectory == null)
                throw new AutoplayFailedException("the video scenario needs megaton-capture, the directory to save its frames in");

            int recordedFrames = await run.WaitForReplayAsync(LoadTimeoutSeconds);
            int frameCount     = Math.Min(recordedFrames, run.Options.FrameLimit ?? recordedFrames);
            run.Log($"saving {frameCount} of the recording's {recordedFrames} frames");
            for (int frame = 0; frame < frameCount; frame++)
            {
                run.CheckRunTimeout($"at frame {frame}");
                await run.ShowReplayFrameAsync(frame);
                await run.SaveFrameAsync(FormatFrameName(frame));
                if (frame % 60 == 59)
                    run.Log($"saved {frame + 1} of {frameCount} frames");
            }
            return $"{frameCount} frames";
        }

        /// <summary>The name a frame is saved under: its number in five digits, from <c>00000</c>.</summary>
        public static string FormatFrameName(int frame) => frame.ToString("00000", CultureInfo.InvariantCulture);
    }
}
