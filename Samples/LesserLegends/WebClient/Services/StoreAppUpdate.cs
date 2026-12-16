using Microsoft.JSInterop;
using ConnectionLostEvent = Metaplay.Core.Session.ConnectionLostEvent;
using ConnectionLostReason = Metaplay.Core.Session.ConnectionLostReason;

namespace WebClient.Services;

/// <summary>
/// What the store app does with a client the server refuses as too old (docs/design/store-app.md). The connection
/// overlay (WebClientBase) offers Reload for it, which fetches the new client in a browser, and in an app that updates
/// its client runs the live update. In an app that does not, a reload starts the same client again, so there the game
/// sends the player to the store instead: the client service keeps the loss from the overlay
/// (<see cref="MetaplayClientService"/>), and <c>Components/StoreUpdateDialog.razor</c> shows the game's own dialog.
/// </summary>
public sealed class StoreAppUpdate
{
    readonly IJSRuntime _js;
    /// <summary>The wrapper's module (WebClient/scripts/native-shell.ts), once imported.</summary>
    IJSObjectReference? _shell;

    /// <summary>
    /// How the app updates its client, once the wrapper has answered: <c>on</c> or <c>off</c> in the app, and null in a
    /// browser, before the answer and when asking failed.
    /// </summary>
    string? _liveUpdate;

    /// <summary>The wrapper has answered, after <see cref="TakesLoss"/> may have answered otherwise.</summary>
    public event Action? OnChanged;

    public StoreAppUpdate(IJSRuntime js)
    {
        _js = js;
    }

    /// <summary>
    /// Ask the wrapper once whether the client runs in the app, and how the app updates its client. A failure is logged
    /// and leaves the client as in a browser. Never throws.
    /// </summary>
    public async Task StartAsync()
    {
        try
        {
            _shell = await _js.InvokeAsync<IJSObjectReference>("import", "./native-shell.js");
            if (!await _shell.InvokeAsync<bool>("isNative"))
                return;
            // How the start found the app updates its client (native-shell.js liveUpdate).
            _liveUpdate = await _shell.InvokeAsync<string>("liveUpdate");
            OnChanged?.Invoke();
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[{nameof(StoreAppUpdate)}] Could not ask the app how it updates: {ex.Message}");
        }
    }

    static bool IsTooOld(ConnectionLostEvent? lost) => lost?.Reason == ConnectionLostReason.ClientVersionTooOld;

    /// <summary>Whether the game shows its own dialog for <paramref name="lost"/>, which sends the player to the store.</summary>
    public bool TakesLoss(ConnectionLostEvent? lost) => IsTooOld(lost) && _liveUpdate == "off";

    /// <summary>
    /// Whether the overlay's Reload for <paramref name="lost"/> runs the app's live update, which then has to expect a
    /// newer client (<see cref="ExpectUpdateAsync"/>).
    /// </summary>
    public bool ReloadUpdates(ConnectionLostEvent? lost) => IsTooOld(lost) && _liveUpdate == "on";

    /// <summary>Tell the live update that the next start must find a newer client (native-shell.js expectUpdate).</summary>
    public async Task ExpectUpdateAsync() => await _shell!.InvokeVoidAsync("expectUpdate");

    /// <summary>Open the app's page in the store.</summary>
    public async Task OpenStoreAsync() => await _shell!.InvokeVoidAsync("openStore");
}
