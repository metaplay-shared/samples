using Metaplay.Core.Message;
using Metaplay.Core.Session;
using Metaplay.Core.Session.ConnectionStates;
using WebClientBase.Services;

namespace WebClient.UnitTests;

/// <summary>
/// WebClientBase's <see cref="ReconnectRules"/>. A wrong yes takes the session from another device or retries what
/// cannot work. A wrong no strands the player on the Disconnected dialog.
/// </summary>
[TestFixture]
public class ReconnectRulesTests
{
    /// <summary>The loss the SDK reports for <paramref name="technicalError"/>, with the reason it gives it.</summary>
    static ConnectionLostEvent Lost(ConnectionState technicalError, ConnectionStatistics stats = default) => ConnectionLostEvent.FromConnectionError(technicalError, stats);

    static ConnectionLostEvent ToAnotherDevice() => Lost(new TransientError.SessionForceTerminated(new SessionForceTerminateReason.ReceivedAnotherConnection()));

    [Test]
    public void ALossReconnectingCanHelp_Reconnects()
    {
        Assert.That(ReconnectRules.ShouldReconnectOnReturn(Lost(new TerminalError.NoNetworkConnectivity()), canReconnect: true), Is.True);
    }

    /// <summary>A loss the dialog offers no Reconnect for.</summary>
    [Test]
    public void ALossTheClientCannotReconnect_DoesNot()
    {
        Assert.That(ReconnectRules.ShouldReconnectOnReturn(Lost(new TerminalError.NoNetworkConnectivity()), canReconnect: false), Is.False);
    }

    /// <summary>Only the player may take the session back from another device or tab.</summary>
    [Test]
    public void ALossToAnotherDevice_DoesNot()
    {
        Assert.That(ReconnectRules.ShouldReconnectOnReturn(ToAnotherDevice(), canReconnect: true), Is.False);
    }

    static readonly DateTime ReturnedAt = new DateTime(2026, 12, 9, 12, 0, 0, DateTimeKind.Utc);

    /// <summary>The page came back while connecting, and the attempt then failed.</summary>
    [Test]
    public void ANetworkFailureSoonAfterAReturn_Reconnects()
    {
        DateTime now = ReturnedAt + ReconnectRules.ReturnWindow;
        Assert.That(ReconnectRules.ShouldReconnectAfterReturn(Lost(new TransientError.Closed()), canReconnect: true, ReturnedAt, now), Is.True);
    }

    /// <summary>A session the network dropped is a network failure too.</summary>
    [Test]
    public void ANetworkFailureDuringASessionSoonAfterAReturn_Reconnects()
    {
        ConnectionLostEvent lost = Lost(new TransientError.Timeout(TransientError.Timeout.TimeoutSource.Stream), new ConnectionStatistics { HasCompletedSessionInit = true });
        Assert.That(ReconnectRules.ShouldReconnectAfterReturn(lost, canReconnect: true, ReturnedAt, ReturnedAt), Is.True);
    }

    /// <summary>A config that failed to activate would fail again.</summary>
    [Test]
    public void AConfigThatFailedToActivate_DoesNotReconnectOnAReturn()
    {
        ConnectionLostEvent lost = Lost(new TransientError.ConfigFetchFailed(new InvalidOperationException("test"), TransientError.ConfigFetchFailed.FailureSource.Activation));
        Assert.That(ReconnectRules.ShouldReconnectOnReturn(lost, canReconnect: true), Is.False);
    }

    /// <summary>An action that throws would throw again.</summary>
    [Test]
    public void AnActionThatThrew_DoesNotReconnectOnAReturn()
    {
        ConnectionLostEvent lost = Lost(new TerminalError.ClientSideConnectionError(new TerminalError.ClientSideConnectionError.ModelActionExecutionException(new InvalidOperationException("test"))));
        Assert.That(ReconnectRules.ShouldReconnectOnReturn(lost, canReconnect: true), Is.False);
    }

    /// <summary>A failed config download is a network failure.</summary>
    [Test]
    public void AConfigDownloadFailureSoonAfterAReturn_Reconnects()
    {
        ConnectionLostEvent lost = Lost(new TransientError.ConfigFetchFailed(new InvalidOperationException("test"), TransientError.ConfigFetchFailed.FailureSource.ResourceFetch));
        Assert.That(ReconnectRules.ShouldReconnectAfterReturn(lost, canReconnect: true, ReturnedAt, ReturnedAt), Is.True);
    }

    [Test]
    public void ALossLongAfterAReturn_DoesNot()
    {
        DateTime now = ReturnedAt + ReconnectRules.ReturnWindow + TimeSpan.FromSeconds(1);
        Assert.That(ReconnectRules.ShouldReconnectAfterReturn(Lost(new TransientError.Closed()), canReconnect: true, ReturnedAt, now), Is.False);
    }

    [Test]
    public void ALossWithNoReturn_DoesNot()
    {
        Assert.That(ReconnectRules.ShouldReconnectAfterReturn(Lost(new TransientError.Closed()), canReconnect: true, returnedAt: null, ReturnedAt), Is.False);
    }

    /// <summary>Another device may hold a session the server could not resume.</summary>
    [Test]
    public void ASessionThatCouldNotBeResumed_DoesNotReconnectOnAReturn()
    {
        Assert.That(ReconnectRules.ShouldReconnectOnReturn(Lost(new TransientError.FailedToResumeSession()), canReconnect: true), Is.False);
    }

    /// <summary>A game config update ends every session at once.</summary>
    [Test]
    public void ASessionEndedForAGameConfigUpdate_DoesNotReconnectOnAReturn()
    {
        Assert.That(ReconnectRules.ShouldReconnectOnReturn(Lost(new TransientError.GameConfigUpdateRequired()), canReconnect: true), Is.False);
    }

    /// <summary>A return does not override the dialog offering no Reconnect.</summary>
    [Test]
    public void ALossTheClientCannotReconnectSoonAfterAReturn_DoesNot()
    {
        Assert.That(ReconnectRules.ShouldReconnectAfterReturn(Lost(new TransientError.Closed()), canReconnect: false, ReturnedAt, ReturnedAt), Is.False);
    }
}
