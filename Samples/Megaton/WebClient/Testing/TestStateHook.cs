// TEST CODE. Not part of the game: see ClientTesting/README.md.

using System.Text.Json;
using System.Text.Json.Serialization;
using Game.ClientCore;
using Game.ClientTesting;
using Microsoft.JSInterop;
using WebClient.Services;
using WebClientBase.Services;

namespace WebClient.Testing;

/// <summary>
/// Test code: hands the end-to-end tests the client's <see cref="AutoplayState"/>, which the browser tests and the
/// autoplay scenarios of <c>ClientTesting/</c> read as they play this client through the browser. The tests call
/// <see cref="Get"/> from the page, as <c>DotNet.invokeMethodAsync('WebClient', 'GetAutoplayState')</c>
/// (WebClient.Tests' <c>PlaywrightAutoplayClient</c>). The scenarios press the page's own buttons.
/// </summary>
public static class TestStateHook
{
    /// <summary>The client service, set when it is created.</summary>
    internal static MetaplayClientService? Client;

    /// <summary>The client's state as <see cref="AutoplayState"/> JSON, or null before the client service exists.</summary>
    [JSInvokable("GetAutoplayState")]
    public static string? Get()
    {
        MetaplayClientService? client = Client;
        if (client == null)
            return null;

        // A lost session shows the connection overlay, with Reconnect when reconnecting can help
        // (WebClientBase/Components/ConnectionOverlay.razor).
        AutoplayConnection connection = AutoplayConnection.Connecting;
        if (client.ConnectionLost != null)
            connection = AutoplayConnection.Lost;
        else if (client.ConnectionStatus == ConnectionStatus.Connected)
            connection = AutoplayConnection.Connected;

        AutoplayState state = AutoplayStateReader.ReadState(client.Matchmaking, client.Presenter, connection,
            canPressReconnect: client.ConnectionLost?.IsRetryable == true);
        return JsonSerializer.Serialize(state, AutoplayStateJson.Default.AutoplayState);
    }

    /// <summary>
    /// Sends a Play request without the Play button. A press disables the button until the server answers, so the
    /// browser tests use this for a second Play while the first is unanswered.
    /// </summary>
    [JSInvokable("SendPlayRequest")]
    public static void SendPlayRequest() => Client?.Matchmaking.FindMatch();

    // The video scenario steps the page through a recorded match one frame at a time (docs/video-capture.md):
    // wwwroot/js/capture.js calls the three methods below from the page. They do nothing unless the page shows a
    // recorded match (?megaton-replay).

    /// <summary>How many frames the recorded match has, at <see cref="MatchReplay.FramesPerSecond"/>, or 0 without one.</summary>
    [JSInvokable("GetReplayFrameCount")]
    public static int GetReplayFrameCount() => ReplayPlayback.CountFramesWhenShown(Client?.Playback, Client?.Presenter);

    /// <summary>Set the recorded match's clock to <paramref name="frame"/>, which the client's next frame shows.</summary>
    [JSInvokable("ShowReplayFrame")]
    public static void ShowReplayFrame(int frame) => Client?.Playback?.SetFrame(frame);

    /// <summary>
    /// The frame the client's last frame showed, or -1. Once it is the frame asked for, the screens and the globe's
    /// scene show it.
    /// </summary>
    [JSInvokable("GetShownReplayFrame")]
    public static int GetShownReplayFrame() => Client?.Playback?.ShownFrame ?? -1;
}

/// <summary>The source-generated serializer for <see cref="AutoplayState"/>, which a trimmed client can still run.</summary>
[JsonSerializable(typeof(AutoplayState))]
internal partial class AutoplayStateJson : JsonSerializerContext { }
