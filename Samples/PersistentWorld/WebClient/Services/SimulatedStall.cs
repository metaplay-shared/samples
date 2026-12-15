using Metaplay.Core;
using Metaplay.Core.Message;
using Metaplay.Core.Network;
using Metaplay.Unity;
using Microsoft.JSInterop;
using WebClientBase.Services;

namespace WebClient.Services;

/// <summary>
/// For development and testing: <c>?stall=1</c> in the page URL lets the page stall the connection to the server on demand.
/// The page stalls it with <c>DotNet.invokeMethodAsync('WebClient', 'SetConnectionStalled', true)</c>, and resumes it with
/// <c>false</c>.
/// <para>
/// While the connection is stalled, nothing that the server sends reaches the client.
/// What the server sends is held, in order, and delivered on resume, so the session carries on as after any slow patch.
/// The client keeps sending meanwhile.
/// </para>
/// <para>
/// A stall also reports reads as stalled to the SDK (<see cref="StreamMessageTransport.ReadDurationWarningInfo"/>), which is what
/// makes the SDK call the connection unhealthy (<c>ConnectionStates.Connected.IsHealthy</c>).
/// A TCP transport reports this itself once nothing has arrived for <c>WarnAfterReadDuration</c>.
/// The SDK's WebSocket transport, which the browser uses, never does, so here the report comes with
/// the stall, at once.
/// </para>
/// </summary>
public static class SimulatedStall
{
    static readonly List<StallingMessageTransport> Transports = new List<StallingMessageTransport>();

    /// <summary>Whether the page URL asked for the hook, and it was added.</summary>
    static bool _isInstalled;

    static bool _isStalled;

    /// <summary>
    /// Wraps the connection's transport so that it can be stalled, if the page URL asks for it.
    /// Call this once, after the client is created and before it connects; the hook then applies to every connection after that.
    /// </summary>
    public static void InstallFromPageUrl()
    {
        if (!StartPage.Query.Has("stall", "1") || MetaplaySDK.Connection == null)
            return;
        _isInstalled = true;

        Console.WriteLine("[SimulatedStall] The server connection can be stalled from the page");
        MetaplaySDK.Connection.CreateTransportHooks.Add(inner => gateway =>
        {
            StallingMessageTransport transport = new StallingMessageTransport(inner(gateway));
            Transports.Add(transport);
            if (_isStalled)
                transport.Stall();
            return transport;
        });
    }

    /// <summary>
    /// Stalls the connection to the server, or resumes it. This does nothing unless the page URL asked for the hook.
    /// </summary>
    [JSInvokable]
    public static void SetConnectionStalled(bool stalled)
    {
        if (!_isInstalled || stalled == _isStalled)
            return;
        _isStalled = stalled;
        Console.WriteLine(stalled ? "[SimulatedStall] Stalling the server connection" : "[SimulatedStall] Resuming the server connection");

        Transports.RemoveAll(transport => transport.IsDisposed);
        foreach (StallingMessageTransport transport in Transports.ToList())
        {
            if (stalled)
                transport.Stall();
            else
                transport.Resume();
        }
    }

    /// <summary>
    /// A transport that passes everything through to the inner transport, except that while stalled, it holds the events that the
    /// inner transport raises, and delivers them on resume.
    /// </summary>
    sealed class StallingMessageTransport : MessageTransport
    {
        readonly IMessageTransport _inner;
        List<Action>?              _held;

        public bool IsDisposed { get; private set; }

        public StallingMessageTransport(IMessageTransport inner)
        {
            _inner = inner;
            _inner.OnConnect += (serverHello, report) => Raise(() => InvokeOnConnect(serverHello, report));
            _inner.OnReceive += message => Raise(() => InvokeOnReceive(message));
            _inner.OnInfo    += info => Raise(() => InvokeOnInfo(info));
            _inner.OnError   += error => Raise(() => InvokeOnError(error));
        }

        public void Stall()
        {
            if (_held != null)
                return;
            _held = new List<Action>();
            InvokeOnInfo(StreamMessageTransport.ReadDurationWarningInfo.ForBegin());
        }

        public void Resume()
        {
            if (_held == null)
                return;
            List<Action> held = _held;
            _held = null;
            foreach (Action raise in held)
                raise();
            InvokeOnInfo(StreamMessageTransport.ReadDurationWarningInfo.ForEnd());
        }

        void Raise(Action raise)
        {
            if (_held != null)
                _held.Add(raise);
            else
                raise();
        }

        public override void SetDebugDiagnosticsRef(LoginTransportDebugDiagnostics debugDiagnostics) => _inner.SetDebugDiagnosticsRef(debugDiagnostics);
        public override void Open() => _inner.Open();
        public override void EnqueueSendMessage(MetaMessage message) => _inner.EnqueueSendMessage(message);
        public override void EnqueueClose(object closedErrorPayload) => _inner.EnqueueClose(closedErrorPayload);
        public override MessageTransportWriteFence EnqueueWriteFence() => _inner.EnqueueWriteFence();
        public override void EnqueueInfo(Info info) => _inner.EnqueueInfo(info);
        public override void EnqueueLatencySampleMeasurement(int latencySampleId) => _inner.EnqueueLatencySampleMeasurement(latencySampleId);
        public override void OnApplicationPause() => _inner.OnApplicationPause();
        public override void OnApplicationResume() => _inner.OnApplicationResume();

        public override void Dispose()
        {
            IsDisposed = true;
            _held = null;
            _inner.Dispose();
        }
    }
}
