// The store app's live update manifest, live-update.json (docs/design/store-app.md, Live update). `dotnet publish` of
// the web client writes it into the publish's wwwroot (the WriteLiveUpdateManifest target in WebClient.csproj), after
// the compressed copies, with a gzip copy of its own, so every deploy of the client carries it. The store app reads it
// from the CDN on every start, and downloads the client it names when that client differs from the one the app runs.
//
// MSBuild compiles this file as an inline task (RoslynCodeTaskFactory), against .NET Standard 2.0 and MSBuild's own
// assemblies only: no System.Text.Json, and no API newer than .NET Standard 2.0. WebClient.Tests compiles it in for
// its unit tests (LiveUpdateManifestTests) with LIVE_UPDATE_MANIFEST_TESTS defined, which leaves out the task class and
// with it the need for MSBuild's assemblies.

#nullable disable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

#if !LIVE_UPDATE_MANIFEST_TESTS
/// <summary>Writes the manifest into a published wwwroot. MSBuild runs it after a publish.</summary>
public sealed class WriteLiveUpdateManifest : Microsoft.Build.Utilities.Task
{
    /// <summary>The publish's wwwroot.</summary>
    [Microsoft.Build.Framework.Required] public string WwwRoot { get; set; }

    /// <summary>The oldest build of the store app that can run this client (LiveUpdateMinAppBuild).</summary>
    [Microsoft.Build.Framework.Required] public int MinAppBuild { get; set; }

    /// <summary>Whether the publish wrote compressed copies, and the manifest gets a gzip copy.</summary>
    public bool Gzip { get; set; }

    public override bool Execute()
    {
        LiveUpdateManifest manifest;
        try
        {
            manifest = LiveUpdateManifest.Write(WwwRoot, MinAppBuild, Gzip);
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
        {
            Log.LogError(ex.Message);
            return false;
        }
        string servedMb = (manifest.ServedBytes / 1e6).ToString("0.0", CultureInfo.InvariantCulture);
        Log.LogMessage(Microsoft.Build.Framework.MessageImportance.High,
            $"  live update: {Path.Combine(WwwRoot, LiveUpdateManifest.FileName)}: version {manifest.Version}, "
            + $"{manifest.Files.Count} files, {servedMb} MB to download in full, "
            + $"app build {manifest.MinAppBuild} or later");
        return true;
    }
}
#endif

/// <summary>
/// The manifest of the client in a published wwwroot. Each file has the SHA-256 and size of its plain content, and
/// <see cref="LiveUpdateFile.Brotli"/> the size the CDN serves when it serves the file Brotli-compressed. The version
/// is a hash of every file's name and hash, so two publishes of the same client have the same version, and any change
/// gives a new one.
/// </summary>
public sealed class LiveUpdateManifest
{
    public const string FileName = "live-update.json";
    /// <summary>The manifest's format, which the app compares with the newest it reads (MANIFEST_FORMAT in live-update.js).</summary>
    public const int Format = 1;

    /// <summary>
    /// The files each app carries for itself, which a downloaded client takes from the app's own copy: the game server
    /// of the environment the app was built for, its App Store id and update URL, and the page the app shows in place of
    /// the game (all written by mobile/bundle.py, and APP_FILES in live-update.js). The deploy writes the CDN's endpoints
    /// file after the publish, so its content is not known here.
    /// </summary>
    static readonly string[] AppFiles = { "metaplay-endpoints.json", "app-info.json", "webview-update.html" };

    /// <summary>
    /// The compressed copies a publish writes next to each file. The deploy uploads the Brotli copy under the plain
    /// name with Content-Encoding br, and leaves the gzip copy out (MetaplaySDK/WebClientPresets/blazor.yaml), except
    /// for the manifest's own, which it uploads in place of the plain file (metaplay-project.yaml).
    /// </summary>
    const string BrotliSuffix = ".br";
    const string GzipSuffix = ".gz";
    static readonly string[] CompressedSuffixes = { BrotliSuffix, GzipSuffix };

    public string Version { get; }
    public int MinAppBuild { get; }
    public IReadOnlyList<LiveUpdateFile> Files { get; }

    LiveUpdateManifest(string version, int minAppBuild, IReadOnlyList<LiveUpdateFile> files)
    {
        Version = version;
        MinAppBuild = minAppBuild;
        Files = files;
    }

    /// <summary>The bytes a full download of the client takes from the CDN.</summary>
    public long ServedBytes => Files.Sum(f => f.Brotli ?? f.Size);

    /// <summary>
    /// The manifest of the client in <paramref name="wwwroot"/>. Throws FileNotFoundException when it holds no
    /// index.html, so a manifest always lists at least that file.
    /// </summary>
    public static LiveUpdateManifest Build(string wwwroot, int minAppBuild)
    {
        string root = Path.GetFullPath(wwwroot).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            + Path.DirectorySeparatorChar;
        if (!File.Exists(root + "index.html"))
            throw new FileNotFoundException($"{wwwroot} holds no index.html: publish the web client first");

        List<LiveUpdateFile> files = new List<LiveUpdateFile>();
        StringBuilder versionInput = new StringBuilder();
        foreach (string name in ClientFiles(root))
        {
            string path = root + name.Replace('/', Path.DirectorySeparatorChar);
            FileInfo brotli = new FileInfo(path + BrotliSuffix);
            LiveUpdateFile file;
            using (FileStream content = File.OpenRead(path))
                file = new LiveUpdateFile(name, Sha256(content), content.Length, brotli.Exists ? brotli.Length : (long?)null);
            files.Add(file);
            versionInput.Append(file.Path).Append('\0').Append(file.Sha256).Append('\n');
        }
        string version = Sha256(new MemoryStream(Encoding.UTF8.GetBytes(versionInput.ToString()))).Substring(0, 16);
        return new LiveUpdateManifest(version, minAppBuild, files);
    }

    /// <summary>
    /// Builds the manifest of the client in <paramref name="wwwroot"/> and writes it there. With
    /// <paramref name="gzip"/> it writes a gzip copy next to it as well, which the deploy uploads in its place
    /// (metaplay-project.yaml says why gzip); without, it removes any gzip copy an earlier run left.
    /// </summary>
    public static LiveUpdateManifest Write(string wwwroot, int minAppBuild, bool gzip)
    {
        LiveUpdateManifest manifest = Build(wwwroot, minAppBuild);
        string path = Path.Combine(wwwroot, FileName);
        byte[] json = new UTF8Encoding(false).GetBytes(manifest.ToJson());
        File.WriteAllBytes(path, json);
        if (gzip)
        {
            using (FileStream file = File.Create(path + GzipSuffix))
            using (GZipStream compressed = new GZipStream(file, CompressionLevel.Optimal))
                compressed.Write(json, 0, json.Length);
        }
        else
        {
            File.Delete(path + GzipSuffix);
        }
        return manifest;
    }

    /// <summary>
    /// The client's files as the app serves them, by their path under the root with '/' separators: plain, with the
    /// app's own files and the manifest left out. Ordered ordinally, so the order, and with it the version, is the same
    /// on every machine.
    /// </summary>
    static IEnumerable<string> ClientFiles(string root)
    {
        return Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
            .Select(path => path.Substring(root.Length).Replace(Path.DirectorySeparatorChar, '/'))
            .Where(name => !CompressedSuffixes.Any(suffix => name.EndsWith(suffix, StringComparison.Ordinal))
                && !AppFiles.Contains(name) && name != FileName)
            .OrderBy(name => name, StringComparer.Ordinal);
    }

    /// <summary>
    /// The manifest as JSON, one-space indented with the members in a fixed order, and any character outside ASCII
    /// escaped. Every field the app reads is ASCII, so the bytes are the same on every machine.
    /// </summary>
    public string ToJson()
    {
        StringBuilder json = new StringBuilder();
        json.Append("{\n");
        json.Append(" \"format\": ").Append(Format).Append(",\n");
        json.Append(" \"version\": ").Append(Quote(Version)).Append(",\n");
        json.Append(" \"minAppBuild\": ").Append(MinAppBuild.ToString(CultureInfo.InvariantCulture)).Append(",\n");
        json.Append(" \"files\": [\n");
        for (int i = 0; i < Files.Count; i++)
        {
            LiveUpdateFile file = Files[i];
            json.Append("  {\n");
            json.Append("   \"path\": ").Append(Quote(file.Path)).Append(",\n");
            json.Append("   \"sha256\": ").Append(Quote(file.Sha256)).Append(",\n");
            json.Append("   \"size\": ").Append(file.Size.ToString(CultureInfo.InvariantCulture));
            if (file.Brotli.HasValue)
                json.Append(",\n   \"br\": ").Append(file.Brotli.Value.ToString(CultureInfo.InvariantCulture));
            json.Append("\n  }").Append(i < Files.Count - 1 ? ",\n" : "\n");
        }
        json.Append(" ]\n");
        json.Append("}\n");
        return json.ToString();
    }

    /// <summary>A JSON string, with quotes, backslashes, control characters and every character outside ASCII escaped.</summary>
    static string Quote(string value)
    {
        StringBuilder quoted = new StringBuilder(value.Length + 2);
        quoted.Append('"');
        foreach (char c in value)
        {
            switch (c)
            {
                case '"': quoted.Append("\\\""); break;
                case '\\': quoted.Append("\\\\"); break;
                case '\n': quoted.Append("\\n"); break;
                case '\r': quoted.Append("\\r"); break;
                case '\t': quoted.Append("\\t"); break;
                case '\b': quoted.Append("\\b"); break;
                case '\f': quoted.Append("\\f"); break;
                default:
                    if (c < 0x20 || c > 0x7e)
                        quoted.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                    else
                        quoted.Append(c);
                    break;
            }
        }
        return quoted.Append('"').ToString();
    }

    /// <summary>The SHA-256 of what <paramref name="content"/> holds from its position on, in lowercase hex.</summary>
    static string Sha256(Stream content)
    {
        using (SHA256 sha = SHA256.Create())
            return BitConverter.ToString(sha.ComputeHash(content)).Replace("-", "").ToLowerInvariant();
    }
}

/// <summary>
/// One file of the client: its path under wwwroot, the SHA-256 and size of its plain content, and the size of its
/// Brotli copy, if it has one.
/// </summary>
public sealed class LiveUpdateFile
{
    public string Path { get; }
    public string Sha256 { get; }
    public long Size { get; }
    public long? Brotli { get; }

    public LiveUpdateFile(string path, string sha256, long size, long? brotli)
    {
        Path = path;
        Sha256 = sha256;
        Size = size;
        Brotli = brotli;
    }
}
