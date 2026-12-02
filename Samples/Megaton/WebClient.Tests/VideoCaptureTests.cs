using Game.ClientTesting;
using WebClient.Tests.Autoplay;

namespace WebClient.Tests;

/// <summary>
/// Captures each of Megaton's clients playing back the showcase recording, with the video scenario of
/// <c>ClientTesting/</c> (<c>docs/video-capture.md</c>). As a test it saves the first frames only, which shows that
/// the client steps the recording and saves what it draws. With <c>E2E_VIDEO_CAPTURE=1</c> it saves every frame and
/// encodes them as <c>video/&lt;client&gt;.mp4</c> in the run's output directory: 60 frames a second at a constant
/// rate, and in step with the other clients' videos frame by frame.
/// </summary>
[TestFixture]
public class VideoCaptureTests : MegatonPageTest
{
    /// <summary>Whether to capture the whole recording and encode it, instead of testing with its first frames.</summary>
    static readonly bool CapturesWholeVideo = E2EStack.Setting("E2E_VIDEO_CAPTURE") == "1";

    /// <summary>The <c>&lt;lat&gt;,&lt;lon&gt;</c> the camera faces instead of where the recording says, from <c>E2E_VIDEO_CAMERA</c>.</summary>
    static readonly string? Camera = E2EStack.Setting("E2E_VIDEO_CAMERA");

    /// <summary>
    /// How many frames the test saves: a second and a half, in which the briefing's countdown changes on every client.
    /// </summary>
    const int TestFrameCount = 90;

    [TestCaseSource(typeof(ClientLauncher), nameof(ClientLauncher.AllNames))]
    public async Task Video(string client)
    {
        ClientLauncher launcher = ClientLauncher.GetOrSkipTest(client);

        string outputDirectory = Path.Combine(MegatonStack.OutputDirectory, "video", launcher.Name);
        string framesDirectory = Path.Combine(outputDirectory, "frames");
        if (Directory.Exists(framesDirectory))
            Directory.Delete(framesDirectory, recursive: true);
        Directory.CreateDirectory(framesDirectory);

        AutoplayOptions options = new AutoplayOptions
        {
            Scenario         = "video",
            CaptureDirectory = framesDirectory,
            FrameLimit       = CapturesWholeVideo ? null : TestFrameCount,
            TimeoutSeconds   = CapturesWholeVideo ? double.PositiveInfinity : 5 * 60,
        };
        AutoplayReport report = new AutoplayReport(launcher.Name);
        try
        {
            await launcher.RunAsync(options, report, new ClientRunContext(Browser, Watch, outputDirectory, Camera));
        }
        finally
        {
            await File.WriteAllLinesAsync(Path.Combine(outputDirectory, "autoplay.log"), report.Lines);
        }
        Assert.That(report.Passed, Is.True, report.Describe());

        string[] frames = Directory.GetFiles(framesDirectory, "?????.png").Order(StringComparer.Ordinal).ToArray();
        Assert.That(frames, Is.Not.Empty, $"the {launcher.Name} client saved no frames in {framesDirectory}");
        for (int frame = 0; frame < frames.Length; frame++)
            Assert.That(Path.GetFileNameWithoutExtension(frames[frame]), Is.EqualTo(VideoScenario.FormatFrameName(frame)), "the frames are numbered from 0 without gaps");

        if (!CapturesWholeVideo)
        {
            Assert.That(frames.Length, Is.EqualTo(TestFrameCount));
            Assert.That(await File.ReadAllBytesAsync(frames[^1]), Is.Not.EqualTo(await File.ReadAllBytesAsync(frames[0])),
                "the last frame differs from the first, so the screen follows the recording's clock");
            return;
        }

        string videoPath = Path.Combine(MegatonStack.OutputDirectory, "video", launcher.Name + ".mp4");
        Encode(framesDirectory, videoPath);
        TestContext.Progress.WriteLine($"[{launcher.Name}] encoded {frames.Length} frames -> {videoPath}");
    }

    /// <summary>
    /// Encode the frames as H.264 at 60 frames a second, constant rate, which is the playback's own rate
    /// (<c>MatchReplay.FramesPerSecond</c>). Every client's frames are encoded the same way.
    /// </summary>
    static void Encode(string framesDirectory, string videoPath)
    {
        (int ExitCode, string Output)? encoded = ProcessClientLauncher.RunTool("ffmpeg", TimeSpan.FromMinutes(10), workingDirectory: null,
            "-y", "-loglevel", "error", "-framerate", "60", "-i", Path.Combine(framesDirectory, "%05d.png"),
            "-c:v", "libx264", "-preset", "slow", "-crf", "16", "-pix_fmt", "yuv420p", "-r", "60", "-movflags", "+faststart", videoPath);

        if (encoded == null)
            Assert.Fail($"ffmpeg could not be started. The frames are in {framesDirectory}.");
        Assert.That(encoded!.Value.ExitCode, Is.EqualTo(0), $"ffmpeg failed: {encoded.Value.Output}");
    }
}
