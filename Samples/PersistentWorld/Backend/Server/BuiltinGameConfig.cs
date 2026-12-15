using Metaplay.Cloud.RuntimeOptions;
using Metaplay.Core;
using Metaplay.Server;

namespace Game.Server
{
    /// <summary>
    /// The runtime options that say where the server reads the game config archive that it boots from.
    /// This exists for testing.
    /// <para>
    /// By default, the path isn't set, and the server reads the committed archive from the SDK's default path.
    /// </para>
    /// <para>
    /// The E2E testing harness (<c>run_e2e.py</c>, with <c>e2e.toml</c>) points its own stack at a test variant that it builds: the
    /// sheets with <c>GameConfigSource/E2EOverrides/</c> applied.
    /// Clients are then served that config like any other.
    /// </para>
    /// </summary>
    [RuntimeOptions("BuiltinGameConfig", isStatic: true, "Where the server reads the game config archive it boots from.")]
    public class BuiltinGameConfigOptions : RuntimeOptionsBase
    {
        [MetaDescription("Path of the static game config archive, relative to the working directory. Unset for the SDK's default path, which has the committed archive.")]
        public string Path { get; private set; }
    }

    /// <summary>
    /// The SDK's initial game config provider, which reads the archive that <see cref="BuiltinGameConfigOptions.Path"/> names.
    /// When the path isn't set, or the runtime options aren't loaded (as in a build step that only validates the image's archive), it
    /// reads the archive from the SDK's default path.
    /// </summary>
    public class GameInitialGameConfigProvider : ServerInitialGameConfigProvider.Default
    {
        public override string BuiltinGameConfigPath
        {
            get
            {
                string path;
                try
                {
                    path = RuntimeOptionsRegistry.Instance.GetCurrent<BuiltinGameConfigOptions>()?.Path;
                }
                catch (System.Exception)
                {
                    path = null;
                }
                // The SDK reads a null path as "no built-in config", so an unset path gives the SDK's default path instead.
                return string.IsNullOrWhiteSpace(path) ? base.BuiltinGameConfigPath : path;
            }
        }
    }
}
