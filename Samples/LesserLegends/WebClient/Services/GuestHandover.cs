using System.Net.Http;
using System.Text;
using System.Text.Json;
using Game.Logic;
using Metaplay.Client;
using Metaplay.Core;
using Metaplay.Core.Client;
using Metaplay.Core.GameEngineIntegration;
using Metaplay.Unity;
using Microsoft.AspNetCore.Components;
using WebClientBase.Services;

namespace WebClient.Services;

/// <summary>
/// Carries a guest from a Safari tab into the installed web app (docs/design/installed-web-app.md). Safari gives an app added to the
/// home screen or the Dock storage of its own, and copies only the site's cookies into it.
/// <list type="bullet">
/// <item><b>Arming</b>, in the tab: once a session runs, the server parks the stored credential under a single-use code,
/// and the page writes the code into a cookie. A session start, the page coming back into view and opening the install
/// instructions arm.</item>
/// <item><b>Exchange</b>, in the installed app: before the first session, with no stored credential, the app sends the
/// cookie's code to the public web API, stores the credential it gets back in the SDK's own credentials store, and deletes
/// the cookie. Any failure leaves the app to start as a new guest.</item>
/// </list>
/// </summary>
public sealed class GuestHandover
{
    /// <summary>How long the boot waits for the exchange before it goes on as a new guest.</summary>
    static readonly TimeSpan ExchangeTimeout = TimeSpan.FromSeconds(4);

    /// <summary>How long a mint over the session may take before the attempt is dropped.</summary>
    static readonly TimeSpan MintTimeout = TimeSpan.FromSeconds(10);

    readonly InstallService    _install;
    readonly NavigationManager _navigation;
    readonly int?              _publicApiPort;
    readonly HttpClient        _http = new HttpClient { Timeout = ExchangeTimeout };

    // Arms again each time the page comes back into view, from the first arming on.
    IDisposable _pageShown;

    // When the code this tab holds is replaced, and for whom it is held.
    DateTime? _renewAfter;
    string    _heldFor;
    Task      _arming;
    bool      _armingDeliberate;

    /// <summary>The player of the running session, or null between sessions. Set by the client service.</summary>
    public string SessionPlayer { get; set; }

    /// <summary>What the handover last did, for the browser tests and the console, or null when it has done nothing.</summary>
    public HandoverOutcome? Outcome { get; private set; }

    // When the code the tab last armed expires.
    DateTime? _armedUntil;

    /// <summary>
    /// How long the code this tab last armed has left, for the install instructions, or null when the tab holds no live code:
    /// it has armed none, the code has expired, the server refused, or a mint was sent and its answer lost, after which the
    /// server may have taken the code back. It stays while a new code is being minted, so the instructions do not change
    /// under the player.
    /// </summary>
    public TimeSpan? ArmedTimeLeft => GuestHandoverRules.TimeLeft(_armedUntil, DateTime.UtcNow);

    public GuestHandover(InstallService install, NavigationManager navigation)
    {
        _install       = install;
        _navigation    = navigation;
        _publicApiPort = StartPage.Query.GetNonNegativeInt("publicApiPort") is int port and > 0 and < 65536 ? port : null;
    }

    Uri Page => new Uri(_navigation.Uri);

    static CredentialsStore CredentialStore() => new CredentialsStore(new DefaultMetaplayConnectionDelegate().GetGuestCredentialsSlotName());

    #region Exchange

    /// <summary>
    /// Before the client is created, which is when the SDK reads the stored credential: in an installed app with no
    /// stored credential, trade the cookie's code for the guest it carries and store it in the SDK's credentials store.
    /// One attempt per launch, bounded by <see cref="ExchangeTimeout"/>; any failure leaves the app to start as a new
    /// guest. Never throws.
    /// </summary>
    public async Task ExchangeBeforeStartAsync()
    {
        try
        {
            EnvironmentConfig environment = IEnvironmentConfigProvider.Get();
            if (environment.ConnectionEndpointConfig.IsOfflineMode)
                return;

            // A stored credential is never replaced, so the tab that armed a code never spends it, and an app that already
            // has a guest never loses it. Checked first, so a returning player's start waits on nothing else.
            if (await CredentialStore().TryGetGuestCredentialsAsync() != null)
                return;

            await _install.StartAsync();
            if (_install.Route != InstallRoute.Installed)
                return;
            Uri    page = Page;
            string code = await _install.ReadCookieAsync(GuestHandoverRules.CookieName);
            if (!GuestHandoverRules.ShouldExchange(_install.Route, page, code))
                return;

            // The resolved endpoint, which names the default '<environment>-public' host when the environment names none.
            Uri url = GuestHandoverRules.ExchangeUrl(environment.ConnectionEndpointConfig.GetServerEndpoint().PublicWebApiUrl, page, _publicApiPort);
            Outcome = url == null ? HandoverOutcome.NoAnswer : await ExchangeAsync(url, code);
            Console.WriteLine($"[GuestHandover] Exchange: {Outcome}");
            // A spent or unknown code is of no further use, so its cookie stops riding on the page's requests. A code that
            // got no answer may still be live, and the SDK stores a new guest only once the server answers, so the cookie
            // stays for a later launch to try, until it expires with the code.
            if (Outcome != HandoverOutcome.NoAnswer)
                await _install.WriteCookieAsync(GuestHandoverRules.ClearingCookie);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[GuestHandover] Exchange failed: {ex.Message}");
            Outcome ??= HandoverOutcome.NoAnswer;
        }
    }

    /// <summary>Send the code, and store the credential that comes back. A credential that cannot be stored is no answer.</summary>
    async Task<HandoverOutcome> ExchangeAsync(Uri url, string code)
    {
        HttpResponseMessage response;
        string body;
        try
        {
            // A plain-text body keeps the request one the browser sends without a preflight.
            response = await _http.PostAsync(url, new StringContent(code, Encoding.UTF8, "text/plain"));
            body     = await response.Content.ReadAsStringAsync();
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return HandoverOutcome.NoAnswer;
        }

        HandoverOutcome answer = GuestHandoverRules.AnswerOf(response.StatusCode);
        if (answer != HandoverOutcome.Adopted)
            return answer;

        GuestCredentials credentials = ParseCredentials(body);
        if (credentials == null)
            return HandoverOutcome.NoAnswer;
        await CredentialStore().StoreGuestCredentialsAsync(credentials);
        return HandoverOutcome.Adopted;
    }

    /// <summary>The credential in the exchange's answer, or null when the body is not one.</summary>
    static GuestCredentials ParseCredentials(string body)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(body);
            JsonElement root = document.RootElement;
            string deviceId  = root.GetProperty("deviceId").GetString();
            string authToken = root.GetProperty("authToken").GetString();
            string playerId  = root.GetProperty("playerId").GetString();
            if (string.IsNullOrEmpty(deviceId) || string.IsNullOrEmpty(authToken) || !EntityId.TryParseFromString(playerId, out EntityId player, out string _))
                return null;
            return new GuestCredentials { DeviceId = deviceId, AuthToken = authToken, PlayerId = player };
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            return null;
        }
    }

    #endregion

    #region Arming

    /// <summary>
    /// Arm the handover in a tab that can install the game: mint a code for the session's player and write it into the
    /// cookie, unless the code held already has more than half its lifetime left. <paramref name="deliberate"/> mints
    /// regardless. A call shares the attempt running, unless it is deliberate and the running one is not, when a
    /// deliberate attempt follows the running one. Never throws.
    /// </summary>
    public Task ArmAsync(bool deliberate)
    {
        if (_arming is { IsCompleted: false } running && (!deliberate || _armingDeliberate))
            return running;
        Task before = _arming ?? Task.CompletedTask;
        _armingDeliberate = deliberate;
        return _arming = ArmOnceAsync(deliberate, before);
    }

    async Task ArmOnceAsync(bool deliberate, Task before)
    {
        // An attempt never throws, so awaiting the one before only orders the two.
        await before;
        // Let the session start that triggered this finish before a request is sent over it.
        await Task.Yield();
        try
        {
            // The connection's own state, since a session can stop without ending, as when its start fails or the client
            // is reset, and a request then waits out MintTimeout.
            string player = SessionPlayer;
            if (player == null || MetaplaySDK.CurrentEnvironmentConfig.ConnectionEndpointConfig.IsOfflineMode
                || MetaplaySDK.Connection?.State is not Metaplay.Core.Session.ConnectionStates.Connected)
                return;
            await _install.StartAsync();
            if (!GuestHandoverRules.ShouldArm(_install.Route, Page))
                return;
            if (!GuestHandoverRules.NeedsNewCode(_renewAfter, _heldFor, player, DateTime.UtcNow, deliberate))
                return;

            GuestCredentials credentials = await CredentialStore().TryGetGuestCredentialsAsync();
            if (credentials == null)
                return;

            WatchPageShown();
            string held = await _install.ReadCookieAsync(GuestHandoverRules.CookieName);

            // The server deletes the held code whatever it answers, so until an answer arrives the tab holds no live code,
            // and the next trigger mints if this attempt gets none.
            _renewAfter = null;
            GuestHandoverMintResponse response;
            try
            {
                using CancellationTokenSource timeout = new CancellationTokenSource(MintTimeout);
                response = await MetaplaySDK.MessageDispatcher.SendRequestAsync<GuestHandoverMintResponse>(
                    new GuestHandoverMintRequest(credentials.DeviceId, credentials.AuthToken, held), timeout.Token);
            }
            catch
            {
                // The request may have reached the server, which then deleted the held code, so the instructions stop
                // promising it.
                _armedUntil = null;
                throw;
            }

            if (response.Code == null || response.LifetimeSeconds <= 0)
            {
                // The server took back the code the cookie held, so the cookie goes too.
                _armedUntil = null;
                await _install.WriteCookieAsync(GuestHandoverRules.ClearingCookie);
                Outcome = HandoverOutcome.Refused;
                return;
            }

            await _install.WriteCookieAsync(GuestHandoverRules.CookieFor(response.Code, response.LifetimeSeconds));
            DateTime mintedAt = DateTime.UtcNow;
            TimeSpan lifetime = TimeSpan.FromSeconds(response.LifetimeSeconds);
            _renewAfter = GuestHandoverRules.RenewAfter(mintedAt, lifetime);
            _heldFor    = player;
            _armedUntil = mintedAt + lifetime;
            Outcome     = HandoverOutcome.Armed;
        }
        catch (Exception ex)
        {
            // The session ended or the browser did not answer. The next trigger tries again.
            Console.WriteLine($"[GuestHandover] Arming failed: {ex.Message}");
        }
    }

    /// <summary>
    /// Arm each time the page comes back into view, which on a tablet is the last thing before the player opens the Share
    /// menu. The SDK reports a shown page as the game unpausing, from <c>pageshow</c> as well as <c>visibilitychange</c>,
    /// since iOS can show a page with <c>pageshow</c> alone.
    /// </summary>
    void WatchPageShown()
    {
        _pageShown ??= IntegrationRegistry.Get<IGameEngineIntegration>().StartAppLifecycleListener(lifecycleEvent =>
        {
            if (lifecycleEvent == AppLifecycleEvent.GameUnpaused)
                _ = ArmAsync(deliberate: false);
        });
    }

    #endregion
}
