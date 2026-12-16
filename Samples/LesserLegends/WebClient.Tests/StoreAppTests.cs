using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Playwright;

namespace WebClient.Tests;

/// <summary>
/// The client inside the store app (WebClient/scripts/native-shell.ts), which no test browser can be. The page is given the
/// bridge that Capacitor puts on <c>window.Capacitor</c>, with the plugins the client uses, and the test presses
/// Android's back button through the listener the client registered. The live update's tests give the app an update URL
/// and answer it with a manifest, and the updater plugin records what it is asked to do. That the real wrapper behaves
/// the same is checked by hand in the emulator (docs/publishing.md, Building the store app).
/// </summary>
[TestFixture]
public class StoreAppTests : LegendsPageTest
{
    /// <summary>The bridge, also given to the page by <see cref="BackButtonTests"/>.</summary>
    internal const string Bridge = @"
        window.Capacitor = {
            isNativePlatform: () => true,
            getPlatform: () => 'android',
            Plugins: {
                App: {
                    addListener: (event, listener) => {
                        if (event === 'backButton') window.__pressBack = listener;
                        return Promise.resolve({ remove: () => Promise.resolve() });
                    },
                    getInfo: () => Promise.resolve({ id: 'com.lesserlegends.game', build: '1' }),
                    exitApp: () => { window.__exited = true; return Promise.resolve(); },
                },
            },
        };";

    [Test]
    public async Task InTheApp_TheMenuHasNoInstall_AndBackOpensTheMenuInABattle()
    {
        await Page.AddInitScriptAsync(Bridge);
        await OpenHomeAsync(Page);
        // A test browser offers no install at all, so Install would be hidden anyway: the route says why it is.
        await ExpectTestStateAsync(Page, s => s.InstallRoute == "Installed", "the store app counted as installed");
        await Page.GetByTestId("menu-open").ClickAsync();
        await Expect(Page.GetByTestId("menu-profile")).ToBeVisibleAsync();
        await Expect(Page.GetByTestId("open-install")).ToHaveCountAsync(0);
        await Page.Keyboard.PressAsync("Escape");
        await Expect(Page.GetByTestId("menu")).ToHaveCountAsync(0);

        // Back closes the History dialog, and on the home screen itself it does nothing, where the system would close
        // the app.
        await OpenHistoryAsync(Page);
        await PressBackAsync();
        await Expect(Page.GetByRole(AriaRole.Dialog)).ToHaveCountAsync(0);
        await PressBackAsync();
        await ExpectTestStateAsync(Page, s => s.Screen == "home", "the home screen after back");

        // In a battle, back opens the menu, which holds the way out, and back again closes it. Back answers Stay to
        // the question whether to leave.
        await StartSoloAsync(Page);
        await PressBackAsync();
        await Expect(Page.GetByTestId("menu-leave")).ToBeVisibleAsync();
        await Expect(Page.GetByTestId("menu-reset")).ToHaveCountAsync(0);
        await PressBackAsync();
        await Expect(Page.GetByTestId("menu")).ToHaveCountAsync(0);
        await Page.GetByTestId("menu-open").ClickAsync();
        await Page.GetByTestId("menu-leave").ClickAsync();
        await Expect(Page.GetByTestId("leave-confirm")).ToBeVisibleAsync();
        await PressBackAsync();
        await Expect(Page.GetByTestId("leave-dialog")).ToHaveCountAsync(0);
        await ExpectTestStateAsync(Page, s => s.Screen == "battle", "the battle after back");
    }

    /// <summary>
    /// The SDK's requests to the CDN, here the connection check it makes on every start, are made by the app through
    /// Capacitor's HTTP plugin rather than by the web view, so the CDN need not answer the app's origin with CORS
    /// headers. The plugin here makes the request from the test, outside the page, and answers as it does on Android.
    /// The page's own requests to the CDN fail, as they would from a CDN that sends no CORS headers.
    /// </summary>
    [Test]
    public async Task InTheApp_TheSdksRequestsToTheCdn_AreMadeByTheApp()
    {
        ConcurrentQueue<string> madeByTheApp = new ConcurrentQueue<string>();
        ConcurrentQueue<string> madeByThePage = new ConcurrentQueue<string>();
        await Page.AddInitScriptAsync(Bridge);
        await FakeCapacitorHttpAsync(request =>
        {
            string url = request.GetProperty("url").GetString()!;
            madeByTheApp.Enqueue(url);
            return RequestFromTheTestAsync(url);
        });
        // The SDK reaches a CDN on this machine by a loopback address of its own choosing (127.0.0.1 over IPv4).
        await Page.RouteAsync(new Regex($"^https?://[^/]+:{E2EStack.CdnPort}/"), route =>
        {
            madeByThePage.Enqueue(route.Request.Url);
            return route.AbortAsync();
        });

        await OpenHomeAsync(Page);
        string[] made = madeByTheApp.Select(url => new Uri(url)).Select(uri => $"{uri.Port}{uri.AbsolutePath}").ToArray();
        Assert.That(made, Has.Some.EqualTo($"{E2EStack.CdnPort}/Connectivity/connectivity-test"), "the connection check, made by the app");
        Assert.That(madeByThePage, Is.Empty, "no request to the CDN made by the web view");
        // The page's fetch, which the SDK's requests go through, gives the body the CDN sent: the check's one byte.
        string check = await ReadPageAsync<string>(Page,
            $"() => fetch('http://127.0.0.1:{E2EStack.CdnPort}/Connectivity/connectivity-test').then((r) => r.text())");
        Assert.That(check, Is.EqualTo("y"));
        // A URL that names no host, which the app's HTTP client cannot read, stays the web view's.
        Assert.That(await ReadPageAsync<string>(Page, "() => fetch('data:text/plain,ok').then((r) => r.text())"), Is.EqualTo("ok"));
        Assert.That(madeByTheApp.Where(url => !url.StartsWith("http")), Is.Empty);
    }

    /// <summary>
    /// A server that refuses the client as too old, in an app that does not update its client itself. The game's update
    /// dialog shows in place of the connection overlay's, back and Escape leave it open, and Update opens the store.
    /// </summary>
    [Test]
    public async Task InTheApp_AClientTooOld_IsSentToTheStore()
    {
        await Page.AddInitScriptAsync(Bridge);
        await RefuseTheClientAsTooOldAsync();
        Task<string> opened = await RecordTheStoreAsync();
        await Page.GotoAsync(GameUrl);

        ILocator update = OverlayDialog(Page, "Update the app");
        await Expect(update).ToBeVisibleAsync(new() { Timeout = BootTimeout });
        await Expect(OverlayDialog(Page, "Game updated")).ToHaveCountAsync(0);
        await PressBackAsync();
        await Expect(update).ToBeVisibleAsync();
        // A second Escape with no click between is one the page cannot cancel, and closes the dialog unless it reopens.
        await Page.Keyboard.PressAsync("Escape");
        await Page.Keyboard.PressAsync("Escape");
        await Expect(update).ToHaveJSPropertyAsync("open", true);
        await Expect(update).ToBeVisibleAsync();

        await update.GetByRole(AriaRole.Button, new() { Name = "Update" }).ClickAsync();
        await ExpectTheStoreOpenedAsync(opened);
    }

    /// <summary>In a browser, the same refusal shows the connection overlay's own dialog, whose Reload fetches the new client.</summary>
    [Test]
    public async Task InABrowser_AClientTooOld_GetsTheOverlaysReload()
    {
        await RefuseTheClientAsTooOldAsync();
        await Page.GotoAsync(GameUrl);

        await Expect(OverlayDialog(Page, "Game updated").GetByRole(AriaRole.Button, new() { Name = "Reload" }))
            .ToBeVisibleAsync(new() { Timeout = BootTimeout });
        await Expect(OverlayDialog(Page, "Update the app")).ToHaveCountAsync(0);
    }

    /// <summary>
    /// When asking the app how it updates fails, here because the wrapper's module answers whether it runs in the app with
    /// an empty string, which is no boolean, the connection overlay shows its own dialog for the loss. The install module
    /// reads the same answer as false, so it fails nothing else. The log of the failure tells this apart from a browser,
    /// where the module answers that it is not in the app.
    /// </summary>
    [Test]
    public async Task WhenAskingTheAppFails_TheOverlayShowsItsOwn()
    {
        await Page.RouteAsync("**/native-shell.js", route => route.FulfillAsync(new()
        {
            ContentType = "text/javascript",
            Body = "export function isNative() { return ''; }",
        }));
        Task<string> failureLogged = WaitForLog(Page, "[StoreAppUpdate] Could not ask the app how it updates");
        await RefuseTheClientAsTooOldAsync();
        await Page.GotoAsync(GameUrl);

        await Expect(OverlayDialog(Page, "Game updated").GetByRole(AriaRole.Button, new() { Name = "Reload" }))
            .ToBeVisibleAsync(new() { Timeout = BootTimeout });
        await failureLogged.WaitAsync(TimeSpan.FromSeconds(5));
    }

    /// <summary>
    /// When the app answers how it updates after the loss, here because the wrapper's module answers only once the test
    /// tells it to, the connection overlay shows its own dialog first and the game's in its place once it answers.
    /// The module answers as an app that does not update its client.
    /// The install module reads the same answer without waiting, and sends it to .NET as JSON, so the answer turns into
    /// true there.
    /// </summary>
    [Test]
    public async Task WhenTheAppAnswersLate_TheGamesDialogReplacesTheOverlays()
    {
        await Page.RouteAsync("**/native-shell.js", route => route.FulfillAsync(new()
        {
            ContentType = "text/javascript",
            Body = @"const waiting = [];
            window.__answerTheApp = () => waiting.forEach((resolve) => resolve(true));
            export function isNative() {
                const answer = new Promise((resolve) => waiting.push(resolve));
                answer.toJSON = () => true;
                return answer;
            }
            export function liveUpdate() { return 'off'; }",
        }));
        await RefuseTheClientAsTooOldAsync();
        await Page.GotoAsync(GameUrl);

        await Expect(OverlayDialog(Page, "Game updated")).ToBeVisibleAsync(new() { Timeout = BootTimeout });
        await RunOnPageAsync(Page, "() => window.__answerTheApp()");
        await Expect(OverlayDialog(Page, "Update the app")).ToBeVisibleAsync();
        await Expect(OverlayDialog(Page, "Game updated")).ToHaveCountAsync(0);
    }

    /// <summary>
    /// A server that refuses the client as too old, in an app that updates its client and runs the deployed one. The
    /// connection overlay shows its own Reload, as in a browser, which starts the page again and with it the live update.
    /// </summary>
    [Test]
    public async Task LiveUpdate_AClientTooOld_GetsTheOverlaysReload()
    {
        await GiveTheAppALiveUpdateAsync(minAppBuild: 1, version: RunningVersion);
        await RefuseTheClientAsTooOldAsync();
        await Page.GotoAsync(GameUrl);

        await Expect(OverlayDialog(Page, "Game updated").GetByRole(AriaRole.Button, new() { Name = "Reload" }))
            .ToBeVisibleAsync(new() { Timeout = BootTimeout });
        await Expect(OverlayDialog(Page, "Update the app")).ToHaveCountAsync(0);
        int[] read = await ReadPageAsync<int[]>(Page,
            "() => [window.__updater.downloads.length, sessionStorage.getItem('live-update-expected') === '1' ? 1 : 0]");
        Assert.That(read, Is.EqualTo(new[] { 0, 1 }), "nothing downloaded, and the reload's start waits longer for the manifest");
    }

    /// <summary>
    /// A deployed client that needs a newer build of the app than this one, by its minimum app build or by a manifest
    /// format this app cannot read. The start shows the way to the store in place of the loading spinner, with nothing
    /// downloaded and the client the app has not started. Back closes the app, and Update opens the store.
    /// </summary>
    [TestCase(2, 1)]
    [TestCase(1, 2)]
    public async Task LiveUpdate_ADeployedClientForANewerAppBuild_AsksForTheStore(int minAppBuild, int format)
    {
        await GiveTheAppALiveUpdateAsync(minAppBuild, format: format);
        Task<string> opened = await RecordTheStoreAsync();
        await Page.GotoAsync(GameUrl);

        ILocator update = Page.GetByTestId("update-app");
        await Expect(update).ToBeVisibleAsync();
        await Expect(update).ToHaveRoleAsync(AriaRole.Alert);
        Assert.That(await DownloadsAndBlazorStartedAsync(), Is.EqualTo((0, false)), "nothing downloaded, and the client the app has does not start");
        await PressBackAsync();
        Assert.That(await ReadPageAsync<bool>(Page, "() => window.__exited === true"), Is.True, "back closes the app");

        await update.GetByRole(AriaRole.Button, new() { Name = "Update" }).ClickAsync();
        await ExpectTheStoreOpenedAsync(opened);
    }

    /// <summary>
    /// A CDN that answers the manifest with an error status has nothing this app can update from. The client the app
    /// has starts, as one that does not update itself, so a server that refuses it sends the player to the store.
    /// </summary>
    [Test]
    public async Task LiveUpdate_NoManifestOnTheCdn_StartsTheClientTheAppHas_AsOneThatDoesNotUpdate()
    {
        Func<int> manifestsAsked = await GiveTheAppALiveUpdateAsync(minAppBuild: 1, manifestStatus: 404);
        await Page.GotoAsync(GameUrl);

        await Page.WaitForFunctionAsync("() => " + BlazorStarted, null, Polled);
        JsonElement json = await ReadPageAsync<JsonElement>(Page,
            "() => import('./native-shell.js').then(async (m) => ({ state: await m.liveUpdate(), downloads: window.__updater.downloads.length }))");
        Assert.That(manifestsAsked(), Is.EqualTo(1), "the start asked the CDN for its manifest");
        Assert.That(json.GetProperty("state").GetString(), Is.EqualTo("off"));
        Assert.That(json.GetProperty("downloads").GetInt32(), Is.Zero, "nothing downloaded");
    }

    /// <summary>
    /// A deployed client that differs from the one the app runs is downloaded, file by file, before Blazor starts, and the
    /// app switches to it. A file the CDN serves Brotli-compressed is asked for as such, by the hash of its plain content,
    /// and the app's own files are taken from the app by their hash. The page shows the bytes to download: those of the
    /// files the app does not have, Brotli-compressed where the CDN serves them so.
    /// </summary>
    [Test]
    public async Task LiveUpdate_ANewerClient_IsDownloadedAndSwitchedTo()
    {
        await GiveTheAppALiveUpdateAsync(minAppBuild: 1);
        await Page.GotoAsync(GameUrl);

        await Page.WaitForFunctionAsync("() => window.__updater.switched.length > 0", null, Polled);
        JsonElement json = await ReadPageAsync<JsonElement>(Page,
            "() => ({ downloads: window.__updater.downloads, switched: window.__updater.switched, blazor: " + BlazorStarted
            + ", status: document.querySelector('#app .mp-startup p').textContent })");
        Assert.That(json.GetProperty("status").GetString(), Is.EqualTo("Loading update, 1.5 MB"),
            "the Brotli copy of the one file the app does not have");
        JsonElement download = json.GetProperty("downloads")[0];
        Assert.That(download.GetProperty("version").GetString(), Is.EqualTo(DeployedVersion));
        Dictionary<string, JsonElement> entries = download.GetProperty("manifest").EnumerateArray()
            .ToDictionary(e => e.GetProperty("file_name").GetString()!);
        Assert.That(entries.Keys, Is.EquivalentTo(new[] { "index.html", "_framework/dotnet.native.wasm.br", "metaplay-endpoints.json", "app-info.json", "webview-update.html" }));
        Assert.That(entries["_framework/dotnet.native.wasm.br"].GetProperty("download_url").GetString(),
            Is.EqualTo(CdnUrl + "_framework/dotnet.native.wasm"));
        Assert.That(entries["_framework/dotnet.native.wasm.br"].GetProperty("file_hash").GetString(), Is.EqualTo(new string('b', 64)));
        Assert.That(entries["app-info.json"].GetProperty("file_hash").GetString(), Does.Match("^[0-9a-f]{64}$"));
        Assert.That(json.GetProperty("switched")[0].GetString(), Is.EqualTo("downloaded-1"));
        Assert.That(json.GetProperty("blazor").GetBoolean(), Is.False, "the old client does not start");
    }

    /// <summary>
    /// The page the switch to a new copy reloads starts that copy without reading the manifest again. A later start of
    /// the app, which begins with an empty sessionStorage, reads it.
    /// </summary>
    [Test]
    public async Task LiveUpdate_TheStartAfterASwitch_DoesNotReadTheManifestAgain()
    {
        Func<int> manifestsServed = await GiveTheAppALiveUpdateAsync(minAppBuild: 1);
        await Page.GotoAsync(GameUrl);
        await Page.WaitForFunctionAsync("() => window.__updater.switched.length > 0", null, Polled);

        await Page.ReloadAsync();
        await Page.WaitForFunctionAsync("() => " + BlazorStarted, null, Polled);
        Assert.That(manifestsServed(), Is.EqualTo(1), "the start in the new copy read no manifest");

        await RunOnPageAsync(Page, "() => sessionStorage.clear()");
        await Page.ReloadAsync();
        await Page.WaitForFunctionAsync("() => window.__updater.downloads.length > 0", null, Polled);
        Assert.That(manifestsServed(), Is.EqualTo(2), "a later start read the manifest");
    }

    /// <summary>
    /// A download that keeps failing is tried again, each time with the manifest read again, then shown with a Retry, and
    /// the client the app has does not start.
    /// </summary>
    [Test]
    public async Task LiveUpdate_ADownloadThatKeepsFailing_IsShownWithARetry()
    {
        await GiveTheAppALiveUpdateAsync(minAppBuild: 1, downloadFails: true);
        await Page.GotoAsync(GameUrl);

        ILocator failed = Page.GetByTestId("live-update-failed");
        await Expect(failed).ToBeVisibleAsync();
        await Expect(failed.GetByRole(AriaRole.Button, new() { Name = "Retry" })).ToBeVisibleAsync();
        JsonElement json = await ReadPageAsync<JsonElement>(Page,
            "() => ({ versions: window.__updater.downloads.map((d) => d.version), blazor: " + BlazorStarted + " })");
        Assert.That(json.GetProperty("blazor").GetBoolean(), Is.False, "the old client does not start");
        string[] versions = json.GetProperty("versions").EnumerateArray().Select(v => v.GetString()!).ToArray();
        Assert.That(versions, Is.EqualTo(new[] { DeployedVersion, DeployedVersion + Redeployed, DeployedVersion + Redeployed, DeployedVersion + Redeployed }),
            "each further try downloads the client of the manifest as the CDN gives it then");
    }

    /// <summary>
    /// A downloaded copy whose own live update cannot run, here because its live-update.js does not load, sends the app
    /// back to its built-in copy, and names the version it left for the next start.
    /// </summary>
    [Test]
    public async Task LiveUpdate_ADownloadedCopyWhoseCheckFails_GoesBackToTheBuiltInCopy()
    {
        await GiveTheAppALiveUpdateAsync(minAppBuild: 1);
        await Page.AddInitScriptAsync("localStorage.setItem('__updater-current', JSON.stringify({ id: 'downloaded-9', version: 'broken' }))");
        await Page.RouteAsync(ClientOrigin + "/live-update.js", route => route.FulfillAsync(new() { Status = 500 }));
        await Page.GotoAsync(GameUrl);

        await Page.WaitForFunctionAsync("() => window.__updater.reset", null, Polled);
        Assert.That(await ReadPageAsync<string>(Page, "() => sessionStorage.getItem('live-update-broken')"), Is.EqualTo("broken"));
    }

    /// <summary>
    /// The start in the built-in copy after a downloaded copy's check failed starts the built-in copy in place of
    /// switching to that version again.
    /// </summary>
    [Test]
    public async Task LiveUpdate_AVersionWhoseCheckFailed_IsNotSwitchedToAgain()
    {
        await GiveTheAppALiveUpdateAsync(minAppBuild: 1);
        await Page.AddInitScriptAsync($"sessionStorage.setItem('live-update-broken', '{DeployedVersion}')");
        await Page.GotoAsync(GameUrl);

        await Page.WaitForFunctionAsync("() => " + BlazorStarted, null, Polled);
        Assert.That(await DownloadsAndBlazorStartedAsync(), Is.EqualTo((0, true)), "nothing downloaded, and the built-in client starts");
    }

    const string CdnUrl = "https://cdn.test/";
    /// <summary>Added to the version of every manifest the CDN serves after the first, as by a deploy in between.</summary>
    const string Redeployed = "-redeployed";
    /// <summary>Whether Blazor has started, which fetches the .NET runtime.</summary>
    const string BlazorStarted = "performance.getEntriesByType('resource').some(e => e.name.includes('/_framework/dotnet.native'))";
    const string DeployedVersion = "deployed";
    /// <summary>The version of the client the app carries, from the app's own copy of the manifest.</summary>
    const string RunningVersion = "running";

    /// <summary>How many downloads the updater was asked for, and whether Blazor has started, read in one call.</summary>
    async Task<(int Downloads, bool BlazorStarted)> DownloadsAndBlazorStartedAsync()
    {
        int[] read = await ReadPageAsync<int[]>(Page, "() => [window.__updater.downloads.length, " + BlazorStarted + " ? 1 : 0]");
        return (read[0], read[1] == 1);
    }

    /// <summary>
    /// Capacitor's HTTP plugin, through which the app makes a request itself rather than the web view, answered by
    /// <paramref name="answer"/> from the test, outside the page. Call after adding <see cref="Bridge"/>.
    /// </summary>
    async Task FakeCapacitorHttpAsync(Func<JsonElement, Task<object>> answer)
    {
        await Page.ExposeFunctionAsync("__capacitorHttp", answer);
        await Page.AddInitScriptAsync("Capacitor.Plugins.CapacitorHttp = { request: (options) => window.__capacitorHttp(options) };");
    }

    /// <summary>
    /// A GET request made from the test, outside the page, answered as Capacitor's HTTP plugin answers on Android: the
    /// body in base64, which Android's encoder breaks into lines.
    /// </summary>
    static async Task<object> RequestFromTheTestAsync(string url)
    {
        using HttpClient http = new HttpClient();
        using HttpResponseMessage response = await http.GetAsync(url);
        byte[] body = await response.Content.ReadAsByteArrayAsync();
        return PluginAnswer((int)response.StatusCode, Convert.ToBase64String(body, Base64FormattingOptions.InsertLineBreaks),
            response.Content.Headers.ContentType?.ToString());
    }

    /// <summary>An answer of Capacitor's HTTP plugin: a body sent as JSON comes parsed, any other as text or base64.</summary>
    static object PluginAnswer(int status, object data, string? contentType = null) => new
    {
        status,
        headers = contentType == null ? new Dictionary<string, string>() : new Dictionary<string, string> { ["Content-Type"] = contentType },
        data,
    };

    /// <summary>
    /// The bridge, with an updater plugin that records its downloads and switches, and an app whose update URL answers
    /// with a manifest of the client <paramref name="version"/>, by default one that differs from the one the page runs.
    /// Every later read of the manifest gives the version with <see cref="Redeployed"/> added.
    /// With <paramref name="downloadFails"/>, a failing download is tried again after waits of seconds, which the page
    /// here takes at once: Blazor, which also waits on timers, does not start in that test. The app has every file but
    /// those under _framework/. The copy the app runs is kept in localStorage, so a reload runs the copy switched to.
    /// The app reads the manifest with its own request, through Capacitor's HTTP plugin, which answers as the plugin does
    /// for JSON: parsed. The update URL is no host the page can reach, so a read of the manifest by the web view would fail.
    /// The plugin makes the SDK's requests to the stack's CDN from the test.
    /// <paramref name="manifestStatus"/> is the status the CDN answers with. Returns how many manifests the CDN was asked
    /// for.
    /// </summary>
    async Task<Func<int>> GiveTheAppALiveUpdateAsync(int minAppBuild, bool downloadFails = false, int format = 1, string version = DeployedVersion,
        int manifestStatus = 200)
    {
        await Page.AddInitScriptAsync(Bridge);
        int manifestsAsked = 0;
        await FakeCapacitorHttpAsync(request =>
        {
            string url = request.GetProperty("url").GetString()!;
            // The SDK's requests go to the stack's CDN.
            if (!url.StartsWith(CdnUrl, StringComparison.Ordinal))
                return RequestFromTheTestAsync(url);
            if (url != CdnUrl + "live-update.json")
                return Task.FromResult(PluginAnswer(404, ""));
            string served = manifestsAsked++ == 0 ? version : version + Redeployed;
            if (manifestStatus != 200)
                return Task.FromResult(PluginAnswer(manifestStatus, "error"));
            return Task.FromResult(PluginAnswer(200, new
            {
                format,
                version = served,
                minAppBuild,
                files = new object[]
                {
                    new { path = "index.html", sha256 = new string('a', 64), size = 200_000 },
                    new { path = "_framework/dotnet.native.wasm", sha256 = new string('b', 64), size = 3_000_000, br = 1_500_000 },
                },
            }, "application/json"));
        });
        await Page.AddInitScriptAsync($$"""
            window.__updater = { downloads: [], switched: [] };
            Capacitor.Plugins.CapacitorUpdater = {
                notifyAppReady: () => Promise.resolve(),
                current: () => Promise.resolve({ bundle: JSON.parse(localStorage.getItem('__updater-current')) ?? { id: 'builtin', version: '1.0.0' } }),
                list: () => Promise.resolve({ bundles: [] }),
                getMissingBundleFiles: ({ manifest }) => Promise.resolve({ missing: manifest.filter((e) => e.file_name.startsWith('_framework/')) }),
                download: (options) => {
                    window.__updater.downloads.push(options);
                    return {{(downloadFails ? "Promise.reject(new Error('Download failed'))" : "Promise.resolve({ id: 'downloaded-' + window.__updater.downloads.length, version: options.version })")}};
                },
                reset: () => { window.__updater.reset = true; return Promise.resolve(); },
                set: ({ id }) => {
                    window.__updater.switched.push(id);
                    const { version } = window.__updater.downloads.at(-1);
                    localStorage.setItem('__updater-current', JSON.stringify({ id, version }));
                    return Promise.resolve();
                },
            };
            {{(downloadFails ? "const wait = window.setTimeout; window.setTimeout = (f, ms, ...rest) => wait(f, ms >= 1000 ? 0 : ms, ...rest);" : "")}}
            """);
        await Page.RouteAsync("**/app-info.json", route => route.FulfillAsync(new() { Json = new { liveUpdateUrl = CdnUrl } }));
        // The page the app shows in place of the game, which mobile/bundle.py writes into the app and not the web client.
        await Page.RouteAsync(ClientOrigin + "/webview-update.html", route => route.FulfillAsync(new() { Body = "<!DOCTYPE html>" }));
        await Page.RouteAsync(ClientOrigin + "/live-update.json",
            route => route.FulfillAsync(new() { Json = new { version = RunningVersion } }));
        return () => manifestsAsked;
    }

    static ILocator OverlayDialog(IPage page, string title) => page.GetByRole(AriaRole.Alertdialog, new() { Name = title });

    /// <summary>Answer the store's page, and return the URL the page opens there, once it does.</summary>
    async Task<Task<string>> RecordTheStoreAsync()
    {
        TaskCompletionSource<string> opened = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        await Page.RouteAsync("https://play.google.com/**", async route =>
        {
            opened.TrySetResult(route.Request.Url);
            await route.FulfillAsync(new() { Body = "store" });
        });
        return opened.Task;
    }

    /// <summary>
    /// Wait for the page to open the store, by the store's page being asked for: the page can have loaded it before
    /// waiting on the page's URL begins, which Playwright then does not always see.
    /// </summary>
    static async Task ExpectTheStoreOpenedAsync(Task<string> opened)
    {
        Assert.That(await opened.WaitAsync(TimeSpan.FromSeconds(10)),
            Is.EqualTo("https://play.google.com/store/apps/details?id=com.lesserlegends.game"));
    }

    /// <summary>
    /// Answer the page's connections to the game server with the protocol header of a newer server, whose wire
    /// protocol version this client does not speak, which the SDK reports as the client being too old. The page
    /// connects to no real server, so the shared server's settings stay as they are for the other tests.
    /// </summary>
    Task RefuseTheClientAsTooOldAsync()
        => Page.RouteWebSocketAsync(url => new Uri(url).Port.ToString() == E2EStack.WebSocketPort, ws =>
        {
            // The common game magic, then the wire protocol version, one above the client's 10 (MetaplaySDK
            // WireProtocol.cs). The SDK reads the version for its error from byte 8, so it is there too.
            const byte NewerVersion = 11;
            ws.Send(new byte[] { (byte)'M', (byte)'N', (byte)'P', (byte)'x', NewerVersion, 0, 0, 0, NewerVersion, 0, 0, 0 });
        });

    Task PressBackAsync() => RunOnPageAsync(Page, "() => window.__pressBack()");
}
