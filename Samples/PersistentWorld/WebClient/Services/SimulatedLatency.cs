using Metaplay.Core.Network;
using Metaplay.Unity;
using WebClientBase.Services;

namespace WebClient.Services;

/// <summary>
/// For development and testing: simulates a slow network connection.
/// <list type="bullet">
/// <item><c>?latency=&lt;ms&gt;</c> in the page URL delays every message between the client and the server, with half of the
/// delay each way, using the SDK's <see cref="LatencySimulationMessageTransport"/>.</item>
/// <item><c>?jitter=&lt;ms&gt;</c> varies that delay: every <see cref="JitterInterval"/>, a new delay is drawn at random between
/// the latency and the latency plus the jitter.</item>
/// </list>
/// Messages keep their order, as on a WebSocket, so a message that is held back holds back the ones behind it.
/// <para>
/// A local server answers almost at once, which hides anything that depends on messages crossing in flight.
/// The E2E suite uses this to see the client as a player on a real network would.
/// </para>
/// </summary>
static class SimulatedLatency
{
    /// <summary>
    /// The most latency, or jitter, that the parameters may ask for, so that a typo can't make the client look dead.
    /// </summary>
    const int MaxLatencyMs = 5000;

    /// <summary>How often the jitter draws a new delay.</summary>
    static readonly TimeSpan JitterInterval = TimeSpan.FromMilliseconds(100);

    /// <summary>The newest connection's transport, whose delay the jitter varies.</summary>
    static LatencySimulationMessageTransport? _transport;

    /// <summary>
    /// Wraps the connection's transport with the latency and jitter that the page URL asks for, if any.
    /// Call this once, after the client is created and before it connects; the hook then applies to every connection after that.
    /// </summary>
    public static void InstallFromPageUrl()
    {
        int latencyMs = Math.Min(StartPage.Query.GetNonNegativeInt("latency") ?? 0, MaxLatencyMs);
        int jitterMs  = Math.Min(StartPage.Query.GetNonNegativeInt("jitter") ?? 0, MaxLatencyMs);
        if ((latencyMs <= 0 && jitterMs <= 0) || MetaplaySDK.Connection == null)
            return;

        Console.WriteLine(jitterMs > 0
            ? $"[SimulatedLatency] Adding {latencyMs} to {latencyMs + jitterMs} ms of round-trip latency to the server connection, drawn anew every {JitterInterval.TotalMilliseconds} ms"
            : $"[SimulatedLatency] Adding {latencyMs} ms of round-trip latency to the server connection");
        MetaplaySDK.Connection.CreateTransportHooks.Add(inner => gateway =>
        {
            LatencySimulationMessageTransport transport = new LatencySimulationMessageTransport(inner(gateway), directTransportClient: null);
            transport.UpdateLatency(latencyMs);
            _transport = transport;
            return transport;
        });

        if (jitterMs > 0)
            _ = VaryLatencyAsync(latencyMs, jitterMs);
    }

    /// <summary>
    /// Draws a new delay for the newest connection's transport every <see cref="JitterInterval"/>, for as long as the page lives.
    /// </summary>
    static async Task VaryLatencyAsync(int latencyMs, int jitterMs)
    {
        while (true)
        {
            await Task.Delay(JitterInterval);
            _transport?.UpdateLatency(latencyMs + Random.Shared.Next(jitterMs + 1));
        }
    }
}
