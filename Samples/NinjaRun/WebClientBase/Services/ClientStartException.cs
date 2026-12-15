using Metaplay.Core.Session;
using Metaplay.Core.Session.ConnectionStates;

namespace WebClientBase.Services;

/// <summary>
/// Creating the client or starting its frames threw. Shown as a lost connection that offers Reload, not Reconnect,
/// because a page creates its client only once.
/// </summary>
public sealed class ClientStartException : Exception
{
    public ClientStartException(Exception innerException)
        : base($"Starting the client failed: {innerException.Message}", innerException)
    {
    }

    /// <summary>Whether <paramref name="lost"/> is a client that could not be started.</summary>
    public static bool IsCauseOf(ConnectionLostEvent lost) =>
        lost.TechnicalError is TerminalError.ClientSideConnectionError { Exception: ClientStartException };
}
