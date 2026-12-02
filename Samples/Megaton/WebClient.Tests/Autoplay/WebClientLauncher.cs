using Game.ClientTesting;
using Microsoft.Playwright;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace WebClient.Tests.Autoplay;

/// <summary>
/// The web client. The scenario runs in this process and plays the client through the browser
/// (<see cref="PlaywrightAutoplayClient"/>), in a browser context of its own, so as a new player.
/// </summary>
internal sealed class WebClientLauncher : ClientLauncher
{
    public override string Name => "web";

    public override int ShowcaseSeat => 0;

    /// <summary>
    /// The size of the game's view in a video, in CSS pixels, at two device pixels each, so that its frames are
    /// <see cref="VideoScenario.FrameWidth"/> by <see cref="VideoScenario.FrameHeight"/>.
    /// </summary>
    const int VideoDeviceScale = 2, VideoViewWidth = VideoScenario.FrameWidth / VideoDeviceScale, VideoViewHeight = VideoScenario.FrameHeight / VideoDeviceScale;

    // The harness always serves the web client, and the fixtures check that it is this build.
    public override string? FindUnavailableReason() => null;

    public override async Task RunAsync(AutoplayOptions options, AutoplayReport report, ClientRunContext context)
    {
        try
        {
            bool isVideo = options.Scenario == "video";
            await using IBrowserContext browser = await context.Browser.NewContextAsync(isVideo
                ? new() { ViewportSize = new() { Width = VideoViewWidth, Height = VideoViewHeight }, DeviceScaleFactor = VideoDeviceScale }
                : null);
            IPage page = context.Watch(await browser.NewPageAsync());
            if (isVideo)
            {
                // The recording plays offline, with no game server. The development controls that float over the
                // game are not part of it.
                string query = $"offline&megaton-replay=replays/showcase.bin&megaton-replay-seat={ShowcaseSeat}";
                if (context.ReplayCamera != null)
                    query += $"&megaton-camera={context.ReplayCamera}";
                await page.GotoAsync(MegatonStack.ClientUrl(query: query));
                await page.AddStyleTagAsync(new() { Content = ".mp-debugbar { display: none !important; }" });
            }
            else
                await page.GotoAsync(MegatonStack.ClientUrl());
            await AutoplayRunner.RunAsync(new PlaywrightAutoplayClient(page, report), options);
        }
        finally
        {
            report.End("the browser could not be driven");
        }
    }
}

/// <summary>
/// The web client as an autoplay scenario plays it: the presses and taps are Playwright's, on the page's own
/// buttons and canvas, and fail when the control is not there to press. The state comes from the client itself
/// (<c>WebClient/Testing/TestStateHook.cs</c>).
/// </summary>
internal sealed class PlaywrightAutoplayClient(IPage page, AutoplayReport report) : IAutoplayClient
{
    /// <summary>How long a control may take to become pressable. The scenario presses when the state says it can.</summary>
    const float PressTimeoutMs = 10000;

    static readonly JsonSerializerOptions StateJson = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };

    const string ReadStateScript =
        """
        async () => {
            if (typeof DotNet === 'undefined')
                return { state: null, error: 'the page has no .NET runtime yet' };
            try {
                return { state: await DotNet.invokeMethodAsync('WebClient', 'GetAutoplayState'), error: null };
            } catch (e) {
                return { state: null, error: String(e) };
            }
        }
        """;

    string? _loggedUnreadReason;

    /// <summary>Why the state could not be read goes into the run's log once for each reason.</summary>
    public async Task<AutoplayState> ReadStateAsync()
    {
        (AutoplayState state, string? unreadReason) = await ReadStateOrReasonAsync(page);
        if (unreadReason != null && unreadReason != _loggedUnreadReason)
            report.AddLine($"the client's state could not be read: {unreadReason}");
        _loggedUnreadReason = unreadReason;
        return state;
    }

    public static async Task<AutoplayState> ReadStateAsync(IPage page) => (await ReadStateOrReasonAsync(page)).State;

    /// <summary>
    /// The state of the client on <paramref name="page"/>, read from the client itself. A page whose state cannot be
    /// read, as while it loads, reads as a client that is connecting, with the reason it could not be read.
    /// </summary>
    public static async Task<(AutoplayState State, string? UnreadReason)> ReadStateOrReasonAsync(IPage page)
    {
        string? json   = null;
        string? reason = null;
        try
        {
            JsonElement result = await page.EvaluateAsync<JsonElement>(ReadStateScript);
            json   = result.GetProperty("state").GetString();
            reason = result.GetProperty("error").GetString() ?? (json == null ? "the client service has not been created yet" : null);
        }
        catch (PlaywrightException e)
        {
            // The page navigated away while it was asked, which a reload does.
            reason = e.Message;
        }
        return json == null
            ? (new AutoplayState { Connection = AutoplayConnection.Connecting }, reason)
            : (JsonSerializer.Deserialize<AutoplayState>(json, StateJson)!, null);
    }

    public Task PressAsync(AutoplayButton button) => FindButton(page, button).ClickAsync(new() { Timeout = PressTimeoutMs });

    /// <summary>One of the page's buttons that a scenario presses, by the name the page gives it.</summary>
    public static ILocator FindButton(IPage page, AutoplayButton button)
    {
        string name = button switch
        {
            AutoplayButton.Play         => "Play",
            AutoplayButton.StartNow     => "Start now",
            AutoplayButton.LeaveQueue   => "Leave queue",
            AutoplayButton.ReturnToMenu => "Return to menu",
            AutoplayButton.Reconnect    => "Reconnect",
            _ => throw new ArgumentOutOfRangeException(nameof(button)),
        };
        return page.GetByRole(AriaRole.Button, new() { Name = name });
    }

    public Task PressWarheadAsync(int megatons) =>
        page.GetByRole(AriaRole.Button, new() { NameRegex = new Regex($"^{megatons} MT warhead") }).ClickAsync(new() { Timeout = PressTimeoutMs });

    public Task TapCityAsync(int cityId) => TapCityAsync(page, cityId);

    /// <summary>
    /// Turn the globe to the city and click where the page draws it, so the tap goes through the globe's own hit test.
    /// The renderer updates its camera at once, so the click needs no rendered frame first, which matters at the 2
    /// frames a second the globe draws under automation.
    /// </summary>
    public static async Task TapCityAsync(IPage page, int cityId)
    {
        JsonElement point = await page.EvaluateAsync<JsonElement>(
            """
            cityId => {
                const globe = document.querySelector('.match__globe canvas').globe;
                globe.focusCity(cityId);
                return globe.screenPositionOf(cityId);
            }
            """, cityId);
        if (point.ValueKind != JsonValueKind.Object)
            throw new AutoplayFailedException($"city {cityId} is not on the visible side of the globe after turning the globe to it");
        await page.Mouse.ClickAsync(point.GetProperty("x").GetSingle(), point.GetProperty("y").GetSingle());
    }

    public Task WaitAsync(double seconds) => Task.Delay(TimeSpan.FromSeconds(seconds));

    public Task CaptureAsync(string path) => page.ScreenshotAsync(new() { Path = path });

    /// <summary>
    /// The page steps a recorded match with <c>wwwroot/js/capture.js</c>, which this imports once the client runs. A
    /// page that does not show the recorded match yet, as while it loads, has no frames.
    /// </summary>
    const string ReadReplayFrameCountScript =
        """
        async () => {
            if (typeof DotNet === 'undefined')
                return 0;
            try {
                window.megatonCapture ??= await import('./js/capture.js');
                return await window.megatonCapture.isReady() ? await window.megatonCapture.getFrameCount() : 0;
            } catch (e) {
                return 0;
            }
        }
        """;

    public async Task<int> ReadReplayFrameCountAsync()
    {
        try
        {
            return await page.EvaluateAsync<int>(ReadReplayFrameCountScript);
        }
        catch (PlaywrightException)
        {
            return 0;
        }
    }

    public Task ShowReplayFrameAsync(int frame) => page.EvaluateAsync("frame => window.megatonCapture.showFrame(frame)", frame);

    public void WriteLogLine(string line) => report.AddLine(line);
}
