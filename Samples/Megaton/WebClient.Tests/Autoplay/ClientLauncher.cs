using Game.ClientTesting;
using Microsoft.Playwright;

namespace WebClient.Tests.Autoplay;

/// <summary>What a launcher gets from the test that runs a client.</summary>
/// <param name="Browser">The test's browser, which the web client's launcher opens a context of its own in.</param>
/// <param name="Watch">Has the fixture check a page after the test, as it checks its own (<c>GamePageTest.Watch</c>).</param>
/// <param name="OutputDirectory">Where the run's log and screenshots go.</param>
/// <param name="ReplayCamera">
/// For the video scenario, the <c>&lt;lat&gt;,&lt;lon&gt;</c> the camera faces instead of where the recording says, or null.
/// </param>
internal sealed record ClientRunContext(IBrowser Browser, Func<IPage, IPage> Watch, string OutputDirectory, string? ReplayCamera = null);

/// <summary>
/// One of Megaton's clients, as the end-to-end tests start it to play an autoplay scenario of
/// <c>ClientTesting/</c>. Each client has one launcher, in a file of its own, and <see cref="All"/> finds them, so
/// the scenario tests run on every client without naming any.
/// </summary>
internal abstract class ClientLauncher
{
    /// <summary>Every client's launcher, by name.</summary>
    public static readonly IReadOnlyList<ClientLauncher> All = typeof(ClientLauncher).Assembly.GetTypes()
        .Where(type => type.IsSubclassOf(typeof(ClientLauncher)) && !type.IsAbstract)
        .Select(type => (ClientLauncher)Activator.CreateInstance(type, nonPublic: true)!)
        .OrderBy(launcher => launcher.Name, StringComparer.Ordinal)
        .ToArray();

    /// <summary>The names of every client, for <c>[TestCaseSource]</c>.</summary>
    public static IEnumerable<string> AllNames => All.Select(launcher => launcher.Name);

    /// <summary>
    /// The launcher of the client <paramref name="name"/>. Skips the running test when the client cannot run here, or
    /// fails it when the run requires the client.
    /// </summary>
    public static ClientLauncher GetOrSkipTest(string name)
    {
        ClientLauncher launcher = All.Single(candidate => candidate.Name == name);
        if (!launcher.CheckAvailable(out string? reason))
            Assert.Ignore($"The {name} client cannot run here: {reason}");
        return launcher;
    }

    /// <summary>
    /// The clients a run must have, from <c>E2E_REQUIRE_CLIENTS</c> (comma-separated names). A test of a client that
    /// cannot run here is skipped, unless the client is listed, as CI lists the ones it has set up.
    /// </summary>
    static readonly string[] RequiredNames =
        (E2EStack.Setting("E2E_REQUIRE_CLIENTS") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    /// <summary>The client's name in the test names and in <c>E2E_REQUIRE_CLIENTS</c>.</summary>
    public abstract string Name { get; }

    /// <summary>
    /// The seat of the showcase recording (<c>ClientAssets/Replays/showcase.bin</c>) whose player has this client's
    /// name, from 0. The video scenario shows the recording from that seat's side.
    /// </summary>
    public abstract int ShowcaseSeat { get; }

    /// <summary>Why the client cannot run on this machine, with what would let it, or null when it can.</summary>
    public abstract string? FindUnavailableReason();

    /// <summary>
    /// Play the scenario of <paramref name="options"/> on a new client, as a new player, and write what it logs to
    /// <paramref name="report"/>, which is ended when this returns. For the video scenario, the client is started
    /// showing the showcase recording from <see cref="ShowcaseSeat"/>, and connects to no server.
    /// </summary>
    public abstract Task RunAsync(AutoplayOptions options, AutoplayReport report, ClientRunContext context);

    public bool IsRequired => RequiredNames.Contains(Name);

    /// <summary>
    /// Whether the client can run here, with <paramref name="reason"/> why not. Fails the running test when the client
    /// cannot run and the run requires it.
    /// </summary>
    public bool CheckAvailable(out string? reason)
    {
        reason = FindUnavailableReason();
        if (reason != null && IsRequired)
            Assert.Fail($"E2E_REQUIRE_CLIENTS lists the {Name} client, but it cannot run: {reason}");
        return reason == null;
    }

    public override string ToString() => Name;
}
