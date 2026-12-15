using Metaplay.Core;
using Metaplay.Core.Config;
using Metaplay.Core.Math;
using Metaplay.Core.Model;
using System.Collections.Generic;
using static System.FormattableString;

namespace Game.Logic
{
    /// <summary>
    /// The label of a treasure hint (<see cref="TreasureHintInfo"/>).
    /// In the layout sheet, these are written as <c>D:&lt;label&gt;</c> on each tile that a treasure can be buried on.
    /// </summary>
    [MetaSerializable]
    public class TreasureHintId : StringId<TreasureHintId> { }

    /// <summary>
    /// Hint text describing the rough location of a treasure: a row of the <c>TreasureHints</c> sheet.
    /// The text is part of the full hint shown to the client: "They say there's a treasure buried <i>next to a rock</i> in the north-west part of the
    /// clearing…".
    /// </summary>
    [MetaSerializable]
    public class TreasureHintInfo : IGameConfigData<TreasureHintId>
    {
        [MetaMember(1)] public TreasureHintId Label { get; private set; }

        /// <summary>
        /// The words that say where the treasure is, as they read after "buried", e.g. "next to a rock" or "by a pond".
        /// </summary>
        [MetaMember(2)] public string         Text  { get; private set; }

        public TreasureHintId ConfigKey => Label;

        TreasureHintInfo() { }

        public TreasureHintInfo(TreasureHintId label, string text)
        {
            Label = label;
            Text  = text;
        }
    }

    /// <summary>
    /// A candidate location for treasure burial in a layout (<see cref="MapLayoutInfo.TreasureSpots"/>).
    /// </summary>
    [MetaSerializable]
    public class TreasureSpot
    {
        [MetaMember(1)] public IntVector2                     Tile  { get; private set; }

        /// <summary>The hint of the tile, referring to the <c>TreasureHints</c> sheet.</summary>
        [MetaMember(2)] public MetaConfigId<TreasureHintInfo> Label { get; private set; }

        TreasureSpot() { }

        public TreasureSpot(IntVector2 tile, TreasureHintId label)
        {
            Tile  = tile;
            Label = MetaConfigId<TreasureHintInfo>.FromKey(label);
        }
    }

    /// <summary>
    /// One item type that a treasure holds, with the smallest and largest amount of it: an entry of
    /// <see cref="TreasureContentsConfig"/>.
    /// </summary>
    [MetaSerializable]
    public class TreasureContentEntry
    {
        /// <summary>The item type, from the <c>Items</c> sheet.</summary>
        [MetaMember(1)] public MetaConfigId<ItemInfo> Item { get; private set; }
        [MetaMember(2)] public int                    Min  { get; private set; }
        [MetaMember(3)] public int                    Max  { get; private set; }

        TreasureContentEntry() { }

        public TreasureContentEntry(ItemTypeId item, int min, int max)
        {
            Item = MetaConfigId<ItemInfo>.FromKey(item);
            Min  = min;
            Max  = max;
        }
    }

    /// <summary>
    /// What a treasure holds: the <c>TreasureContents</c> sheet.
    /// A treasure holds every entry, each in an amount generated between its smallest and largest when the treasure is buried
    /// (<see cref="TreasureRules.GenerateContents"/>).
    /// <para>
    /// <b>Server-only.</b> In the configs that the client sees, <c>[ServerOnly]</c> config members are stripped away.
    /// Therefore, this should not be used in shared logic, because clients would see it as empty.
    /// </para>
    /// </summary>
    [MetaSerializable]
    public class TreasureContentsConfig : GameConfigKeyValue<TreasureContentsConfig>
    {
        [MetaMember(1), ServerOnly] public List<TreasureContentEntry> Entries { get; private set; } = new List<TreasureContentEntry>();
    }

    /// <summary>
    /// The config build's checks of the treasure's config: the hints, the contents, and the shovel and the timings in
    /// <c>Global.csv</c>.
    /// </summary>
    public static class TreasureConfigValidation
    {
        /// <summary>The most that one entry of a treasure can hold, as a guard against typos.</summary>
        public const int MaxContentAmount = 10_000;

        /// <summary>
        /// The shortest burial interval allowed: a minute.
        /// This applies both to the configured interval and to an interval that an operator sets for one world.
        /// </summary>
        public static readonly MetaDuration MinBurialInterval = MetaDuration.Minute;

        /// <summary>
        /// The longest burial interval allowed: a week.
        /// This applies to the configured interval, to its spread, and to an interval that an operator sets for one world.
        /// </summary>
        public static readonly MetaDuration MaxBurialInterval = MetaDuration.FromDays(7);

        /// <summary>The shortest a dig's cooldown can be: a second.</summary>
        public static readonly MetaDuration MinDigCooldown = MetaDuration.Second;

        /// <summary>The longest a dig's cooldown can be: a minute.</summary>
        public static readonly MetaDuration MaxDigCooldown = MetaDuration.Minute;

        /// <summary>The longest a hint's text can be, in characters.</summary>
        public const int MaxHintTextLength = 60;

        public static void Validate(SharedGameConfig config, GameConfigValidationResult result)
        {
            foreach ((TreasureHintId label, TreasureHintInfo hint) in config.TreasureHints)
            {
                if (!MapLayoutParser.IsValidAllotmentLabel(label.Value))
                    result.Error("TreasureHints", label.ToString(), $"The hint label '{label}' may only have letters, digits, '_', '-' and '.', as a D:<label> tile writes it.", columnHint: nameof(TreasureHintInfo.Label));
                if (string.IsNullOrWhiteSpace(hint.Text))
                    result.Error("TreasureHints", label.ToString(), $"The hint '{label}' has no Text, so players would be told nothing.", columnHint: nameof(TreasureHintInfo.Text));
                else if (hint.Text.Length > MaxHintTextLength)
                    result.Error("TreasureHints", label.ToString(), Invariant($"The Text of hint '{label}' is {hint.Text.Length} characters; it can have at most {MaxHintTextLength}."), columnHint: nameof(TreasureHintInfo.Text));
            }

            List<TreasureContentEntry> entries = config.TreasureContents.Entries;
            if (entries.Count == 0)
                result.Error("TreasureContents", nameof(TreasureContentsConfig.Entries), "A treasure holds nothing: TreasureContents has no entries.", columnHint: "Value");
            HashSet<ItemTypeId> seen = new HashSet<ItemTypeId>();
            foreach (TreasureContentEntry entry in entries)
            {
                string item = entry.Item?.ToString() ?? "";
                if (entry.Item == null)
                    result.Error("TreasureContents", nameof(TreasureContentsConfig.Entries), "A treasure holds an entry with no Item.", columnHint: "Value");
                else if (!seen.Add(entry.Item.GetItem(config).Id))
                    result.Error("TreasureContents", nameof(TreasureContentsConfig.Entries), $"A treasure holds '{item}' more than once.", columnHint: "Value");
                if (entry.Min < 1 || entry.Max < entry.Min || entry.Max > MaxContentAmount)
                    result.Error("TreasureContents", nameof(TreasureContentsConfig.Entries), Invariant($"A treasure holds from {entry.Min} to {entry.Max} of '{item}'; the smallest must be at least 1, the largest at least the smallest and at most {MaxContentAmount}."), columnHint: "Value");
            }

            GlobalConfig global = config.Global;
            if (global.TreasureBurialInterval < MinBurialInterval || global.TreasureBurialInterval > MaxBurialInterval)
                result.Error("Global", nameof(GlobalConfig.TreasureBurialInterval), $"TreasureBurialInterval is {global.TreasureBurialInterval}; it must be from {MinBurialInterval} to {MaxBurialInterval}.", columnHint: "Value");
            if (global.TreasureBurialSpread < MetaDuration.Zero || global.TreasureBurialSpread > MaxBurialInterval)
                result.Error("Global", nameof(GlobalConfig.TreasureBurialSpread), $"TreasureBurialSpread is {global.TreasureBurialSpread}; it must be from 0s to {MaxBurialInterval}.", columnHint: "Value");
            if (global.TreasureDigCooldown < MinDigCooldown || global.TreasureDigCooldown > MaxDigCooldown)
                result.Error("Global", nameof(GlobalConfig.TreasureDigCooldown), $"TreasureDigCooldown is {global.TreasureDigCooldown}; it must be from {MinDigCooldown} to {MaxDigCooldown}.", columnHint: "Value");

            if (global.ShovelItem == null)
                result.Error("Global", nameof(GlobalConfig.ShovelItem), "There is no ShovelItem, so nobody could dig.", columnHint: "Value");
        }
    }
}
