namespace WebClient.Tests;

/// <summary>
/// Checks, once per test run, that the LiveOps Dashboard that the game server serves is the one built from this working tree, in
/// <c>Backend/Dashboard/dist</c>.
/// <para>
/// Without a build there, the server serves a pre-built default dashboard if it finds one, which has no worlds pages, or else an
/// error page.
/// A build from older sources has pages that may not match the tests.
/// The dashboard's <c>index.html</c> names its script and style bundles by content hash, so comparing the served page with the
/// built one tells the builds apart.
/// </para>
/// <para>
/// When there is no build, the check skips the test rather than failing it.
/// </para>
/// </summary>
internal static class DashboardUnderTest
{
    private static readonly object Gate = new object();
    private static Task?         _verification;

    /// <summary>Verifies the dashboard at <paramref name="origin"/>, or returns the result of the run's first check.</summary>
    public static Task VerifyIsThisBuildAsync(string origin)
    {
        lock (Gate)
        {
            _verification ??= VerifyOnceAsync(origin);
            return _verification;
        }
    }

    private static async Task VerifyOnceAsync(string origin)
    {
        DirectoryInfo? projectRoot = TestBuild.FindProjectRoot();
        string?        builtPath   = projectRoot == null ? null : Path.Combine(projectRoot.FullName, "Backend", "Dashboard", "dist", "index.html");
        if (builtPath == null || !File.Exists(builtPath))
        {
            Assert.Ignore(
                "The dashboard is not built, so the server does not serve this tree's dashboard. run_e2e.py builds it; by hand, " +
                "run 'metaplay build dashboard', then restart the server.");
        }

        using HttpClientHandler handler = new HttpClientHandler { UseProxy = false };
        using HttpClient        http    = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(30) };

        string served = await http.GetStringAsync($"{origin}/index.html");
        string built  = await File.ReadAllTextAsync(builtPath!);
        if (Normalize(served) != Normalize(built))
        {
            throw new InvalidOperationException(
                $"The dashboard served at {origin} is not the one built in {builtPath}. The server reads the build " +
                $"when it starts, so restart it after building; or another server holds the port.");
        }
    }

    private static string Normalize(string html) => html.Replace("\r\n", "\n").Trim();
}
