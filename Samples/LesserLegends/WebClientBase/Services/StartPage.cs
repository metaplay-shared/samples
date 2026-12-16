using Microsoft.AspNetCore.Components;

namespace WebClientBase.Services;

/// <summary>
/// The address the page was loaded at. The SDK reads its query (<c>?offline</c>, the game server's ports) once, at
/// startup, and in-app navigation drops the query from the address bar. Read the game's own query settings from
/// <see cref="Query"/>, so they hold on every page, and reload with <see cref="Reload"/>. Reloading the current address
/// could start the client in another environment, and CDN hosting serves only the app root.
/// </summary>
public static class StartPage
{
    private static string _url;

    /// <summary>
    /// The parameters of the query the page was loaded with. Empty before the host builder calls
    /// <see cref="Remember"/>, and off the browser, where nothing calls it.
    /// </summary>
    public static QueryParameters Query { get; private set; } = QueryParameters.Empty;

    /// <summary>
    /// Remember the address the page was loaded at. The host builder calls this once, at startup, before it creates
    /// the first service, so a service constructor can read <see cref="Query"/>.
    /// </summary>
    internal static void Remember(NavigationManager navigation)
    {
        string query = new Uri(navigation.Uri).Query;
        _url  = navigation.BaseUri + query;
        Query = QueryParameters.Parse(query);
    }

    /// <summary>Reload the client at the app root, with the query the page was loaded with.</summary>
    public static void Reload(NavigationManager navigation) =>
        navigation.NavigateTo(_url ?? navigation.BaseUri, forceLoad: true);
}
