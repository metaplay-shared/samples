using Metaplay.Core.Config;

namespace Game.Logic
{
    /// <summary>
    /// Registry for all game configuration data. Should be used for the game's economy data, entity data (units,
    /// buildings, etc.), in-app definitions, localization metadata (which languages are supported), etc.
    /// <para>
    /// Every entry is built from the CSV sheet of the same name in <c>GameConfigSource/</c>, and that naming is
    /// the mechanism rather than a convention: the build asks its source for one sheet per declared entry, so
    /// adding an entry here means adding <c>GameConfigSource/&lt;EntryName&gt;.csv</c> beside it. Use
    /// <c>GameConfigLibrary&lt;TKey, TInfo&gt;</c> for item libraries and <c>GameConfigKeyValue</c> for
    /// single-instance tunables.
    /// </para>
    /// </summary>
    public class SharedGameConfig : SharedGameConfigBase
    {
        /// <summary>
        /// Global, singleton game configuration values (game-wide tunables).
        /// </summary>
        [GameConfigEntry("Global")]
        public GlobalConfig Global { get; private set; } = new GlobalConfig();

        /// <summary>
        /// Runs the content rules the build must prove, reporting each failure against the sheet and row that
        /// caused it. An error here stops the archive from being written (<c>tools/GameConfigGen</c>). Add a check
        /// here wherever its failure would otherwise show up as a valid-looking screen.
        /// </summary>
        public override void BuildTimeValidate(GameConfigValidationResult validationResult)
        {
            base.BuildTimeValidate(validationResult);
        }
    }
}
