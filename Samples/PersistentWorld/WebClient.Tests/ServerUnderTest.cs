using System.Globalization;

namespace WebClient.Tests;

/// <summary>
/// What the tests know about the game server under test, beyond where its web listeners are (<see cref="E2EStack"/>): the
/// runtime options that the harness started it with, the timings that follow from them, and the port that the bot client connects
/// to.
/// With nothing set, as on a hand-started stack, each is the server's default.
/// </summary>
internal static class ServerUnderTest
{
    /// <summary>
    /// The value of the runtime option <paramref name="name"/> that the harness started the server with (<c>E2E_SERVER_ARGS</c>, one
    /// <c>--Name=value</c> per line), or null when it set none, as on a hand-started stack.
    /// </summary>
    public static string? Option(string name)
    {
        string prefix = $"--{name}=";
        foreach (string arg in (E2EStack.Setting("E2E_SERVER_ARGS") ?? "").Split('\n'))
        {
            // The server reads option names ignoring case.
            if (arg.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                return arg.Substring(prefix.Length).Trim();
        }
        return null;
    }

    /// <summary>
    /// How long the server keeps a session whose connection is lost (<c>Session:SessionLingerDuration</c>): the harness's value, or
    /// else the server's default of a minute.
    /// </summary>
    public static readonly TimeSpan SessionLinger = Option("Session:SessionLingerDuration") is string linger
        ? TimeSpan.Parse(linger, CultureInfo.InvariantCulture)
        : TimeSpan.FromMinutes(1);

    /// <summary>
    /// How long a test waits for a closed client's session to end on the server: the linger, plus 30 seconds for the server to
    /// notice that the connection is gone and to tell the world.
    /// </summary>
    public static float SessionEndTimeoutMs => (float)(SessionLinger + TimeSpan.FromSeconds(30)).TotalMilliseconds;

    /// <summary>
    /// The port of the game server's native TCP listener (<c>System:ClientPorts</c>), which the bot client connects to.
    /// This is the harness's port (<c>E2E_CLIENT_TCP_PORT</c>), or else the default port that a hand-started server binds, which the
    /// bot client's own options name too (<c>Bot:ServerPort</c>).
    /// </summary>
    public static string ClientTcpPort => E2EStack.Setting("E2E_CLIENT_TCP_PORT") ?? "9339";
}
