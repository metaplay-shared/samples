using Game.Logic;
using Metaplay.Core.Math;
using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using WebClient.Components.Items;

namespace WebClient.Components.Map;

/// <summary>
/// The kinds of ground that the map renderer (<c>wwwroot/js/world-map.js</c>) draws, numbered as the renderer numbers them.
/// The layout's own tile kinds are mapped onto these in <see cref="WorldMapRenderer.TerrainOf"/>, so that the renderer doesn't
/// depend on how the game numbers its tiles.
/// </summary>
public enum WorldMapTerrain
{
    Grass       = 0,
    Path        = 1,
    Obstacle    = 2,
    Water       = 3,
    Soil        = 4,
    Merchant    = 5,
}

/// <summary>
/// The .NET side of one map canvas: it creates the JavaScript renderer on the canvas, and passes the renderer what to draw.
/// Everything crosses to JavaScript as arrays of numbers and strings, which need no serialization metadata, and so survive
/// trimming.
/// </summary>
public sealed class WorldMapRenderer : IAsyncDisposable
{
    const string ModulePath = "./js/world-map.js";

    readonly IJSObjectReference _module;
    readonly IJSObjectReference _map;

    WorldMapRenderer(IJSObjectReference module, IJSObjectReference map)
    {
        _module = module;
        _map    = map;
    }

    /// <summary>
    /// Creates the renderer on <paramref name="canvas"/>, sized to <paramref name="host"/>.
    /// The renderer calls two <c>[JSInvokable]</c> methods of <paramref name="callbacks"/>:
    /// <list type="bullet">
    /// <item><c>OnTileTappedFromMap(int x, int y, string? groundItemId)</c>, with the id of the ground item under the tap, or
    /// null;</item>
    /// <item><c>OnFollowingChanged(bool following)</c>.</item>
    /// </list>
    /// <para>
    /// Loading the module takes a moment, and its owner may be disposed meanwhile.
    /// So once the module has loaded, this asks <paramref name="isAbandoned"/>. If that returns true, nothing is created, the
    /// module is released, and the result is null.
    /// That way, the renderer is never handed callbacks that have already been disposed.
    /// </para>
    /// </summary>
    public static async Task<WorldMapRenderer?> CreateAsync<TCallbacks>(IJSRuntime js, ElementReference host, ElementReference canvas, DotNetObjectReference<TCallbacks> callbacks, Func<bool> isAbandoned)
        where TCallbacks : class
    {
        IJSObjectReference module = await js.InvokeAsync<IJSObjectReference>("import", ModulePath);
        if (isAbandoned())
        {
            await module.DisposeAsync();
            return null;
        }
        IJSObjectReference map = await module.InvokeAsync<IJSObjectReference>("createWorldMap", host, canvas, callbacks);
        return new WorldMapRenderer(module, map);
    }

    /// <summary>
    /// Sets the map to draw, with the allotment that each tile is on (<see cref="MapLayoutInfo.TileAllotments"/>).
    /// The view starts on the player's character if the characters have been passed already, and otherwise on the middle of the
    /// map.
    /// <para>
    /// The props that the layout places (<see cref="MapLayoutInfo.Props"/>) are drawn as one sprite each, with their art and
    /// footprint from <paramref name="config"/>.
    /// A prop whose art the art pack doesn't have is drawn tile by tile, as plain rocks.
    /// The merchant is drawn once over its footprint (<see cref="MapLayoutInfo.Merchant"/>,
    /// <see cref="MapLayoutInfo.MerchantSize"/>).
    /// </para>
    /// </summary>
    public ValueTask SetLayoutAsync(MapLayoutInfo layout, SharedGameConfig config)
    {
        int[] terrain = new int[layout.Width * layout.Height];
        for (int y = 0; y < layout.Height; y++)
        {
            for (int x = 0; x < layout.Width; x++)
                terrain[y * layout.Width + x] = (int)TerrainOf(layout.TileAt(new IntVector2(x, y)));
        }

        List<int>    propNumbers = new List<int>();
        List<string> propArts    = new List<string>();
        foreach (PlacedProp placed in layout.Props)
        {
            PropInfo prop = placed.Prop.GetItem(config);
            propNumbers.AddRange(new[] { placed.Tile.X, placed.Tile.Y, prop.Width, prop.Height });
            propArts.Add(prop.Art);
        }
        string?[] allotments = layout.TileAllotments.Select(allotment => allotment?.Value).ToArray();
        int[]     merchant   = new[] { layout.Merchant.X, layout.Merchant.Y, MapLayoutInfo.MerchantSize, MapLayoutInfo.MerchantSize };
        return _map.InvokeVoidAsync("setLayout", layout.Width, layout.Height, terrain, allotments, propNumbers.ToArray(), propArts.ToArray(), merchant);
    }

    /// <summary>Sets the characters to draw, replacing the previous ones.</summary>
    public ValueTask SetCharactersAsync(CharacterPayload payload) =>
        _map.InvokeVoidAsync("setCharacters", payload.Ids, payload.Names, payload.Numbers, payload.Outfits);

    /// <summary>Sets the stacks of items lying on the ground, replacing the previous ones.</summary>
    public ValueTask SetGroundItemsAsync(GroundItemPayload payload) =>
        _map.InvokeVoidAsync("setGroundItems", payload.Ids, payload.Icons, payload.IconArts, payload.Numbers);

    /// <summary>Sets the crops growing in the world, replacing the previous ones.</summary>
    public ValueTask SetCropsAsync(CropPayload payload) =>
        _map.InvokeVoidAsync("setCrops", payload.Icons, payload.Numbers, payload.Arts, payload.GrowingStages);

    /// <summary>Sets the allotments that have an owner, replacing the previous ones.</summary>
    public ValueTask SetAllotmentOwnersAsync(AllotmentOwnerPayload payload) =>
        _map.InvokeVoidAsync("setAllotmentOwners", payload.Labels, payload.Names, payload.Mine);

    /// <summary>Sets the speech bubbles over the characters, replacing the previous ones.</summary>
    public ValueTask SetChatBubblesAsync(IReadOnlyList<MapChatBubble> bubbles)
    {
        string[] ids   = new string[bubbles.Count];
        string[] texts = new string[bubbles.Count];
        int[]    order = new int[bubbles.Count];
        for (int i = 0; i < bubbles.Count; i++)
        {
            ids[i]   = bubbles[i].CharacterId;
            texts[i] = bubbles[i].Text ?? "";
            order[i] = bubbles[i].Order;
        }
        return _map.InvokeVoidAsync("setChatBubbles", ids, texts, order);
    }

    /// <summary>Marks the tile that the player's character is walking to, or clears the mark when given null.</summary>
    public ValueTask SetDestinationAsync(int? x, int? y) => _map.InvokeVoidAsync("setDestination", x, y);

    /// <summary>Moves the view to centre on a position in tiles, and stops following the player's character.</summary>
    public ValueTask PanToAsync(double x, double y) => _map.InvokeVoidAsync("panTo", x, y);

    /// <summary>Moves the view back to the player's character, and follows the character again.</summary>
    public ValueTask FollowLocalAsync() => _map.InvokeVoidAsync("followLocal");

    public async ValueTask DisposeAsync()
    {
        try
        {
            await _map.InvokeVoidAsync("dispose");
            await _map.DisposeAsync();
            await _module.DisposeAsync();
        }
        catch (JSDisconnectedException)
        {
            // The page is going away, and the renderer with it.
        }
    }

    /// <summary>
    /// Returns the renderer's kind of ground for a layout tile.
    /// A tile kind added to the game later is drawn as grass until it is mapped here.
    /// </summary>
    public static WorldMapTerrain TerrainOf(MapTile tile) => tile switch
    {
        MapTile.Grass       => WorldMapTerrain.Grass,
        MapTile.Path        => WorldMapTerrain.Path,
        MapTile.Obstacle    => WorldMapTerrain.Obstacle,
        MapTile.Water       => WorldMapTerrain.Water,
        MapTile.Allotment   => WorldMapTerrain.Soil,
        MapTile.Merchant    => WorldMapTerrain.Merchant,
        _                   => WorldMapTerrain.Grass,
    };

    /// <summary>
    /// The characters in the form the renderer takes: parallel arrays, with one entry per character.
    /// Each character has four numbers (x, y, facing, flags) and an outfit key (<see cref="MapOutfit"/>), empty for none.
    /// Two payloads built from the same characters are equal, which is how <see cref="WorldMapView"/> skips pushing an unchanged
    /// list.
    /// </summary>
    public sealed class CharacterPayload
    {
        public const int FlagLocal  = 1;
        public const int FlagAway   = 2;
        public const int FlagMoving = 4;

        /// <summary>
        /// Positions are sent to a thousandth of a tile, which is far finer than a pixel at any zoom.
        /// So the pushes stay small, and a character that hasn't visibly moved leaves the payload unchanged.
        /// </summary>
        const int PositionDecimals = 3;

        public string[] Ids     { get; }
        public string[] Names   { get; }
        public double[] Numbers { get; }
        public string[] Outfits { get; }

        public CharacterPayload(IReadOnlyList<MapCharacter> characters)
        {
            int count = characters.Count;
            Ids     = new string[count];
            Names   = new string[count];
            Numbers = new double[count * 4];
            Outfits = new string[count];
            for (int i = 0; i < count; i++)
            {
                MapCharacter c = characters[i];
                Ids[i]   = c.Id;
                Names[i] = c.Name ?? "";
                Numbers[i * 4]     = Math.Round(c.X, PositionDecimals);
                Numbers[i * 4 + 1] = Math.Round(c.Y, PositionDecimals);
                Numbers[i * 4 + 2] = (int)c.Facing;
                Numbers[i * 4 + 3] = (c.IsLocal ? FlagLocal : 0) | (c.IsAway ? FlagAway : 0) | (c.IsMoving ? FlagMoving : 0);
                Outfits[i]         = c.Outfit?.Key ?? "";
            }
        }

        public bool SameAs(CharacterPayload? other) =>
            other != null
            && Ids.AsSpan().SequenceEqual(other.Ids)
            && Names.AsSpan().SequenceEqual(other.Names)
            && Numbers.AsSpan().SequenceEqual(other.Numbers)
            && Outfits.AsSpan().SequenceEqual(other.Outfits);
    }

    /// <summary>
    /// The owned allotments in the form the renderer takes: parallel arrays, with one entry per allotment.
    /// Two payloads built from the same owners are equal, which is how <see cref="WorldMapView"/> skips pushing an unchanged list.
    /// </summary>
    public sealed class AllotmentOwnerPayload
    {
        public string[] Labels  { get; }
        public string[] Names   { get; }
        public bool[]   Mine    { get; }

        public AllotmentOwnerPayload(IReadOnlyList<MapAllotmentOwner> owners)
        {
            int count = owners.Count;
            Labels  = new string[count];
            Names   = new string[count];
            Mine    = new bool[count];
            for (int i = 0; i < count; i++)
            {
                Labels[i]  = owners[i].Allotment.Value;
                Names[i]   = owners[i].OwnerName ?? "";
                Mine[i]    = owners[i].IsMine;
            }
        }

        public bool SameAs(AllotmentOwnerPayload? other) =>
            other != null
            && Labels.AsSpan().SequenceEqual(other.Labels)
            && Names.AsSpan().SequenceEqual(other.Names)
            && Mine.AsSpan().SequenceEqual(other.Mine);
    }

    /// <summary>
    /// The crops in the form the renderer takes: parallel arrays, with one entry per crop.
    /// Each crop has its icon, its art, and four numbers (x, y, stage, flags).
    /// The payload also has the number of growing stages, which is the same for every crop.
    /// Two payloads built from the same crops are equal, which is how <see cref="WorldMapView"/> skips pushing an unchanged list.
    /// </summary>
    public sealed class CropPayload
    {
        public const int FlagRipe        = 1;
        public const int FlagMine        = 2;
        public const int FlagHighlighted = 4;

        public string[] Icons         { get; }
        public string[] Arts          { get; }
        public int[]    Numbers       { get; }

        /// <summary>How many stages a crop grows in before it is ripe (<see cref="GlobalConfig.CropGrowingStages"/>).</summary>
        public int      GrowingStages { get; }

        public CropPayload(IReadOnlyList<MapCrop> crops, int growingStages)
        {
            int count = crops.Count;
            Icons         = new string[count];
            Arts          = new string[count];
            Numbers       = new int[count * 4];
            GrowingStages = growingStages;
            for (int i = 0; i < count; i++)
            {
                MapCrop crop = crops[i];
                Icons[i] = crop.Icon ?? "";
                Arts[i]  = crop.Art ?? "";
                Numbers[i * 4]     = crop.X;
                Numbers[i * 4 + 1] = crop.Y;
                Numbers[i * 4 + 2] = crop.Stage;
                Numbers[i * 4 + 3] = (crop.IsRipe ? FlagRipe : 0) | (crop.IsMine ? FlagMine : 0) | (crop.IsHighlighted ? FlagHighlighted : 0);
            }
        }

        public bool SameAs(CropPayload? other) =>
            other != null
            && GrowingStages == other.GrowingStages
            && Icons.AsSpan().SequenceEqual(other.Icons)
            && Arts.AsSpan().SequenceEqual(other.Arts)
            && Numbers.AsSpan().SequenceEqual(other.Numbers);
    }

    /// <summary>
    /// The ground items in the form the renderer takes: parallel arrays, with one entry per stack.
    /// Each stack has its id, its icon, its icon art, and four numbers (x, y, count, flags).
    /// Two payloads built from the same stacks are equal, which is how <see cref="WorldMapView"/> skips pushing an unchanged list.
    /// </summary>
    public sealed class GroundItemPayload
    {
        public const int FlagHighlighted = 1;
        public const int FlagBeside      = 2;

        public string[] Ids      { get; }
        public string[] Icons    { get; }
        /// <summary>
        /// Each stack's icon in the art pack (<see cref="ItemIconRef.Art"/>), or an empty string to draw its emoji instead.
        /// </summary>
        public string[] IconArts { get; }
        public int[]    Numbers  { get; }

        public GroundItemPayload(IReadOnlyList<MapGroundItem> items)
        {
            int count = items.Count;
            Ids      = new string[count];
            Icons    = new string[count];
            IconArts = new string[count];
            Numbers  = new int[count * 4];
            for (int i = 0; i < count; i++)
            {
                MapGroundItem item = items[i];
                Ids[i]   = item.Id;
                Icons[i]    = item.Icon.Emoji ?? "";
                IconArts[i] = item.Icon.Art ?? "";
                Numbers[i * 4]     = item.X;
                Numbers[i * 4 + 1] = item.Y;
                Numbers[i * 4 + 2] = item.Count;
                Numbers[i * 4 + 3] = (item.IsHighlighted ? FlagHighlighted : 0) | (item.IsBesideLocalCharacter ? FlagBeside : 0);
            }
        }

        public bool SameAs(GroundItemPayload? other) =>
            other != null
            && Ids.AsSpan().SequenceEqual(other.Ids)
            && Icons.AsSpan().SequenceEqual(other.Icons)
            && IconArts.AsSpan().SequenceEqual(other.IconArts)
            && Numbers.AsSpan().SequenceEqual(other.Numbers);
    }
}
