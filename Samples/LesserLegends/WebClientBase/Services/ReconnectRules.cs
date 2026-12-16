#nullable enable

using Metaplay.Core.Session;
using Metaplay.Core.Session.ConnectionStates;

namespace WebClientBase.Services;

/// <summary>
/// When <c>MetaplayClientServiceBase</c> reconnects without the player as the page shows again. Needs no browser, so it
/// is unit-tested.
/// </summary>
public static class ReconnectRules
{
    /// <summary>How long after a return a network failure reconnects. Above the 32 s socket connect timeout.</summary>
    public static readonly TimeSpan ReturnWindow = TimeSpan.FromSeconds(60);

    /// <summary>Whether to reconnect the loss the client waits on when the page comes back.</summary>
    public static bool ShouldReconnectOnReturn(ConnectionLostEvent waiting, bool canReconnect) =>
        canReconnect
        && waiting.Reason != ConnectionLostReason.LoggedInElsewhere
        && !IsEndedByServer(waiting)
        && !IsClientFailure(waiting);

    /// <summary>Whether to reconnect a loss that came after a return while the client was connected or connecting.</summary>
    public static bool ShouldReconnectAfterReturn(ConnectionLostEvent lost, bool canReconnect, DateTime? returnedAt, DateTime now) =>
        returnedAt != null
        && now - returnedAt.Value <= ReturnWindow
        && ShouldReconnectOnReturn(lost, canReconnect)
        && IsNetworkFailure(lost);

    private static bool IsNetworkFailure(ConnectionLostEvent lost) =>
        lost.TechnicalError is TransientError.Closed
            or TransientError.Timeout
            or TransientError.ConfigFetchFailed
            or TerminalError.NoNetworkConnectivity;

    /// <summary>Left to the player: another device may hold the session, and a config update ends every session at once.</summary>
    private static bool IsEndedByServer(ConnectionLostEvent lost) =>
        lost.TechnicalError is TransientError.FailedToResumeSession
            or TransientError.SessionForceTerminated
            or TransientError.GameConfigUpdateRequired;

    /// <summary>Fails the same way again, whatever comes back.</summary>
    private static bool IsClientFailure(ConnectionLostEvent lost) =>
        lost.TechnicalError is TerminalError.ClientSideConnectionError
            or TransientError.ConfigFetchFailed { Source: TransientError.ConfigFetchFailed.FailureSource.Activation };
}
