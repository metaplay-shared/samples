using System.Diagnostics.CodeAnalysis;
using Microsoft.JSInterop;
using WebClient.Testing;

namespace WebClient.Services;

/// <summary>
/// How this browser installs the game, for Install in the home screen's menu (docs/design/installed-web-app.md). It loads
/// <c>WebClient/scripts/pwa-install.ts</c> once, reads the browser's answers into a <see cref="InstallRoute"/>, and reads them
/// again when the browser hands over an install prompt, the prompt is spent, or the game is installed.
/// </summary>
public sealed class InstallService
{
    readonly IJSRuntime _js;
    Task                _started;
    IJSObjectReference  _module;
    DotNetObjectReference<InstallService> _self;

    public InstallService(IJSRuntime js)
    {
        _js = js;
        // Lets the browser tests read the route (Testing/TestStateHook.cs).
        TestStateHook.Install = this;
    }

    /// <summary>How this browser installs the game, or null until the module has answered, and where it never does.</summary>
    public InstallRoute? Route { get; private set; }

    /// <summary>Raised when <see cref="Route"/> changes.</summary>
    public event Action OnChanged;

    /// <summary>Load the install module and read the route, once. Later calls return the first call's task.</summary>
    public Task StartAsync() => _started ??= LoadAsync();

    /// <summary>A browser that does not answer gets no Install in the menu.</summary>
    async Task LoadAsync()
    {
        try
        {
            _module = await _js.InvokeAsync<IJSObjectReference>("import", "./pwa-install.js");
            _self   = DotNetObjectReference.Create(this);
            await _module.InvokeVoidAsync("watch", _self);
            await OnInstallChanged();
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Reading how this browser installs the game failed: {ex.Message}");
        }
    }

    // The browser's answers reach PwaProbe through JS interop, which deserializes them by reflection: its constructor and
    // properties are kept in the trimmed client.
    /// <summary>A prompt arrived, was spent, or the game was installed: read the route again.</summary>
    [JSInvokable]
    [DynamicDependency(DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicProperties, typeof(PwaProbe))]
    public async Task OnInstallChanged()
    {
        PwaProbe     probe = await _module.InvokeAsync<PwaProbe>("readPlatform");
        InstallRoute route = PwaPlatform.RouteFor(probe);
        if (route == Route)
            return;
        Route = route;
        OnChanged?.Invoke();
    }

    /// <summary>Show the browser's own install prompt, on the <see cref="InstallRoute.Prompt"/> route. It can be shown once.</summary>
    public async Task PromptAsync()
    {
        if (_module != null)
            await _module.InvokeVoidAsync("promptInstall");
    }

    // The guest handover's cookie (Services/GuestHandover.cs), kept in the same module. Called only once
    // StartAsync has given a route, which means the module loaded.

    /// <summary>The value of the cookie named <paramref name="name"/>, or null.</summary>
    public ValueTask<string> ReadCookieAsync(string name) => _module.InvokeAsync<string>("readCookie", name);

    /// <summary>Set a cookie from its whole <c>document.cookie</c> string.</summary>
    public ValueTask WriteCookieAsync(string cookie) => _module.InvokeVoidAsync("writeCookie", cookie);
}
