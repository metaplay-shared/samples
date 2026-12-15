using Microsoft.Playwright;

namespace WebClient.Tests;

/// <summary>
/// Takes the game server away from one page, and gives it back, without touching the server that other tests share.
/// The page's WebSocket connections to the game server go through Playwright
/// (<see cref="IPage.RouteWebSocketAsync(Func{string, bool}, Action{IWebSocketRoute})"/>).
/// <list type="bullet">
/// <item>While the server is up, the connections pass straight through.</item>
/// <item><see cref="GoDownAsync"/> closes them and refuses new ones, as a stopped server would.
/// It also fails the SDK's network probe (<c>Connectivity/connectivity-test</c> on the CDN), as a stopped local server does, because a
/// local server serves the CDN too.
/// With the probe failing, a connection that can't be made ends in the SDK's "no network" error rather than in retries.</item>
/// </list>
/// <para>
/// Install it before the page first loads the client, because only connections made after that are routed.
/// </para>
/// </summary>
internal sealed class ServerOutage
{
    private readonly object _lock = new object();
    /// <summary>The connections passing through: each one's page side and server side.</summary>
    private readonly List<(IWebSocketRoute Page, IWebSocketRoute Server)> _open = new List<(IWebSocketRoute Page, IWebSocketRoute Server)>();
    private bool _isDown;

    /// <summary>
    /// How the connections are closed: as a server shutting down would close them.
    /// The close carries an explicit code and reason because Playwright for .NET fails on a close event without them, and that
    /// failure takes the whole browser connection down.
    /// </summary>
    private static readonly WebSocketRouteCloseOptions GoingAway = new WebSocketRouteCloseOptions { Code = 1001, Reason = "Server outage" };

    private ServerOutage()
    {
    }

    public static async Task<ServerOutage> InstallAsync(IPage page)
    {
        ServerOutage outage = new ServerOutage();
        await page.RouteWebSocketAsync(url => new Uri(url).Port.ToString() == E2EStack.WebSocketPort, outage.OnWebSocket);
        await page.RouteAsync("**/Connectivity/connectivity-test", outage.OnProbeAsync);
        return outage;
    }

    /// <summary>Close the page's connections to the game server, and refuse new ones until <see cref="ComeBack"/>.</summary>
    public async Task GoDownAsync()
    {
        List<(IWebSocketRoute Page, IWebSocketRoute Server)> open;
        lock (_lock)
        {
            _isDown = true;
            open = new List<(IWebSocketRoute Page, IWebSocketRoute Server)>(_open);
            _open.Clear();
        }
        foreach ((IWebSocketRoute pageSide, IWebSocketRoute serverSide) in open)
        {
            await pageSide.CloseAsync(GoingAway);
            await serverSide.CloseAsync(GoingAway);
        }
    }

    /// <summary>Let the page connect to the game server again.</summary>
    public void ComeBack()
    {
        lock (_lock)
            _isDown = false;
    }

    private void OnWebSocket(IWebSocketRoute route)
    {
        lock (_lock)
        {
            if (!_isDown)
            {
                IWebSocketRoute server = route.ConnectToServer();
                _open.Add((route, server));
                return;
            }
        }
        _ = route.CloseAsync(GoingAway);
    }

    private async Task OnProbeAsync(IRoute route)
    {
        bool isDown;
        lock (_lock)
            isDown = _isDown;
        if (isDown)
            await route.AbortAsync();
        else
            await route.ContinueAsync();
    }
}
