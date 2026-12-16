using Game.Logic;
using Metaplay.Core;
using Metaplay.Core.Config;

namespace WebClient.Tests;

/// <summary>
/// The SDK's core and the game config, for the unit tests of client code that runs on a battle: the core with a
/// serializer generated for the game's types, and the client's built-in config archive, which is the one the client
/// runs on. <see cref="Battle.BattleUnitSetUp"/> sets them up before the tests that need them.
/// </summary>
public static class ClientGameConfig
{
    static readonly Lazy<SharedGameConfig> s_config = new Lazy<SharedGameConfig>(Load);

    /// <summary>The client's built-in game config, which offline mode serves and the server's copy matches.</summary>
    public static SharedGameConfig Shared => s_config.Value;

    static SharedGameConfig Load()
    {
        string outputDir = AppContext.BaseDirectory;
        MetaplayCore.Initialize(init =>
        {
            init.Add(_ => IntegrationConfig.FromAssembly(typeof(BattleModel).Assembly));
            init.ConfigureMetaSerialization("WebClientTests", outputDirectory: outputDir);
        });
        // The archive is found the way ClientUnderTest finds the client: in the WebClient project above this assembly.
        DirectoryInfo? root = ClientUnderTest.FindProjectRoot();
        if (root == null)
            throw new DirectoryNotFoundException($"No WebClient/WebClient.csproj above {AppContext.BaseDirectory}");
        string archivePath = Path.Combine(root.FullName, "WebClient", "wwwroot", "Assets", "SharedGameConfig.mpa");
        ConfigArchive archive = ConfigArchive.FromBytes(File.ReadAllBytes(archivePath));
        return (SharedGameConfig)GameConfigUtil.ImportSharedConfig(archive);
    }
}
