using WebClientBase.Services;

namespace WebClient.Services;

/// <summary>
/// The short connection status the game's own chrome shows: the metagame's top bar and the board's pill. An unhealthy
/// connection is WebClientBase's ConnectionWarning's to show.
/// </summary>
public static class ConnectionStatusText
{
    public static string Describe(IMetaplayConnectionService connection)
    {
        return connection.ConnectionStatus switch
        {
            ConnectionStatus.Connected  => "Connected",
            ConnectionStatus.Connecting => "Connecting…",
            ConnectionStatus.Error      => "Connection lost",
            _                           => "Offline",
        };
    }
}
