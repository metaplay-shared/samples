namespace WebClient.Tests;

/// <summary>
/// The client's short timings, which every page URL built by <see cref="GamePageTest.ClientUrl"/> asks for (<see cref="Query"/>).
/// These are the suite's copy of the values that <c>WebClient/Services/ClientTimings.cs</c> gives under <c>?timings=e2e</c>.
/// The two copies are kept the same by hand, and a test that depends on one of the values says so where it uses it.
/// </summary>
internal static class E2ETimings
{
    /// <summary>The page query that asks the client for its short timings.</summary>
    public const string Query = "timings=e2e";

    /// <summary>How long a speech bubble stays over its sender (<c>ClientTimings.ChatBubbleShownFor</c>).</summary>
    public static readonly TimeSpan ChatBubbleShownFor = TimeSpan.FromSeconds(3);

    /// <summary>
    /// How often the client flushes its idle ticks, and their checksums, to the server (<c>ClientTimings.IdleFlushInterval</c>).
    /// </summary>
    public static readonly TimeSpan IdleFlushInterval = TimeSpan.FromMilliseconds(500);
}
