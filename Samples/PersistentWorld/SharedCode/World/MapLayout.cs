using Metaplay.Core;
using Metaplay.Core.Config;
using Metaplay.Core.Math;
using Metaplay.Core.Model;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Game.Logic
{
    /// <summary>The id of a map layout. A layout's id must never change, because worlds refer to their layout by it.</summary>
    [MetaSerializable]
    public class MapLayoutId : StringId<MapLayoutId> { }

    /// <summary>
    /// The id of an "allotment", a plot of land in a world that a player can buy and farm.
    /// The id is unique within its layout: it is the label that the layout sheet writes on each of the allotment's tiles
    /// (<c>A:&lt;label&gt;</c>).
    /// Get the allotment that a tile is part of with <see cref="MapLayoutInfo.TryGetAllotmentAt"/>.
    /// </summary>
    [MetaSerializable]
    public class AllotmentId : StringId<AllotmentId> { }

    /// <summary>
    /// The kind of one tile of a map layout. The layout sheet writes each kind as a code (<see cref="MapTileCodes"/>).
    /// <para>
    /// This affects both the functionality (e.g. whether a tile is walkable) and cosmetics (e.g. grass vs. path).
    /// </para>
    /// </summary>
    [MetaSerializable]
    public enum MapTile : byte
    {
        /// <summary>Grass. Walkable.</summary>
        Grass = 0,

        /// <summary>A trodden path. Walkable; it differs from grass only in how it looks.</summary>
        Path = 1,

        /// <summary>
        /// An obstacle: a tile that can't be walked on. Blocked.
        /// <list type="bullet">
        /// <item>Under a "prop", such as a boulder or a big tree, the client draws the prop (<see cref="MapLayoutInfo.Props"/>): every
        /// tile of a prop's footprint is an obstacle.</item>
        /// <item>An obstacle that no prop covers is rendered as a pseudo-randomly selected obstacle sprite.
        /// Those are used for the mountainside around the clearing.</item>
        /// </list>
        /// </summary>
        Obstacle = 2,

        /// <summary>Water. Blocked.</summary>
        Water = 3,

        /// <summary>Allotment soil, part of one of the layout's allotments. Walkable.</summary>
        Allotment = 4,

        /// <summary>
        /// Part of the merchant, which covers a square of tiles, <see cref="MapLayoutInfo.MerchantSize"/> on each side.
        /// Blocked; players use the merchant from a tile next to it.
        /// </summary>
        Merchant = 5,
    }

    /// <summary>
    /// A map layout, as the game uses it: a read-only grid of tiles, which tiles belong to which allotment, and where the
    /// merchant and the spawn point are.
    /// It is built from the <c>MapLayouts</c> sheet (<see cref="MapLayoutSourceItem"/>), and the build validates it, so a layout that
    /// reaches the game is always well-formed.
    /// <para>
    /// An allotment is a set of tiles with a label, its <see cref="AllotmentId"/>, which the sheet writes on each of its tiles.
    /// The label is what identifies the allotment: it doesn't depend on where the allotment is or on the order that allotments come
    /// in, and the tiles can form any shape.
    /// </para>
    /// <para>
    /// An existing layout config should only be edited carefully to not break existing worlds with that layout.
    /// </para>
    /// </summary>
    [MetaSerializable]
    public class MapLayoutInfo : IGameConfigData<MapLayoutId>, IRouteGrid
    {
        [MetaMember(1)]  public MapLayoutId                 Id              { get; private set; }
        [MetaMember(2)]  public int                         Width           { get; private set; }
        [MetaMember(3)]  public int                         Height          { get; private set; }

        /// <summary>
        /// The tiles, row by row from the top, so that the tile at (x, y) is element <c>y * Width + x</c>.
        /// Read them through <see cref="TileAt"/>.
        /// </summary>
        [MetaMember(12), MaxCollectionSize(MapLayoutParser.MaxMapTiles)] public MapTile[] Tiles { get; private set; }

        /// <summary>
        /// The allotment that each tile is part of, laid out like <see cref="Tiles"/>.
        /// Each element is the allotment's id, which is the label that the layout sheet writes on the tile, or null for a tile that
        /// is on no allotment.
        /// Read it through <see cref="TryGetAllotmentAt"/>.
        /// </summary>
        [MetaMember(13), MaxCollectionSize(MapLayoutParser.MaxMapTiles)] public AllotmentId[] TileAllotments { get; private set; }

        /// <summary>
        /// The layout's allotments, each once, in the order that their first tiles come in when reading the map row by row.
        /// It is worked out from <see cref="TileAllotments"/> when the layout is built.
        /// </summary>
        [MetaMember(11), MaxCollectionSize(MapLayoutParser.MaxMapTiles)] public IReadOnlyList<AllotmentId> AllotmentIds { get; private set; }

        /// <summary>
        /// The top-left tile of the merchant's footprint: a square of tiles, <see cref="MerchantSize"/> on each side, all of them
        /// <see cref="MapTile.Merchant"/>.
        /// To ask whether a tile is near the merchant, use <see cref="IsNearMerchant"/>.
        /// </summary>
        [MetaMember(8)]  public IntVector2                  Merchant        { get; private set; }

        /// <summary>
        /// The "spawn point": where player characters start when they enter the world (<see cref="WorldPlayerArrived"/>).
        /// </summary>
        [MetaMember(9)]  public IntVector2                  Spawn           { get; private set; }

        /// <summary>
        /// The tiles that a treasure can be buried on, each with the label of its hint (<see cref="SharedGameConfig.TreasureHints"/>),
        /// in the order they come in when reading the map row by row.
        /// The sheet writes each as <c>D:&lt;label&gt;</c>, and the tile itself is grass.
        /// A layout with no such tiles never gets a treasure (<see cref="TreasureRules"/>).
        /// <para>
        /// This is server-only, so that a client doesn't know the places where a treasure could be; in the config that clients get, it
        /// is empty.
        /// Only the config build, the world's actor, which buries the treasure (<see cref="TreasureRules.TryChooseBurial"/>), and the
        /// LiveOps Dashboard's world map, which reads the server's copy of the config, read it.
        /// No action, tick or client code may read it.
        /// </para>
        /// </summary>
        [MetaMember(14), ServerOnly, MaxCollectionSize(MapLayoutParser.MaxMapTiles)] public IReadOnlyList<TreasureSpot> TreasureSpots { get; private set; } = new List<TreasureSpot>();

        /// <summary>
        /// The "props" that the layout places: decorations such as a big tree, each drawn as one sprite over its whole footprint of
        /// tiles.
        /// Each has the top-left tile of its footprint, which the sheet writes as <c>#:&lt;id&gt;</c>, and they come in the order of
        /// those tiles when reading the map row by row.
        /// Props only change how the map looks: every tile that a footprint covers is <see cref="MapTile.Obstacle"/>, and blocks
        /// movement as any obstacle does.
        /// The build checks that each footprint fits on the map, covers only obstacles and overlaps no other footprint
        /// (<see cref="CheckProps"/>).
        /// </summary>
        [MetaMember(15), MaxCollectionSize(MapLayoutParser.MaxMapTiles)] public IReadOnlyList<PlacedProp> Props { get; private set; } = new List<PlacedProp>();

        public MapLayoutId ConfigKey => Id;

        /// <summary>
        /// The size of the merchant on the map.
        /// The sheet writes the merchant as a square block of <c>T</c> cells, this many on each side, and the build refuses any other
        /// shape.
        /// </summary>
        public const int MerchantSize = 2;

        /// <summary>
        /// The middle of the merchant's footprint, in tiles from the map's top-left corner.
        /// A view of the merchant is centred on this.
        /// </summary>
        public (double X, double Y) MerchantCentre => (Merchant.X + MerchantSize / 2.0, Merchant.Y + MerchantSize / 2.0);

        /// <summary>
        /// Returns whether a character on <paramref name="tile"/> is near the merchant: on a tile next to any of the merchant's tiles,
        /// diagonals included.
        /// That is where a player can use the merchant.
        /// </summary>
        public bool IsNearMerchant(IntVector2 tile)
            => tile.X >= Merchant.X - 1 && tile.X <= Merchant.X + MerchantSize
            && tile.Y >= Merchant.Y - 1 && tile.Y <= Merchant.Y + MerchantSize;

        /// <summary>Returns whether <paramref name="tile"/> is one of the merchant's tiles.</summary>
        public bool IsMerchantTile(IntVector2 tile)
            => tile.X >= Merchant.X && tile.X < Merchant.X + MerchantSize
            && tile.Y >= Merchant.Y && tile.Y < Merchant.Y + MerchantSize;

        /// <summary>
        /// Returns the tile beside the merchant that a character walks to when the player taps <paramref name="tapped"/>, one of the
        /// merchant's tiles, or null if no tile beside the merchant is walkable.
        /// <list type="bullet">
        /// <item>A tile beside the merchant is one next to any of its tiles, diagonals included (<see cref="IsNearMerchant"/>), from
        /// where the player can deal with the merchant.</item>
        /// <item>Of the walkable ones, the tile nearest the tapped tile wins.
        /// "Nearest" is by the distance that route finding estimates (<see cref="RouteFinder.EstimateCost"/>), in which a diagonal step
        /// is longer than a straight one.</item>
        /// <item>Of tiles equally near, the first in reading order wins: the one in the top row, and of those the leftmost.</item>
        /// </list>
        /// The tile may still be out of reach of the character, for example behind water.
        /// The server finds out when it looks for the route, and refuses the move.
        /// </summary>
        public IntVector2? TryGetTileBesideMerchant(IntVector2 tapped)
        {
            IntVector2? nearest     = null;
            int         nearestCost = int.MaxValue;
            for (int y = Merchant.Y - 1; y <= Merchant.Y + MerchantSize; y++)
            {
                for (int x = Merchant.X - 1; x <= Merchant.X + MerchantSize; x++)
                {
                    // The merchant's own tiles are in this square too, but they aren't walkable.
                    IntVector2 tile = new IntVector2(x, y);
                    if (!IsWalkable(tile))
                        continue;

                    // Only a nearer tile replaces the one found, so that of tiles equally near, the first in reading order stays.
                    int cost = RouteFinder.EstimateCost(tapped, tile);
                    if (cost < nearestCost)
                    {
                        nearest     = tile;
                        nearestCost = cost;
                    }
                }
            }
            return nearest;
        }

        /// <summary>How many allotments the layout has.</summary>
        public int AllotmentCount => AllotmentIds.Count;

        MapLayoutInfo() { }

        public MapLayoutInfo(MapLayoutId id, int width, int height, MapTile[] tiles, AllotmentId[] tileAllotments, IntVector2 merchant, IntVector2 spawn, IReadOnlyList<TreasureSpot> treasureSpots = null, IReadOnlyList<PlacedProp> props = null)
        {
            Id              = id;
            Width           = width;
            Height          = height;
            Tiles           = tiles;
            TileAllotments  = tileAllotments;
            Merchant        = merchant;
            Spawn           = spawn;
            TreasureSpots   = treasureSpots ?? new List<TreasureSpot>();
            Props           = props ?? new List<PlacedProp>();

            List<AllotmentId>    allotmentIds = new List<AllotmentId>();
            HashSet<AllotmentId> seen         = new HashSet<AllotmentId>();
            foreach (AllotmentId allotmentId in tileAllotments)
            {
                if (allotmentId != null && seen.Add(allotmentId))
                    allotmentIds.Add(allotmentId);
            }
            AllotmentIds = allotmentIds;
        }

        /// <summary>Returns whether <paramref name="tile"/> is inside the map.</summary>
        public bool IsWithinMap(IntVector2 tile) => tile.X >= 0 && tile.X < Width && tile.Y >= 0 && tile.Y < Height;

        /// <summary>Returns the kind of <paramref name="tile"/>, which must be inside the map.</summary>
        public MapTile TileAt(IntVector2 tile) => Tiles[tile.Y * Width + tile.X];

        /// <summary>Returns whether a character can stand on <paramref name="tile"/>. Everything outside the map is blocked.</summary>
        public bool IsWalkable(IntVector2 tile) => IsWithinMap(tile) && MapTileCodes.IsWalkable(TileAt(tile));

        /// <summary>
        /// Returns the allotment that <paramref name="tile"/> is part of, which is the label that the layout sheet writes on the tile,
        /// or null if the tile is on no allotment or outside the map.
        /// Every rule that asks which allotment a tile belongs to goes through this.
        /// </summary>
        public AllotmentId TryGetAllotmentAt(IntVector2 tile) => IsWithinMap(tile) ? TileAllotments[tile.Y * Width + tile.X] : null;

        /// <summary>
        /// Returns the allotment that a character standing on <paramref name="tile"/> is offered: the one it stands on, or if
        /// none, the first one next to it, in <see cref="PositionRules.Neighbours"/> order.
        /// Returns null if there is none within reach.
        /// </summary>
        public AllotmentId TryGetAllotmentInReach(IntVector2 tile)
        {
            AllotmentId under = TryGetAllotmentAt(tile);
            if (under != null)
                return under;
            foreach (IntVector2 offset in PositionRules.Neighbours)
            {
                AllotmentId next = TryGetAllotmentAt(tile + offset);
                if (next != null)
                    return next;
            }
            return null;
        }

        /// <summary>
        /// Returns whether the layout has an allotment labelled <paramref name="allotmentId"/>.
        /// </summary>
        public bool HasAllotment(AllotmentId allotmentId) => allotmentId != null && AllotmentIds.Contains(allotmentId);

        /// <summary>
        /// Returns how many tiles the allotment <paramref name="allotmentId"/> has, or 0 if the layout has no such allotment.
        /// </summary>
        public int CountAllotmentTiles(AllotmentId allotmentId)
        {
            // A null id would otherwise count the tiles that are on no allotment.
            if (allotmentId == null)
                return 0;
            int count = 0;
            foreach (AllotmentId tileAllotment in TileAllotments)
            {
                if (tileAllotment == allotmentId)
                    count++;
            }
            return count;
        }

        /// <summary>Returns the part of the map that <paramref name="tile"/> is in, for treasure hints (<see cref="TreasureRegion"/>).</summary>
        public TreasureRegion TreasureRegionOf(IntVector2 tile)
        {
            int column = Math.Clamp(tile.X * 3 / Math.Max(1, Width), 0, 2);
            int row    = Math.Clamp(tile.Y * 3 / Math.Max(1, Height), 0, 2);
            return (row, column) switch
            {
                (0, 0) => TreasureRegion.NorthWest,
                (0, 1) => TreasureRegion.North,
                (0, 2) => TreasureRegion.NorthEast,
                (1, 0) => TreasureRegion.West,
                (1, 1) => TreasureRegion.Center,
                (1, 2) => TreasureRegion.East,
                (2, 0) => TreasureRegion.SouthWest,
                (2, 1) => TreasureRegion.South,
                (2, 2) => TreasureRegion.SouthEast,
                _      => throw new InvalidOperationException($"Row {row} and column {column} are clamped to 0..2, so this can't happen"),
            };
        }

        /// <summary>
        /// Returns whether <paramref name="tile"/> can be dug for treasure: it is walkable, and not on any allotment, vacant or owned.
        /// </summary>
        public bool IsDiggable(IntVector2 tile) => IsWalkable(tile) && TryGetAllotmentAt(tile) == null;

        /// <summary>
        /// Checks the props that the layout places, with their sizes in <paramref name="config"/>, and adds an error to
        /// <paramref name="errors"/> for each broken rule, naming the cell that writes the prop:
        /// <list type="bullet">
        /// <item>a footprint that runs off the map;</item>
        /// <item>a covered tile that isn't an obstacle;</item>
        /// <item>two footprints that overlap.</item>
        /// </list>
        /// The config build has already checked that the config has every prop that the layout places.
        /// </summary>
        public void CheckProps(SharedGameConfig config, List<string> errors)
        {
            // The prop covering each tile, as its index in the layout's list of props, or -1 for none.
            int[] coveredBy = new int[Width * Height];
            Array.Fill(coveredBy, -1);

            for (int ndx = 0; ndx < Props.Count; ndx++)
            {
                PlacedProp placed = Props[ndx];
                string     where  = FormattableString.Invariant($"the prop '{placed.Prop}' at column {placed.Tile.X} of map row {placed.Tile.Y}");
                PropInfo   info   = placed.Prop.GetItem(config);
                if (info.Width < 1 || info.Height < 1)
                    continue; // The prop's own validation reports a bad size, so it isn't reported again here.

                int right  = placed.Tile.X + info.Width - 1;
                int bottom = placed.Tile.Y + info.Height - 1;
                if (!IsWithinMap(new IntVector2(right, bottom)))
                {
                    errors.Add(FormattableString.Invariant($"{where} is {info.Width} x {info.Height} tiles, so it runs off the map, which is {Width} x {Height}"));
                    continue;
                }

                for (int y = placed.Tile.Y; y <= bottom; y++)
                {
                    for (int x = placed.Tile.X; x <= right; x++)
                    {
                        MapTile covered = TileAt(new IntVector2(x, y));
                        if (covered != MapTile.Obstacle)
                            errors.Add(FormattableString.Invariant($"{where} covers the tile at column {x} of map row {y}, which is {covered}; every tile it covers must be an obstacle ({MapTileCodes.Obstacle})"));
                        int other = coveredBy[y * Width + x];
                        if (other >= 0)
                        {
                            PlacedProp first = Props[other];
                            errors.Add(FormattableString.Invariant($"{where} overlaps the prop '{first.Prop}' at column {first.Tile.X} of map row {first.Tile.Y}, on the tile at column {x} of map row {y}"));
                        }
                        else
                        {
                            coveredBy[y * Width + x] = ndx;
                        }
                    }
                }
            }
        }
    }

    /// <summary>
    /// The codes that the layout sheet writes tiles with, and which kinds of tile can be walked on.
    /// </summary>
    public static class MapTileCodes
    {
        public const char Grass       = '.';
        public const char Path        = '_';
        public const char Obstacle    = '#';
        public const char Water       = '~';
        public const char Allotment   = 'A';
        public const char Merchant    = 'T';

        /// <summary>The spawn point. It exists only as a sheet code: the tile itself is grass.</summary>
        public const char Spawn       = 'S';

        /// <summary>
        /// The prefix of a sheet cell for an allotment tile. The allotment's label follows it, as in <c>A:1</c>.
        /// The tile is <see cref="MapTile.Allotment"/>.
        /// </summary>
        public const string AllotmentPrefix = "A:";

        /// <summary>
        /// The prefix of a sheet cell for a tile that a treasure can be buried on. The label of the tile's hint follows it, as in
        /// <c>D:rock</c>.
        /// The tile is <see cref="MapTile.Grass"/>, and looks like any other grass; the label is only for the hint.
        /// </summary>
        public const string TreasurePrefix = "D:";

        /// <summary>
        /// The prefix of the sheet cell for the top-left tile of a prop (<see cref="MapLayoutInfo.Props"/>). The prop's id follows it,
        /// as in <c>#:big-tree</c>.
        /// The tile is <see cref="MapTile.Obstacle"/>, like every other tile of the prop's footprint, which the sheet writes as a plain
        /// <c>#</c>.
        /// </summary>
        public const string PropPrefix = "#:";

        /// <summary>
        /// Returns the kind of tile that a one-character code stands for.
        /// The spawn point is grass, and <see cref="Allotment"/> gives the soil alone, without a label.
        /// </summary>
        public static MapTile Decode(char code) => code switch
        {
            Grass       => MapTile.Grass,
            Spawn       => MapTile.Grass,
            Path        => MapTile.Path,
            Obstacle    => MapTile.Obstacle,
            Water       => MapTile.Water,
            Allotment   => MapTile.Allotment,
            Merchant    => MapTile.Merchant,
            _           => throw new ArgumentException($"'{code}' is not a tile code"),
        };

        /// <summary>
        /// Returns whether a one-character sheet cell is a valid tile code, the spawn point included.
        /// A lone <c>A</c> isn't, because an allotment tile is written with its label (<see cref="AllotmentPrefix"/>).
        /// </summary>
        public static bool IsSingleCharacterSheetCode(char code)
            => code == Spawn || code == Grass || code == Path || code == Obstacle || code == Water || code == Merchant;

        public static bool IsWalkable(MapTile tile) => tile switch
        {
            MapTile.Grass     => true,
            MapTile.Path      => true,
            MapTile.Allotment => true,
            _                 => false,
        };
    }

    /// <summary>One map row of a layout as the sheet writes it: one cell per tile.</summary>
    public class MapLayoutSourceRow
    {
        public List<string> Tiles { get; private set; } = new List<string>();

        MapLayoutSourceRow() { }

        public MapLayoutSourceRow(List<string> tiles)
        {
            Tiles = tiles;
        }
    }

    /// <summary>
    /// A layout as the <c>MapLayouts</c> sheet writes it.
    /// The sheet has one item per layout, spread over as many sheet rows as the map has rows.
    /// The columns <c>Rows[].Tiles[0]</c> to <c>Rows[].Tiles[N]</c> hold one tile each, so the sheet looks like the map.
    /// <see cref="ToConfigData"/> turns the item into the <see cref="MapLayoutInfo"/> that the game uses, and reports every rule it
    /// breaks as a build error.
    /// </summary>
    public class MapLayoutSourceItem : IGameConfigSourceItem<MapLayoutId, MapLayoutInfo>
    {
        public MapLayoutId              Id              { get; private set; }
        public List<MapLayoutSourceRow> Rows            { get; private set; } = new List<MapLayoutSourceRow>();

        public MapLayoutId ConfigKey => Id;

        MapLayoutSourceItem() { }

        public MapLayoutSourceItem(MapLayoutId id, List<MapLayoutSourceRow> rows)
        {
            Id              = id;
            Rows            = rows;
        }

        public MapLayoutInfo ToConfigData(GameConfigBuildLog buildLog)
        {
            List<IReadOnlyList<string>> rows = new List<IReadOnlyList<string>>();
            foreach (MapLayoutSourceRow row in Rows ?? new List<MapLayoutSourceRow>())
                rows.Add(row?.Tiles ?? new List<string>());

            List<string>  errors = new List<string>();
            MapLayoutInfo layout = MapLayoutParser.TryParse(Id, rows, errors);
            foreach (string error in errors)
                buildLog.Error($"Map layout '{Id}': {error}");

            // The layout is null if there were errors, but the build stops on the reported errors before it uses the item.
            return layout;
        }
    }

    /// <summary>
    /// Turns a layout's sheet cells into a <see cref="MapLayoutInfo"/>, and checks every rule that a layout must keep.
    /// It is kept apart from the config build so that each rule can be unit-tested.
    /// <para>
    /// Allotments aren't listed separately.
    /// Every allotment tile is written <c>A:&lt;label&gt;</c>, and all the tiles with the same label are one allotment, whatever their
    /// shape and wherever they are.
    /// So two allotments can touch, and one allotment can be of any size, or even in several pieces.
    /// </para>
    /// </summary>
    public static class MapLayoutParser
    {
        /// <summary>
        /// The most tiles that a map can have across or down.
        /// It keeps a mistyped sheet from making a map that no client could hold.
        /// </summary>
        public const int MaxMapSide = 256;

        /// <summary>
        /// The most tiles that a map can have: <see cref="MaxMapSide"/> squared.
        /// So it is also the most of anything that a layout or a world has at most one of per tile: a layout's tiles, allotments,
        /// treasure tiles and props, and a world's crops and allotment owners.
        /// It is the serializer's limit for those collections (<c>[MaxCollectionSize]</c>).
        /// The serializer's default limit, 16,384 elements, would fit only the tiles of a map of 128 × 128.
        /// </summary>
        public const int MaxMapTiles = MaxMapSide * MaxMapSide;

        /// <summary>
        /// Returns whether <paramref name="label"/> can be an allotment's label.
        /// <list type="bullet">
        /// <item>It must be a valid <see cref="StringId{T}"/>: not empty, ASCII, and at most <see cref="IStringId.MaxLength"/>
        /// characters.</item>
        /// <item>Beyond that, it may have only the characters that the SDK's config parser accepts in a <c>StringId</c>: letters,
        /// digits, <c>_</c>, <c>-</c> and <c>.</c>.
        /// Unlike a <c>StringId</c> there, though, a label may start with a digit, because labels are often numbers, as in
        /// <c>A:1</c>.</item>
        /// </list>
        /// This keeps labels readable wherever they are shown or stored, and keeps spaces, <c>:</c> and the like out of them.
        /// Labels are case-sensitive: <c>north</c> and <c>North</c> are two allotments.
        /// <para>
        /// The same rule applies to the labels of treasure tiles and to prop ids.
        /// </para>
        /// </summary>
        public static bool IsValidAllotmentLabel(string label)
        {
            if (string.IsNullOrEmpty(label) || label.Length > IStringId.MaxLength)
                return false;
            foreach (char c in label)
            {
                bool ok = (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '_' || c == '-' || c == '.';
                if (!ok)
                    return false;
            }
            return true;
        }

        /// <summary>
        /// Parses the layout.
        /// Every broken rule is added to <paramref name="errors"/>, naming map rows and columns counted from 0 at the top left.
        /// Returns null if any rule was broken.
        /// </summary>
        public static MapLayoutInfo TryParse(MapLayoutId id, IReadOnlyList<IReadOnlyList<string>> rows, List<string> errors)
        {
            int errorsBefore = errors.Count;

            if (id == null)
                errors.Add("the layout has no id");

            int height = rows.Count;
            if (height == 0)
            {
                errors.Add("the layout has no map rows");
                return null;
            }

            // The width is the first row's. A spreadsheet gives every row the same number of columns, so a row with a different
            // count has cells left empty at its end.
            int width = rows[0].Count;
            if (width == 0)
            {
                errors.Add("the first map row has no tiles");
                return null;
            }
            if (width > MaxMapSide || height > MaxMapSide)
                errors.Add(FormattableString.Invariant($"the map is {width} x {height} tiles; neither side may be more than {MaxMapSide}"));

            MapTile[]                         tiles            = new MapTile[width * height];
            AllotmentId[]                     tileAllotments   = new AllotmentId[width * height];
            List<IntVector2>                  merchantTiles    = new List<IntVector2>();
            List<IntVector2>                  spawns           = new List<IntVector2>();
            List<TreasureSpot>                treasureSpots    = new List<TreasureSpot>();
            List<PlacedProp>                  props            = new List<PlacedProp>();
            List<string>                      cellErrors       = new List<string>();

            for (int y = 0; y < height; y++)
            {
                IReadOnlyList<string> row = rows[y];
                if (row.Count == 0 || row.All(cell => string.IsNullOrWhiteSpace(cell)))
                {
                    // The sheet keeps a blank row as a map row with no tiles, so it is reported here rather than silently lost.
                    cellErrors.Add(FormattableString.Invariant($"map row {y} is blank"));
                    continue;
                }
                if (row.Count != width)
                {
                    cellErrors.Add(FormattableString.Invariant($"map row {y} has {row.Count} tiles, but the first row has {width}"));
                    continue;
                }

                for (int x = 0; x < width; x++)
                {
                    string cell = row[x]?.Trim() ?? "";
                    int    ndx  = y * width + x;

                    if (cell.StartsWith(MapTileCodes.AllotmentPrefix, StringComparison.Ordinal))
                    {
                        string label = cell.Substring(MapTileCodes.AllotmentPrefix.Length);
                        if (!IsValidAllotmentLabel(label))
                        {
                            cellErrors.Add(
                                label.Length == 0                  ? FormattableString.Invariant($"the allotment tile at column {x} of map row {y} has no label; write it as A:<label>, such as A:1")
                                : label.Length > IStringId.MaxLength ? FormattableString.Invariant($"the allotment tile at column {x} of map row {y} has a label of {label.Length} characters; it may have at most {IStringId.MaxLength}")
                                :                                      FormattableString.Invariant($"the allotment tile at column {x} of map row {y} has the label '{label}', but a label may only have letters, digits, '_', '-' and '.'"));
                            continue;
                        }

                        tiles[ndx]          = MapTile.Allotment;
                        tileAllotments[ndx] = AllotmentId.FromString(label);
                        continue;
                    }

                    if (cell.StartsWith(MapTileCodes.TreasurePrefix, StringComparison.Ordinal))
                    {
                        string label = cell.Substring(MapTileCodes.TreasurePrefix.Length);
                        if (!IsValidAllotmentLabel(label))
                        {
                            cellErrors.Add(
                                label.Length == 0                  ? FormattableString.Invariant($"the treasure tile at column {x} of map row {y} has no label; write it as D:<label>, such as D:rock")
                                : label.Length > IStringId.MaxLength ? FormattableString.Invariant($"the treasure tile at column {x} of map row {y} has a label of {label.Length} characters; it may have at most {IStringId.MaxLength}")
                                :                                      FormattableString.Invariant($"the treasure tile at column {x} of map row {y} has the label '{label}', but a label may only have letters, digits, '_', '-' and '.'"));
                            continue;
                        }
                        tiles[ndx] = MapTile.Grass;
                        treasureSpots.Add(new TreasureSpot(new IntVector2(x, y), TreasureHintId.FromString(label)));
                        continue;
                    }

                    if (cell.StartsWith(MapTileCodes.PropPrefix, StringComparison.Ordinal))
                    {
                        string prop = cell.Substring(MapTileCodes.PropPrefix.Length);
                        if (!IsValidAllotmentLabel(prop))
                        {
                            cellErrors.Add(
                                prop.Length == 0                    ? FormattableString.Invariant($"the prop tile at column {x} of map row {y} names no prop; write it as #:<prop>, such as #:big-tree")
                                : prop.Length > IStringId.MaxLength ? FormattableString.Invariant($"the prop tile at column {x} of map row {y} names a prop of {prop.Length} characters; it may have at most {IStringId.MaxLength}")
                                :                                     FormattableString.Invariant($"the prop tile at column {x} of map row {y} names the prop '{prop}', but a prop id may only have letters, digits, '_', '-' and '.'"));
                            continue;
                        }
                        tiles[ndx] = MapTile.Obstacle;
                        props.Add(new PlacedProp(new IntVector2(x, y), PropId.FromString(prop)));
                        continue;
                    }

                    if (cell.Length != 1 || !MapTileCodes.IsSingleCharacterSheetCode(cell[0]))
                    {
                        cellErrors.Add(
                            cell.Length == 0                            ? FormattableString.Invariant($"the tile at column {x} of map row {y} is empty")
                            : cell == MapTileCodes.Allotment.ToString() ? FormattableString.Invariant($"the allotment tile at column {x} of map row {y} has no label; write it as A:<label>, such as A:1")
                            :                                             FormattableString.Invariant($"the tile at column {x} of map row {y} is '{cell}', which is not a tile code"));
                        continue;
                    }

                    char code = cell[0];
                    if (code == MapTileCodes.Merchant)
                        merchantTiles.Add(new IntVector2(x, y));
                    if (code == MapTileCodes.Spawn)
                        spawns.Add(new IntVector2(x, y));
                    tiles[ndx] = MapTileCodes.Decode(code);
                }
            }

            // Report only the first few cell errors, which are enough to say what is wrong; a badly broken sheet would otherwise
            // report every cell.
            const int MaxCellErrors = 10;
            for (int ndx = 0; ndx < Math.Min(cellErrors.Count, MaxCellErrors); ndx++)
                errors.Add(cellErrors[ndx]);
            if (cellErrors.Count > MaxCellErrors)
                errors.Add(FormattableString.Invariant($"and {cellErrors.Count - MaxCellErrors} more problems with tiles"));
            if (cellErrors.Count > 0)
                return null;

            IntVector2 merchant = CheckMerchant(merchantTiles, errors);
            if (spawns.Count != 1)
                errors.Add(FormattableString.Invariant($"the layout must have exactly one spawn point (S), but has {spawns.Count}"));

            if (tileAllotments.All(allotmentId => allotmentId == null))
                errors.Add("the layout has no allotments (A:<label>)");

            if (errors.Count > errorsBefore)
                return null;

            MapLayoutInfo layout = new MapLayoutInfo(id, width, height, tiles, tileAllotments, merchant, spawns[0], treasureSpots, props);
            CheckReachable(layout, errors);
            return errors.Count > errorsBefore ? null : layout;
        }

        /// <summary>
        /// Returns the merchant's top-left tile, from the layout's <c>T</c> cells in reading order, and checks that the cells form
        /// exactly one square block, <see cref="MapLayoutInfo.MerchantSize"/> tiles on each side:
        /// <list type="bullet">
        /// <item>the first <c>T</c> is the block's top-left corner;</item>
        /// <item>every other tile of the block is a <c>T</c>;</item>
        /// <item>no <c>T</c> is outside the block.</item>
        /// </list>
        /// The first problem found is reported, naming a cell.
        /// </summary>
        static IntVector2 CheckMerchant(List<IntVector2> tiles, List<string> errors)
        {
            const int Size = MapLayoutInfo.MerchantSize;
            if (tiles.Count == 0)
            {
                errors.Add(FormattableString.Invariant($"the layout has no merchant; write it as a block of {Size} x {Size} T tiles"));
                return default;
            }

            IntVector2          corner     = tiles[0];
            HashSet<IntVector2> isMerchant = new HashSet<IntVector2>(tiles);
            for (int y = corner.Y; y < corner.Y + Size; y++)
            {
                for (int x = corner.X; x < corner.X + Size; x++)
                {
                    if (!isMerchant.Contains(new IntVector2(x, y)))
                    {
                        errors.Add(FormattableString.Invariant($"the merchant at column {corner.X} of map row {corner.Y} must be a block of {Size} x {Size} T tiles, but the tile at column {x} of map row {y} isn't a T"));
                        return corner;
                    }
                }
            }
            foreach (IntVector2 tile in tiles)
            {
                bool inBlock = tile.X >= corner.X && tile.X < corner.X + Size && tile.Y >= corner.Y && tile.Y < corner.Y + Size;
                if (!inBlock)
                {
                    errors.Add(FormattableString.Invariant($"the T at column {tile.X} of map row {tile.Y} is outside the merchant at column {corner.X} of map row {corner.Y}; a layout has exactly one merchant, a block of {Size} x {Size} T tiles"));
                    break;
                }
            }
            return corner;
        }

        /// <summary>
        /// Checks that every tile of every allotment, every tile that a treasure can be buried on, and at least one tile at the
        /// merchant (<see cref="MapLayoutInfo.IsNearMerchant"/>) can be walked to from the spawn point.
        /// </summary>
        static void CheckReachable(MapLayoutInfo layout, List<string> errors)
        {
            bool[]     reached = new bool[layout.Width * layout.Height];
            Queue<int> open    = new Queue<int>();
            int        start   = layout.Spawn.Y * layout.Width + layout.Spawn.X;
            reached[start] = true;
            open.Enqueue(start);
            while (open.Count > 0)
            {
                int        ndx  = open.Dequeue();
                IntVector2 tile = new IntVector2(ndx % layout.Width, ndx / layout.Width);
                foreach (IntVector2 offset in Neighbours)
                {
                    IntVector2 neighbour = tile + offset;
                    if (!layout.IsWalkable(neighbour))
                        continue;
                    int neighbourNdx = neighbour.Y * layout.Width + neighbour.X;
                    if (reached[neighbourNdx])
                        continue;
                    reached[neighbourNdx] = true;
                    open.Enqueue(neighbourNdx);
                }
            }

            // Allotment and treasure tiles are walkable by construction, because they are soil and grass, so the search can reach them.
            // One error per allotment, naming its first unreached tile and how many there are.
            Dictionary<AllotmentId, int>        numUnreached   = new Dictionary<AllotmentId, int>();
            Dictionary<AllotmentId, IntVector2> firstUnreached = new Dictionary<AllotmentId, IntVector2>();
            for (int y = 0; y < layout.Height; y++)
            {
                for (int x = 0; x < layout.Width; x++)
                {
                    IntVector2  tile      = new IntVector2(x, y);
                    AllotmentId allotment = layout.TryGetAllotmentAt(tile);
                    if (allotment == null || reached[y * layout.Width + x])
                        continue;
                    if (!firstUnreached.ContainsKey(allotment))
                        firstUnreached.Add(allotment, tile);
                    numUnreached[allotment] = numUnreached.GetValueOrDefault(allotment) + 1;
                }
            }
            foreach (AllotmentId allotment in layout.AllotmentIds)
            {
                if (!numUnreached.TryGetValue(allotment, out int count))
                    continue;
                IntVector2 tile = firstUnreached[allotment];
                errors.Add(count == 1
                    ? FormattableString.Invariant($"the tile at column {tile.X}, map row {tile.Y} of allotment '{allotment}' can't be reached from the spawn point")
                    : FormattableString.Invariant($"{count} tiles of allotment '{allotment}', the first at column {tile.X}, map row {tile.Y}, can't be reached from the spawn point"));
            }

            // One error for all the treasure tiles, naming the first unreached one. A treasure buried there could never be dug up.
            int        numSpotsUnreached  = 0;
            IntVector2 firstSpotUnreached = default;
            foreach (TreasureSpot spot in layout.TreasureSpots)
            {
                if (reached[spot.Tile.Y * layout.Width + spot.Tile.X])
                    continue;
                if (numSpotsUnreached++ == 0)
                    firstSpotUnreached = spot.Tile;
            }
            if (numSpotsUnreached > 0)
            {
                errors.Add(numSpotsUnreached == 1
                    ? FormattableString.Invariant($"the treasure tile at column {firstSpotUnreached.X}, map row {firstSpotUnreached.Y} can't be reached from the spawn point")
                    : FormattableString.Invariant($"{numSpotsUnreached} treasure tiles, the first at column {firstSpotUnreached.X}, map row {firstSpotUnreached.Y}, can't be reached from the spawn point"));
            }

            bool merchantReachable = false;
            for (int ny = layout.Merchant.Y - 1; ny <= layout.Merchant.Y + MapLayoutInfo.MerchantSize; ny++)
            {
                for (int nx = layout.Merchant.X - 1; nx <= layout.Merchant.X + MapLayoutInfo.MerchantSize; nx++)
                {
                    if (layout.IsWalkable(new IntVector2(nx, ny)) && reached[ny * layout.Width + nx])
                        merchantReachable = true;
                }
            }
            if (!merchantReachable)
                errors.Add(FormattableString.Invariant($"the merchant at column {layout.Merchant.X}, map row {layout.Merchant.Y} can't be reached from the spawn point"));
        }

        // The search steps only to the four straight neighbours of a tile. That reaches the same tiles as a route does, because a
        // route's diagonal step needs both tiles beside it to be walkable (RouteFinder.CanStep), so it can always be replaced by two
        // straight steps.
        static readonly IntVector2[] Neighbours = new IntVector2[] { new IntVector2(1, 0), new IntVector2(-1, 0), new IntVector2(0, 1), new IntVector2(0, -1) };
    }
}
