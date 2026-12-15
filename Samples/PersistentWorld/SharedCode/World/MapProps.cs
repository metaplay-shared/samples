using Metaplay.Core;
using Metaplay.Core.Config;
using Metaplay.Core.Math;
using Metaplay.Core.Model;
using System.Collections.Generic;
using static System.FormattableString;

namespace Game.Logic
{
    /// <summary>
    /// The id of a "prop", an obstacle such as a boulder or a big tree that a layout places on the map, and the key of its row in the
    /// <c>Props</c> sheet (<see cref="PropInfo"/>).
    /// The layout sheet writes it after <c>#:</c> in the top-left cell of the prop's footprint
    /// (<see cref="MapTileCodes.PropPrefix"/>).
    /// </summary>
    [MetaSerializable]
    public class PropId : StringId<PropId> { }

    /// <summary>
    /// A prop that a layout can place, from a row of the <c>Props</c> sheet: the art it is drawn with, and how many tiles it covers.
    /// It only says how the prop looks.
    /// What blocks movement is the obstacle tiles under the prop, each of which the layout sheet writes as <c>#</c>.
    /// </summary>
    [MetaSerializable]
    public class PropInfo : IGameConfigData<PropId>
    {
        [MetaMember(1)] public PropId         Id     { get; private set; }

        /// <summary>
        /// The art that the client draws the prop with, as one sprite over its whole footprint.
        /// For example, <c>big-tree</c> stands for the art pack's <c>prop.big-tree</c>.
        /// </summary>
        [MetaMember(2)] public string         Art    { get; private set; }

        /// <summary>How many tiles wide the prop's footprint is.</summary>
        [MetaMember(3)] public int            Width  { get; private set; }

        /// <summary>How many tiles tall the prop's footprint is.</summary>
        [MetaMember(4)] public int            Height { get; private set; }

        /// <summary>
        /// The treasure hint (<see cref="SharedGameConfig.TreasureHints"/>) of the grass next to the prop, such as <c>tree</c> for
        /// "by a big tree", or null for none.
        /// Only <c>tools/mark-treasure-tiles.py</c> and the bots use it: the script when it marks the layouts' treasure tiles, and a bot
        /// to tell where a hint points.
        /// The game itself reads a layout's treasure tiles from the layout's own <c>D:&lt;label&gt;</c> cells.
        /// </summary>
        [MetaMember(5)] public MetaConfigId<TreasureHintInfo> Hint { get; private set; }

        public PropId ConfigKey => Id;

        PropInfo() { }

        public PropInfo(PropId id, string art, int width, int height, TreasureHintId hint = null)
        {
            Id     = id;
            Art    = art;
            Width  = width;
            Height = height;
            Hint   = hint == null ? null : MetaConfigId<TreasureHintInfo>.FromKey(hint);
        }
    }

    /// <summary>
    /// One prop that a layout places (<see cref="MapLayoutInfo.Props"/>): which prop it is, and the top-left tile of its footprint,
    /// which the sheet writes as <c>#:&lt;id&gt;</c>.
    /// The footprint's size comes from the prop's <see cref="PropInfo"/>.
    /// </summary>
    [MetaSerializable]
    public class PlacedProp
    {
        [MetaMember(1)] public IntVector2             Tile { get; private set; }

        /// <summary>The prop, from the <c>Props</c> sheet.</summary>
        [MetaMember(2)] public MetaConfigId<PropInfo> Prop { get; private set; }

        PlacedProp() { }

        public PlacedProp(IntVector2 tile, PropId prop)
        {
            Tile = tile;
            Prop = MetaConfigId<PropInfo>.FromKey(prop);
        }
    }

    /// <summary>
    /// The rules that props, and the layouts that place them, must keep.
    /// A prop is only presentation: the tiles under it are obstacles, each written as one in the sheet, and they block movement as
    /// any obstacle does.
    /// So nothing in movement or the game's rules needs to know about props.
    /// </summary>
    public static class PropRules
    {
        /// <summary>The longest side a prop's footprint can have, in tiles.</summary>
        public const int MaxSide = 8;

        /// <summary>
        /// The config build's checks of the <c>Props</c> sheet, and of the props that every layout places
        /// (<see cref="MapLayoutInfo.CheckProps"/>).
        /// </summary>
        public static void Validate(SharedGameConfig config, GameConfigValidationResult result)
        {
            foreach ((PropId id, PropInfo prop) in config.Props)
            {
                if (!MapLayoutParser.IsValidAllotmentLabel(id.Value))
                    result.Error("Props", id.ToString(), $"The prop id '{id}' may only have letters, digits, '_', '-' and '.', as a #:<id> tile writes it.", columnHint: nameof(PropInfo.Id));
                if (string.IsNullOrEmpty(prop.Art))
                    result.Error("Props", id.ToString(), $"The prop '{id}' has no Art, so the client would have nothing to draw.", columnHint: nameof(PropInfo.Art));
                else if (prop.Art.Length > ClothingRules.MaxArtLength || !ClothingRules.IsArtId(prop.Art))
                    result.Error("Props", id.ToString(), $"The Art '{prop.Art}' of prop '{id}' isn't an art pack id: lower-case letters, digits and dashes.", columnHint: nameof(PropInfo.Art));
                if (prop.Width < 1 || prop.Width > MaxSide)
                    result.Error("Props", id.ToString(), Invariant($"The prop '{id}' is {prop.Width} tiles wide; it must be from 1 to {MaxSide}."), columnHint: nameof(PropInfo.Width));
                if (prop.Height < 1 || prop.Height > MaxSide)
                    result.Error("Props", id.ToString(), Invariant($"The prop '{id}' is {prop.Height} tiles tall; it must be from 1 to {MaxSide}."), columnHint: nameof(PropInfo.Height));
            }

            foreach ((MapLayoutId layoutId, MapLayoutInfo layout) in config.MapLayouts)
            {
                List<string> errors = new List<string>();
                layout.CheckProps(config, errors);
                foreach (string error in errors)
                    result.Error("MapLayouts", layoutId.ToString(), $"Map layout '{layoutId}': {error}.");
            }
        }
    }
}
