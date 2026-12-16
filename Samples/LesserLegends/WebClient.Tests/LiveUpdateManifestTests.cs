using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

namespace WebClient.Tests;

/// <summary>
/// The manifest a publish writes for the store app's live update (tools/LiveUpdate/LiveUpdateManifest.cs): the files it
/// lists, the hashes and sizes it gives them, the version that tells one client from another, and the exact text that
/// live-update.js reads.
/// </summary>
[TestFixture]
public class LiveUpdateManifestTests
{
    string root;

    [SetUp]
    public void CreateRoot() => root = Directory.CreateTempSubdirectory("live-update-").FullName;

    [TearDown]
    public void DeleteRoot() => Directory.Delete(root, recursive: true);

    [Test]
    public void ListsEachPlainFileByTheHashOfItsContentAndTheSizeTheCdnServes()
    {
        byte[] wasm = Encoding.ASCII.GetBytes(string.Concat(Enumerable.Repeat("wasm", 100)));
        Write(root, new Dictionary<string, byte[]>
        {
            ["index.html"] = Bytes("<html>"),
            ["_framework/dotnet.native.abc.wasm"] = wasm,
            ["_framework/dotnet.native.abc.wasm.br"] = Bytes("br"),
            ["_framework/dotnet.native.abc.wasm.gz"] = Bytes("gz"),
            ["art/hero.png"] = Bytes("png"),
            // The app's own files, which every copy takes from the app, and a manifest from an earlier run.
            ["metaplay-endpoints.json"] = Bytes("{}"),
            ["app-info.json"] = Bytes("{}"),
            ["live-update.json"] = Bytes("{}"),
        });

        LiveUpdateManifest manifest = LiveUpdateManifest.Write(root, minAppBuild: 7, gzip: false);

        Assert.That(File.ReadAllText(Path.Combine(root, "live-update.json")), Is.EqualTo(manifest.ToJson()));
        Assert.That(manifest.MinAppBuild, Is.EqualTo(7));
        Assert.That(manifest.Files.Select(f => (f.Path, f.Sha256, f.Size, f.Brotli)), Is.EqualTo(new (string, string, long, long?)[]
        {
            ("_framework/dotnet.native.abc.wasm", Sha256(wasm), 400, 2),
            ("art/hero.png", Sha256(Bytes("png")), 3, null),
            ("index.html", Sha256(Bytes("<html>")), 6, null),
        }));
        Assert.That(manifest.ServedBytes, Is.EqualTo(2 + 3 + 6));
    }

    /// <summary>
    /// The text the deploy uploads, member by member: one-space indents, "br" only on a file with a Brotli copy, files
    /// ordered ordinally by path, and a newline at the end.
    /// </summary>
    [Test]
    public void WritesTheManifestAsOneSpaceIndentedJsonWithTheFilesInPathOrder()
    {
        Write(root, new Dictionary<string, byte[]>
        {
            ["index.html"] = Bytes("<html>"),
            ["a/b.js"] = Bytes("22"),
            ["a/b.js.br"] = Bytes("b"),
            ["a-b.js"] = Bytes("1"),
        });

        LiveUpdateManifest manifest = LiveUpdateManifest.Write(root, minAppBuild: 3, gzip: false);

        string version = Sha256(Bytes($"a-b.js\0{Sha256(Bytes("1"))}\na/b.js\0{Sha256(Bytes("22"))}\nindex.html\0{Sha256(Bytes("<html>"))}\n"))[..16];
        Assert.That(manifest.Version, Is.EqualTo(version));
        Assert.That(File.ReadAllText(Path.Combine(root, "live-update.json")), Is.EqualTo(
            "{\n" +
            " \"format\": 1,\n" +
            $" \"version\": \"{version}\",\n" +
            " \"minAppBuild\": 3,\n" +
            " \"files\": [\n" +
            "  {\n" +
            "   \"path\": \"a-b.js\",\n" +
            $"   \"sha256\": \"{Sha256(Bytes("1"))}\",\n" +
            "   \"size\": 1\n" +
            "  },\n" +
            "  {\n" +
            "   \"path\": \"a/b.js\",\n" +
            $"   \"sha256\": \"{Sha256(Bytes("22"))}\",\n" +
            "   \"size\": 2,\n" +
            "   \"br\": 1\n" +
            "  },\n" +
            "  {\n" +
            "   \"path\": \"index.html\",\n" +
            $"   \"sha256\": \"{Sha256(Bytes("<html>"))}\",\n" +
            "   \"size\": 6\n" +
            "  }\n" +
            " ]\n" +
            "}\n"));
    }

    [Test]
    public void TheVersionIsTheSameForTheSameClientAndChangesWithAnyFile()
    {
        Dictionary<string, byte[]> client = new Dictionary<string, byte[]>
        {
            ["index.html"] = Bytes("<html>"),
            ["_framework/a.wasm"] = Bytes("a"),
        };
        // The CDN's publish has compressed copies and the deploy's endpoints file, the app's has its own files.
        string cdn = Path.Combine(root, "cdn");
        string app = Path.Combine(root, "app");
        Write(cdn, With(client, ("_framework/a.wasm.br", "br"), ("metaplay-endpoints.json", "{}")));
        Write(app, With(client, ("metaplay-endpoints.json", "{\"serverHost\": \"x\"}"), ("app-info.json", "{}"),
            ("webview-update.html", "<html>")));
        string version = LiveUpdateManifest.Build(cdn, 1).Version;
        Assert.That(LiveUpdateManifest.Build(app, 1).Version, Is.EqualTo(version));

        foreach ((string name, string content) in new[] { ("_framework/a.wasm", "b"), ("_framework/b.wasm", "b") })
        {
            string changed = Path.Combine(root, "changed-" + name.Replace('/', '-'));
            Write(changed, With(client, (name, content)));
            Assert.That(LiveUpdateManifest.Build(changed, 1).Version, Is.Not.EqualTo(version), name);
        }
    }

    /// <summary>
    /// A publish for the CDN gets a gzip copy of the manifest, which the deploy uploads in its place (metaplay-project.yaml).
    /// One without compressed copies, as
    /// mobile/bundle.py's, leaves none, not even one an earlier run wrote.
    /// </summary>
    [Test]
    public void WritesAGzipCopyOfTheManifestOnlyForAPublishWithCompressedCopies()
    {
        Write(root, new Dictionary<string, byte[]> { ["index.html"] = Bytes("<html>") });
        string json = Path.Combine(root, "live-update.json");

        LiveUpdateManifest.Write(root, 1, gzip: true);
        using (FileStream file = File.OpenRead(json + ".gz"))
        using (GZipStream gzip = new GZipStream(file, CompressionMode.Decompress))
        using (StreamReader reader = new StreamReader(gzip))
            Assert.That(reader.ReadToEnd(), Is.EqualTo(File.ReadAllText(json)));

        LiveUpdateManifest.Write(root, 1, gzip: false);
        Assert.That(File.Exists(json + ".gz"), Is.False);
    }

    [Test]
    public void RefusesADirectoryWithNoPublishedClient()
    {
        Assert.Throws<FileNotFoundException>(() => LiveUpdateManifest.Write(root, 1, gzip: false));
        Assert.That(File.Exists(Path.Combine(root, "live-update.json")), Is.False);
    }

    static byte[] Bytes(string text) => Encoding.UTF8.GetBytes(text);

    static string Sha256(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    static Dictionary<string, byte[]> With(Dictionary<string, byte[]> files, params (string Name, string Content)[] more)
    {
        Dictionary<string, byte[]> all = new Dictionary<string, byte[]>(files);
        foreach ((string name, string content) in more)
            all[name] = Bytes(content);
        return all;
    }

    static void Write(string dir, Dictionary<string, byte[]> files)
    {
        foreach ((string name, byte[] content) in files)
        {
            string path = Path.Combine(dir, name);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, content);
        }
    }
}
