namespace WebClient.Tests;

/// <summary>Where this test assembly was built: the project it belongs to, and the configuration it was built in.</summary>
internal static class TestBuild
{
    /// <summary>
    /// Returns the project root, the directory with <c>WebClient/WebClient.csproj</c>, found by walking up from the test assembly, or
    /// null when there is none above it.
    /// </summary>
    public static DirectoryInfo? FindProjectRoot()
    {
        DirectoryInfo? directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "WebClient", "WebClient.csproj")))
            directory = directory.Parent;
        return directory;
    }

    /// <summary>The configuration that this test assembly was built in, such as <c>Debug</c>, read from its output path.</summary>
    public static string Configuration()
    {
        string[] segments = AppContext.BaseDirectory.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        int      bin      = Array.LastIndexOf(segments, "bin");
        return bin >= 0 && bin + 1 < segments.Length ? segments[bin + 1] : "Debug";
    }
}
