using Metaplay.Core;
using Metaplay.Core.Localization;

namespace Game.Logic
{
    public class GlobalOptions : IMetaplayCoreOptionsProvider
    {
        /// <summary>
        /// Game-specific constant options for core Metaplay SDK.
        /// </summary>
        public MetaplayCoreOptions Options { get; } = new MetaplayCoreOptions(
            // Unique project ID: the ID of the game's Metaplay project, the same as projectID in metaplay-project.yaml.
            // Keep it stable, because the client and the server must agree on it, and the client's browser storage is named after it.
            projectId:              "pink-flowers-read",
            // Display name of project.
            projectName:            "Crops and Clearings",
            // The range of client logic versions that the server accepts connections from.
            supportedLogicVersions: new MetaVersionRange(2, 2),
            // The logic version of the current client.
            clientLogicVersion:     2,
            // Salt for generating guild invite codes.
            guildInviteCodeSalt:    0x17,
            // List of namespaces that contain shared game code logic.
            sharedNamespaces:       new string[] { "Game.Logic" },
            // Default language used by the game.
            defaultLanguage:        LanguageId.FromString("en"),
            // Configure enabled SDK features.
            featureFlags: new MetaplayFeatureFlags
            {
                EnableLocalizations = false
            });
    }
}
