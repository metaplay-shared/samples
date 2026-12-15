namespace WebClient.Tests;

/// <summary>
/// What Megaton's tests need of the stack beyond <see cref="E2EStack"/>, which stays the starter project's copy: the
/// web client's URLs for fixtures that are not pages, the server's ports and arguments for the engine clients, and
/// where a run writes its output.
/// </summary>
internal static class MegatonStack
{
    /// <summary>
    /// The web client under test's origin: the dev server's port from <c>WebClient/Properties/launchSettings.json</c>,
    /// or the harness's from <c>E2E_CLIENT_URL</c>.
    /// </summary>
    public static readonly string ClientOrigin = E2EStack.Setting("E2E_CLIENT_URL") ?? "http://localhost:5290";

    /// <summary>
    /// A page URL on the web client under test, with the query that points it at the harness's game server. The
    /// client reads that query only when it starts.
    /// </summary>
    public static string ClientUrl(string route = "/", string? query = null)
    {
        string full = string.Join('&', new[] { query, E2EStack.EndpointQuery }.Where(part => !string.IsNullOrEmpty(part)));
        return full.Length == 0 ? ClientOrigin + route : $"{ClientOrigin}{route}?{full}";
    }

    /// <summary>
    /// The game server's port for clients that connect over TCP, as the engine clients do: the fixture's own server's
    /// (<see cref="GameServerProcess.Current"/>), the harness's shared server's, or the default.
    /// </summary>
    public static string ClientTcpPort =>
        GameServerProcess.Current?.ClientTcpPort ?? E2EStack.Setting("E2E_CLIENT_TCP_PORT") ?? "9339";

    /// <summary>
    /// The value of <c>--<paramref name="key"/>=</c> in the newline-separated server arguments that the harness passes
    /// in the setting <paramref name="settingName"/>, or null when they do not set it.
    /// </summary>
    public static string? FindServerArgument(string settingName, string key)
    {
        string prefix = $"--{key}=";
        return (E2EStack.Setting(settingName) ?? "").Split('\n')
            .Where(argument => argument.StartsWith(prefix, StringComparison.Ordinal))
            .Select(argument => argument.Substring(prefix.Length).Trim())
            .FirstOrDefault();
    }

    /// <summary>The run's output directory, which CI keeps: the harness's, or a temporary one.</summary>
    public static readonly string OutputDirectory = E2EStack.Setting("E2E_OUTPUT_DIR") ?? Path.Combine(Path.GetTempPath(), "megaton-e2e");

    /// <summary>The sample's directory, the one with <c>WebClient/WebClient.csproj</c>, found by walking up from this test assembly.</summary>
    public static DirectoryInfo? FindSampleRoot()
    {
        DirectoryInfo? directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "WebClient", "WebClient.csproj")))
            directory = directory.Parent;
        return directory;
    }
}
