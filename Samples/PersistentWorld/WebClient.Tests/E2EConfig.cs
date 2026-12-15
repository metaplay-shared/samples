using System.Globalization;
using System.Text.RegularExpressions;
using Game.Logic;
using Game.Logic.Tests;
using Metaplay.Core;
using Metaplay.Core.Config;
using Metaplay.Core.Math;

namespace WebClient.Tests;

/// <summary>
/// The game config of the server under test, loaded the way the game loads it, from the archive that the server booted from.
/// <list type="bullet">
/// <item>Under the E2E harness, that is the harness's variant, which it names in the server's options (<c>BuiltinGameConfig:Path</c>):
/// the sheets with <c>GameConfigSource/E2EOverrides/</c> laid over them (see <c>e2e.toml</c>).</item>
/// <item>Against a hand-started stack, it is the committed <c>Backend/Server/GameConfig/StaticGameConfig.mpa</c>.</item>
/// </list>
/// A test reads what it expects from here (a grow time, a price, a starter count, an item's name or icon, a tile of the layout)
/// rather than restating it, so that the test holds for whatever the config is, the harness's overrides included.
/// <para>
/// Item types are named by their id strings, as the page's <c>data-item-id</c> attributes name them.
/// Where the specific item doesn't matter, a test picks one by what the config makes it: a seed is an item type with a crop, and a
/// garment one with a clothing slot (<see cref="StarterSeed"/>, <see cref="SellableProduce"/>, <see cref="GarmentTypes"/>, ...).
/// The layout's tiles come from <see cref="E2EMap"/>.
/// </para>
/// </summary>
internal static class E2EConfig
{
    static readonly Lazy<SharedGameConfig> _config = new Lazy<SharedGameConfig>(Load, LazyThreadSafetyMode.ExecutionAndPublication);

    /// <summary>The config, loaded on first use.</summary>
    public static SharedGameConfig Config => _config.Value;

    /// <summary>The game-wide tunables: prices, limits, the handout, the chat's limits, the walking speed.</summary>
    public static GlobalConfig Global => Config.Global;

    /// <summary>
    /// The path of the archive that the server under test booted from: the one its options name, or else its default, the committed
    /// archive. A relative path is the server's, from its directory.
    /// </summary>
    public static string ArchivePath
    {
        get
        {
            string serverDirectory = Path.Combine(
                (TestBuild.FindProjectRoot() ?? throw new InvalidOperationException($"Found no checkout above {AppContext.BaseDirectory} to read the game config from.")).FullName,
                "Backend", "Server");
            return Path.GetFullPath(ServerUnderTest.Option("BuiltinGameConfig:Path") ?? Path.Combine("GameConfig", "StaticGameConfig.mpa"), serverDirectory);
        }
    }

    static SharedGameConfig Load()
    {
        // The SDK has to know the game's types to read an archive of them.
        // The test assembly carries the integration info that the SDK's analyzers generate, as every Metaplay assembly in the repo
        // does (see WebClient.Tests.csproj).
        MetaplayCore.Initialize(IntegrationAssembly.FindRoots(typeof(E2EConfig).Assembly),
            init => init.ConfigureMetaSerialization(applicationName: "WebClient.Tests", outputDirectory: AppContext.BaseDirectory, generateRuntimeTypeInfo: true));

        string path = ArchivePath;
        if (!File.Exists(path))
            throw new InvalidOperationException($"The game config archive {path} does not exist.");
        ConfigArchive staticArchive = ConfigArchive.FromBytes(File.ReadAllBytes(path));
        ConfigArchive sharedArchive = ConfigArchive.FromBytes(staticArchive.GetEntryByName("Shared.mpa").Bytes);
        return (SharedGameConfig)GameConfigUtil.ImportSharedConfig(sharedArchive);
    }

    // Items.

    /// <summary>
    /// Returns the config's info on the item type <paramref name="item"/>, and fails if the config has no such item type.
    /// </summary>
    public static ItemInfo Item(string item) => Config.Items.GetValueOrDefault(ItemTypeId.FromString(item)) ?? throw new InvalidOperationException($"The game config has no item type '{item}'.");

    /// <summary>The name players see for the item type <paramref name="item"/>.</summary>
    public static string DisplayName(string item) => Item(item).DisplayName;

    /// <summary>The icon the client draws for the item type <paramref name="item"/>.</summary>
    public static string Icon(string item) => Item(item).Icon;

    /// <summary>
    /// Returns the icon of the item type <paramref name="item"/> in the art pack, or null if it has none, in which case the client
    /// draws <see cref="Icon"/> instead.
    /// The page shows the art pack's icon as <c>icons/&lt;it&gt;.webp</c>, and the map draws it as <c>icon.&lt;it&gt;</c>.
    /// </summary>
    public static string? IconArt(string item) => string.IsNullOrEmpty(Item(item).IconArt) ? null : Item(item).IconArt;

    /// <summary>The item categories, in the order of the ItemCategories sheet, which is the order of the merchant's groups.</summary>
    public static IReadOnlyList<ItemCategoryInfo> ItemCategoriesInOrder => Config.ItemCategories.Values.ToList();

    /// <summary>The category of the item type <paramref name="item"/>.</summary>
    public static ItemCategoryInfo CategoryOf(string item) => Item(item).Category.GetItem(Config);

    /// <summary>
    /// The name of the category of the item type <paramref name="item"/>, as the inventory's details and the merchant's group headings
    /// show it.
    /// </summary>
    public static string CategoryName(string item) => CategoryOf(item).DisplayName;

    /// <summary>The art pack id a garment is drawn with, as <see cref="GamePlayer.SeenCharacter.Outfit"/> names it, or null for none.</summary>
    public static string? ClothingArt(string? item) => item == null ? null : Item(item).ClothingArt;

    /// <summary>The coin (the Global sheet's <c>CoinItem</c>).</summary>
    public static string Currency => Config.CoinType.Id.ToString();

    /// <summary>The seeds, meaning the item types that have a crop, in the config's order.</summary>
    public static IReadOnlyList<string> SeedTypes => AllItems.Where(item => Config.Crops.ContainsKey(ItemTypeId.FromString(item))).ToList();

    /// <summary>The produce, meaning the item types that some crop gives, in the config's order.</summary>
    public static IReadOnlyList<string> ProduceTypes => AllItems.Where(item => Config.Crops.Values.Any(crop => crop.Produce.ToString() == item)).ToList();

    /// <summary>The garments, meaning the item types that have a clothing slot, in the config's order.</summary>
    public static IReadOnlyList<string> GarmentTypes => AllItems.Where(item => SlotOf(item) != null).ToList();

    /// <summary>Every item type, in the config's order.</summary>
    public static IReadOnlyList<string> AllItems => Config.Items.Values.Select(item => item.Id.ToString()).ToList();

    /// <summary>
    /// The ids of the clothing slots, in the order the game lists them, from head to feet (the wardrobe's, and
    /// <see cref="GamePlayer.OutfitKey"/>'s).
    /// </summary>
    public static IReadOnlyList<string> ClothingSlotsInOrder => Config.ClothingSlots.Keys.Select(slot => slot.Value).ToList();

    /// <summary>
    /// Returns the clothing slot <paramref name="id"/>.
    /// Slot ids are permanent, like item type ids, so a test may name the slot it needs; this fails the test if the config doesn't
    /// have it.
    /// </summary>
    public static string Slot(string id) =>
        Config.ClothingSlots.ContainsKey(ClothingSlotId.FromString(id)) ? id : throw new InvalidOperationException($"The config has no '{id}' slot, which this test needs.");

    /// <summary>The name of the clothing slot <paramref name="slot"/>, such as "Head".</summary>
    public static string SlotName(string slot) => Config.ClothingSlots[ClothingSlotId.FromString(slot)].DisplayName;

    /// <summary>The head slot.</summary>
    public static string HeadSlot => Slot("head");

    /// <summary>The top slot.</summary>
    public static string TopSlot => Slot("top");

    /// <summary>The bottom slot.</summary>
    public static string BottomSlot => Slot("bottom");

    /// <summary>The id of the slot that the garment <paramref name="item"/> is worn in, or null if it has no clothing slot.</summary>
    public static string? SlotOf(string item) => Item(item).ClothingSlot?.GetItem(Config).Id.Value;

    /// <summary>The tool a player digs with (<see cref="GlobalConfig.ShovelItem"/>).</summary>
    public static string Shovel => Global.ShovelItem.ToString();

    // The starter kit.

    /// <summary>How many of <paramref name="item"/> a new player starts with, worn ones included; 0 for an item type the starter kit doesn't have.</summary>
    public static int StarterCount(string item) => Config.StarterKit.TryGetValue(ItemTypeId.FromString(item), out StarterKitItem kit) ? kit.Count : 0;

    /// <summary>Whether a new player starts wearing <paramref name="item"/>.</summary>
    public static bool StarterWears(string item) => Config.StarterKit.TryGetValue(ItemTypeId.FromString(item), out StarterKitItem kit) && kit.Wear;

    /// <summary>
    /// How many of <paramref name="item"/> a new player starts with in the inventory: the starter kit's count, minus the one worn if the
    /// kit wears it.
    /// </summary>
    public static int StarterHeld(string item) => StarterCount(item) - (StarterWears(item) ? 1 : 0);

    /// <summary>The coins a new player starts with.</summary>
    public static int StarterCoins => StarterCount(Currency);

    /// <summary>The garment a new player starts wearing in the slot <paramref name="slot"/> (<c>head</c>, <c>top</c>, ...), or null for none.</summary>
    public static string? StarterWorn(string slot) =>
        Config.StarterKit.Values.Where(kit => kit.Wear && SlotOf(kit.ConfigKey.Value) == slot).Select(kit => kit.ConfigKey.Value).FirstOrDefault();

    /// <summary>The garment a new player starts wearing in <paramref name="slot"/>; fails the test when the starter kit wears none there.</summary>
    public static string RequireStarterWorn(string slot) =>
        StarterWorn(slot) ?? throw new InvalidOperationException($"The starter kit wears nothing in the '{slot}' slot, which this test needs.");

    /// <summary>
    /// The item types that a new player holds in the inventory, in the config's order.
    /// That is also the inventory's order, after the coin, which the inventory pins first.
    /// </summary>
    public static IReadOnlyList<string> StarterInventory => AllItems.Where(item => StarterHeld(item) > 0).ToList();

    /// <summary>
    /// Returns every item type of which <paramref name="countOf"/> gives a count above 0, with that count, in the order the inventory
    /// lists them: the coin first, and then the config's order.
    /// For example, <c>InInventoryOrder(StarterHeld)</c> is a new player's inventory as the inventory lists it.
    /// </summary>
    public static IReadOnlyList<(string Item, int Count)> InInventoryOrder(Func<string, int> countOf) =>
        AllItems.OrderBy(item => item == Currency ? 0 : 1).Select(item => (item, countOf(item))).Where(entry => entry.Item2 > 0).ToList();

    /// <summary>The seeds a new player starts with, in the config's order.</summary>
    public static IReadOnlyList<string> StarterSeeds => SeedTypes.Where(seed => StarterHeld(seed) > 0).ToList();

    /// <summary>
    /// The seed that ripens soonest of those a new player starts with, for a test that plants and waits for the crop.
    /// The harness's overrides make one of them quick to ripen (<c>GameConfigSource/E2EOverrides/Crops.csv</c>).
    /// </summary>
    public static string StarterSeed => StarterSeeds.OrderBy(seed => Crop(seed).GrowTime).FirstOrDefault()
        ?? throw new InvalidOperationException("A new player starts with no seeds, which this test needs.");

    /// <summary>
    /// Returns <paramref name="item"/> if a new player holds at least <paramref name="atLeast"/> of it in the inventory, and fails the test
    /// otherwise.
    /// </summary>
    public static string RequireStarterHeld(string item, int atLeast) => StarterHeld(item) >= atLeast ? item
        : throw new InvalidOperationException($"A new player holds {StarterHeld(item)} of '{item}', and this test needs at least {atLeast}.");

    /// <summary>
    /// Returns a seed that a new player starts with, other than <paramref name="seed"/>, and fails the test if the starter kit has
    /// only one kind of seed.
    /// </summary>
    public static string OtherStarterSeed(string seed) => StarterSeeds.FirstOrDefault(other => other != seed)
        ?? throw new InvalidOperationException("A new player starts with only one kind of seed, and this test needs two.");

    // Crops.

    /// <summary>The crop grown from <paramref name="seed"/>.</summary>
    public static CropInfo Crop(string seed) => Config.Crops.GetValueOrDefault(ItemTypeId.FromString(seed)) ?? throw new InvalidOperationException($"The game config has no crop for '{seed}'.");

    /// <summary>How long the crop grown from <paramref name="seed"/> takes to ripen.</summary>
    public static TimeSpan CropGrowTime(string seed) => Crop(seed).GrowTime.ToTimeSpan();

    /// <summary>
    /// How long a test waits for a crop planted from <paramref name="seed"/> to reach a stage: twice the crop's whole grow time, plus
    /// 20 seconds, to leave room for a slow machine.
    /// </summary>
    public static float RipenTimeoutMs(string seed) => (float)(CropGrowTime(seed) * 2 + TimeSpan.FromSeconds(20)).TotalMilliseconds;

    /// <summary>How many items of produce one harvest of the crop grown from <paramref name="seed"/> gives.</summary>
    public static int ProduceCount(string seed) => Crop(seed).ProduceCount;

    /// <summary>The item type a harvest of the crop grown from <paramref name="seed"/> gives.</summary>
    public static string Produce(string seed) => Crop(seed).Produce.ToString();

    /// <summary>The art of the crop grown from <paramref name="seed"/>, which its sprites are named after (<c>crop.&lt;art&gt;-ripe</c>).</summary>
    public static string CropArt(string seed) => Crop(seed).Art;

    /// <summary>How many stages every crop grows in before it is ripe (<see cref="GlobalConfig.CropGrowingStages"/>).</summary>
    public static int CropGrowingStages => Global.CropGrowingStages;

    /// <summary>
    /// The stage that the map is given for a ripe crop, the stage after the last growing stage (<see cref="Crop.StageAt"/>).
    /// </summary>
    public static int RipeStage => Global.CropGrowingStages;

    // The merchant.

    /// <summary>What the merchant sells one <paramref name="item"/> for, or null if it doesn't sell it.</summary>
    public static int? BuyPrice(string item) => Config.MerchantPrices.TryGetValue(ItemTypeId.FromString(item), out MerchantPriceInfo price) ? price.BuyPrice : null;

    /// <summary>What the merchant pays for one <paramref name="item"/>, or null if it doesn't buy it.</summary>
    public static int? SellPrice(string item) => Config.MerchantPrices.TryGetValue(ItemTypeId.FromString(item), out MerchantPriceInfo price) ? price.SellPrice : null;

    /// <summary>The produce the merchant buys, in the config's order.</summary>
    public static IReadOnlyList<string> SellableProduce => ProduceTypes.Where(item => SellPrice(item) != null).ToList();

    /// <summary>What the merchant sells one <paramref name="item"/> for second-hand, out of its stock, or null if it doesn't stock it.</summary>
    public static int? SecondHandPrice(string item) => Config.MerchantPrices.TryGetValue(ItemTypeId.FromString(item), out MerchantPriceInfo price) ? price.SecondHandPrice : null;

    /// <summary>The produce the merchant buys and sells second-hand, out of its stock, in the config's order.</summary>
    public static IReadOnlyList<string> SecondHandProduce => ProduceTypes.Where(item => SecondHandPrice(item) != null).ToList();

    /// <summary>
    /// The item types that the merchant always sells, which are those with a buy price.
    /// They are never part of the merchant's stock.
    /// </summary>
    public static IReadOnlyList<string> AlwaysSold => AllItems.Where(item => BuyPrice(item) != null).ToList();

    // Layouts.

    /// <summary>
    /// Returns the config's info on <paramref name="prop"/>, a prop that a layout places over its footprint of tiles: its art and
    /// its footprint.
    /// </summary>
    public static PropInfo Prop(MetaConfigId<PropInfo> prop) => prop.GetItem(Config);

    /// <summary>Returns the layout <paramref name="layoutId"/>, with the places on it that the tests use.</summary>
    public static E2EMap Map(string layoutId) => _maps.GetOrAdd(layoutId, id =>
        new E2EMap(Config.MapLayouts.TryGetValue(MapLayoutId.FromString(id), out MapLayoutInfo layout) ? layout : throw new InvalidOperationException($"The game config has no map layout '{id}'.")));

    /// <summary>The config's first layout, which the development map preview (<c>/dev/map</c>) shows unless asked for another.</summary>
    public static E2EMap FirstMap => Map(Config.MapLayouts.Keys.First().ToString());

    /// <summary>
    /// Every layout in the config, by id, in the config's order.
    /// These are the layouts that a world can be created with.
    /// </summary>
    public static IReadOnlyList<string> LayoutIds => Config.MapLayouts.Keys.Select(id => id.ToString()).ToList();

    /// <summary>Returns the layout of the world <paramref name="worldId"/>, which the admin API names.</summary>
    public static async Task<E2EMap> MapOfWorldAsync(string worldId)
    {
        if (_mapOfWorld.TryGetValue(worldId, out E2EMap? known))
            return known;
        string layoutId = (await AdminApi.GetWorldAsync(worldId)).LayoutId;
        return _mapOfWorld.GetOrAdd(worldId, Map(layoutId));
    }

    static readonly System.Collections.Concurrent.ConcurrentDictionary<string, E2EMap> _mapOfWorld = new System.Collections.Concurrent.ConcurrentDictionary<string, E2EMap>();

    static readonly System.Collections.Concurrent.ConcurrentDictionary<string, E2EMap> _maps = new System.Collections.Concurrent.ConcurrentDictionary<string, E2EMap>();
}

/// <summary>
/// One map layout of the config, and the places on it that the tests go to.
/// Each place is found from the layout rather than written down: the spawn point, the merchant and a tile to use it from, open
/// ground near a tile, and each allotment with a tile to stand on, a tile beside it that offers it, and a tile further off.
/// Routes between tiles are the game's own (<see cref="RouteFinder"/>).
/// </summary>
internal sealed class E2EMap
{
    public E2EMap(MapLayoutInfo layout)
    {
        Layout      = layout;
        Allotments  = layout.AllotmentIds
            .Select(id => E2EAllotment.TryCreate(this, id))
            .OfType<E2EAllotment>()
            .OrderBy(allotment => RouteLength(Spawn, allotment.Beside))
            .ToList();
    }

    public MapLayoutInfo Layout { get; }

    public IntVector2 Spawn       => Layout.Spawn;

    /// <summary>The top-left tile of the merchant's footprint, <see cref="MapLayoutInfo.MerchantSize"/> tiles a side.</summary>
    public IntVector2 Merchant => Layout.Merchant;

    /// <summary>The middle of the merchant's footprint, where the "Merchant" button centres the view.</summary>
    public (double X, double Y) MerchantCentre => Layout.MerchantCentre;

    /// <summary>How many rows the layout has.</summary>
    public int Height => Layout.Height;

    /// <summary>How many allotments the layout has.</summary>
    public int AllotmentCount => Layout.AllotmentCount;

    /// <summary>The allotments a test can walk up to, nearest the spawn point first.</summary>
    public IReadOnlyList<E2EAllotment> Allotments { get; }

    /// <summary>The allotment nearest the spawn point, vacant in a new world.</summary>
    public E2EAllotment NearestAllotment => Allotments.Count > 0 ? Allotments[0] : throw new InvalidOperationException($"Layout {Layout.Id} has no allotment a test can walk up to.");

    /// <summary>The allotment labelled <paramref name="label"/>.</summary>
    public E2EAllotment Allotment(string label) => Allotments.Single(allotment => allotment.Label == label);

    /// <summary>
    /// The tile to use the merchant from: the open ground next to any of the merchant's tiles, diagonals included
    /// (<see cref="MapLayoutInfo.IsNearMerchant"/>), that is nearest the spawn point.
    /// </summary>
    public IntVector2 MerchantUseTile => TilesNearMerchant()
        .Where(IsOpenGround)
        .OrderBy(tile => RouteLength(Spawn, tile))
        .ThenBy(tile => tile.Y).ThenBy(tile => tile.X)
        .First();

    /// <summary>
    /// Returns the tiles from which a character counts as being at the merchant (<see cref="MapLayoutInfo.IsNearMerchant"/>), walkable
    /// or not: the ring of tiles around the merchant's footprint.
    /// </summary>
    IEnumerable<IntVector2> TilesNearMerchant()
    {
        for (int y = Merchant.Y - 1; y <= Merchant.Y + MapLayoutInfo.MerchantSize; y++)
        {
            for (int x = Merchant.X - 1; x <= Merchant.X + MapLayoutInfo.MerchantSize; x++)
            {
                IntVector2 tile = new IntVector2(x, y);
                if (!Layout.IsMerchantTile(tile) && Layout.IsNearMerchant(tile))
                    yield return tile;
            }
        }
    }

    /// <summary>
    /// A blocked tile near the spawn point, for a test to tap, and open ground next to it, where the character stands first so that
    /// the blocked tile is in view.
    /// <list type="bullet">
    /// <item>The blocked tile is not one of the merchant's, because a tap on the merchant walks to a tile beside it.</item>
    /// <item>It is the nearest to the spawn point, counted along a row, a column or a diagonal, whichever is longest; of those equally
    /// near, the first in reading order.</item>
    /// <item>The open ground is the tile next to it with the shortest route from the spawn point.</item>
    /// </list>
    /// </summary>
    public (IntVector2 Blocked, IntVector2 Stand) BlockedTileNearSpawn()
    {
        for (int distance = 1; distance < Math.Max(Layout.Width, Layout.Height); distance++)
        {
            foreach (IntVector2 blocked in TilesAround(Spawn, distance).Where(tile => !IsWalkable(tile) && !Layout.IsMerchantTile(tile)))
            {
                IntVector2? stand = Neighbours(blocked)
                    .Where(tile => IsOpenGround(tile) && RouteLength(Spawn, tile) != int.MaxValue)
                    .OrderBy(tile => RouteLength(Spawn, tile))
                    .Cast<IntVector2?>()
                    .FirstOrDefault();
                if (stand is IntVector2 found)
                    return (blocked, found);
            }
        }
        throw new InvalidOperationException($"Layout {Layout.Id} has no blocked tile, other than the merchant's, with open ground next to it.");
    }

    /// <summary>
    /// The prop over several tiles, such as a big tree, that is nearest the spawn point, of those that a character can stand right in
    /// front of and right behind.
    /// Those two places must be open ground, in the middle column of the prop's footprint: just below its bottom row
    /// (<see cref="InFrontOf"/>), and just above its top row (<see cref="Behind"/>).
    /// </summary>
    public PlacedProp NearestBigProp => Layout.Props
        .Where(prop => E2EConfig.Prop(prop.Prop) is PropInfo info && info.Width * info.Height > 1)
        .Where(prop => IsOpenGround(InFrontOf(prop)) && IsOpenGround(Behind(prop)))
        .OrderBy(prop => RouteLength(Spawn, InFrontOf(prop)))
        .FirstOrDefault() ?? throw new InvalidOperationException($"Layout {Layout.Id} has no prop over several tiles with open ground in front of and behind it.");

    /// <summary>The tile just below the middle of <paramref name="prop"/>'s footprint, where a character stands in front of it.</summary>
    public IntVector2 InFrontOf(PlacedProp prop)
    {
        PropInfo info = E2EConfig.Prop(prop.Prop);
        return new IntVector2(prop.Tile.X + info.Width / 2, prop.Tile.Y + info.Height);
    }

    /// <summary>The tile just above the middle of <paramref name="prop"/>'s footprint, where a character stands behind it.</summary>
    public IntVector2 Behind(PlacedProp prop) => new IntVector2(prop.Tile.X + E2EConfig.Prop(prop.Prop).Width / 2, prop.Tile.Y - 1);

    /// <summary>Whether a character can stand on <paramref name="tile"/>.</summary>
    public bool IsWalkable(IntVector2 tile) => Layout.IsWalkable(tile);

    /// <summary>Whether <paramref name="tile"/> is "open ground": walkable, and not part of any allotment.</summary>
    public bool IsOpenGround(IntVector2 tile) => IsWalkable(tile) && Layout.TryGetAllotmentAt(tile) == null;

    /// <summary>
    /// Returns open ground at <paramref name="distance"/> tiles from <paramref name="from"/>, for a test to drop and pick up items on.
    /// <list type="bullet">
    /// <item>The distance is counted along a row, a column or a diagonal, whichever is longest.</item>
    /// <item>The tile has open ground next to it along its row (<see cref="BesideOnRow"/>), and neither of the two tiles has an
    /// allotment next to it.</item>
    /// <item>With a <paramref name="distance"/> of 3 or more, the tile is out of reach of <paramref name="from"/> and its
    /// neighbours.</item>
    /// <item>Of the tiles that qualify, the one nearest by route wins.</item>
    /// </list>
    /// <para>
    /// With <paramref name="northOf"/>, only tiles in a row above <paramref name="from"/> qualify, and of those equally near by
    /// route, the one in the nearest row wins.
    /// On a phone-sized page, such a tile is clear of a sheet open over the lower part of the map.
    /// It is also clear of the top bar, and of the treasure's hint under it, when the view lifts the character up for the sheet,
    /// which a tile <paramref name="distance"/> rows up may not be.
    /// </para>
    /// </summary>
    public IntVector2 OpenGroundNear(IntVector2 from, int distance, bool northOf = false) =>
        TilesAround(from, distance)
            .Where(tile => IsClearOpenGround(tile) && BesideOnRowOrNull(tile) != null && (!northOf || tile.Y < from.Y))
            .OrderBy(tile => RouteLength(from, tile))
            .ThenBy(tile => northOf ? from.Y - tile.Y : tile.Y).ThenBy(tile => tile.X)
            .First();

    /// <summary>
    /// Returns the row of the farthest tile straight north of <paramref name="from"/>, at most <paramref name="maxSteps"/> away, with
    /// every tile up to it walkable, so that a character walks there in a straight line.
    /// </summary>
    public int StraightRunNorth(IntVector2 from, int maxSteps)
    {
        int y = from.Y;
        while (from.Y - y < maxSteps && IsWalkable(new IntVector2(from.X, y - 1)))
            y--;
        return y;
    }

    /// <summary>
    /// Returns the open ground next to <paramref name="tile"/> along its row, west first, that has no allotment next to it.
    /// </summary>
    public IntVector2 BesideOnRow(IntVector2 tile) => BesideOnRowOrNull(tile) ?? throw new InvalidOperationException($"No open ground beside {tile}.");

    IntVector2? BesideOnRowOrNull(IntVector2 tile)
    {
        foreach (IntVector2 beside in new[] { new IntVector2(tile.X - 1, tile.Y), new IntVector2(tile.X + 1, tile.Y) })
        {
            if (IsClearOpenGround(beside))
                return beside;
        }
        return null;
    }

    /// <summary>
    /// Whether <paramref name="tile"/> is open ground with no allotment next to it, so that a character standing there isn't offered
    /// any allotment.
    /// </summary>
    bool IsClearOpenGround(IntVector2 tile) => IsOpenGround(tile) && Neighbours(tile).All(next => !Layout.IsWithinMap(next) || Layout.TryGetAllotmentAt(next) == null);

    /// <summary>
    /// Returns the tiles that a route from <paramref name="from"/> to <paramref name="to"/> goes over, both ends included.
    /// </summary>
    public IReadOnlyList<IntVector2> Route(IntVector2 from, IntVector2 to)
    {
        RouteSearchResult search = RouteFinder.Find(Layout, from, to);
        if (search.Outcome != RouteOutcome.Found)
            throw new InvalidOperationException($"Layout {Layout.Id} has no route from {from} to {to}: {search.Outcome}.");
        return search.Tiles;
    }

    /// <summary>
    /// Returns how many steps a route from <paramref name="from"/> to <paramref name="to"/> takes, or int.MaxValue if there is none.
    /// </summary>
    public int RouteLength(IntVector2 from, IntVector2 to)
    {
        RouteSearchResult search = RouteFinder.Find(Layout, from, to);
        return search.Outcome == RouteOutcome.Found ? search.Tiles.Count - 1 : int.MaxValue;
    }

    /// <summary>The tiles next to <paramref name="tile"/>, in <see cref="PositionRules.Neighbours"/> order.</summary>
    public static IEnumerable<IntVector2> Neighbours(IntVector2 tile) => PositionRules.Neighbours.Select(offset => tile + offset);

    /// <summary>
    /// Returns the tiles that are exactly <paramref name="distance"/> from <paramref name="center"/>, counted along the longer of a
    /// row and a column.
    /// </summary>
    IEnumerable<IntVector2> TilesAround(IntVector2 center, int distance)
    {
        for (int y = center.Y - distance; y <= center.Y + distance; y++)
        {
            for (int x = center.X - distance; x <= center.X + distance; x++)
            {
                IntVector2 tile = new IntVector2(x, y);
                if (Math.Max(Math.Abs(x - center.X), Math.Abs(y - center.Y)) == distance && Layout.IsWithinMap(tile))
                    yield return tile;
            }
        }
    }

    /// <summary>
    /// Returns the allotment that a character on <paramref name="tile"/> is offered: the one that the character stands on, or else the
    /// first one next to the tile, in <see cref="PositionRules.Neighbours"/> order.
    /// </summary>
    public AllotmentId? AllotmentInReach(IntVector2 tile)
    {
        AllotmentId under = Layout.TryGetAllotmentAt(tile);
        if (under != null)
            return under;
        foreach (IntVector2 next in Neighbours(tile))
        {
            if (Layout.IsWithinMap(next) && Layout.TryGetAllotmentAt(next) is AllotmentId nextId)
                return nextId;
        }
        return null;
    }
}

/// <summary>
/// One allotment of a layout, and the tiles that a test uses it from:
/// <list type="bullet">
/// <item><see cref="Stand"/>, a tile of the allotment next to open ground;</item>
/// <item><see cref="Beside"/>, that open ground, from which the allotment is offered;</item>
/// <item><see cref="FurtherOff"/>, open ground two tiles from <see cref="Stand"/>, in the same direction, and so out of reach of
/// <see cref="Stand"/>.</item>
/// </list>
/// </summary>
internal sealed class E2EAllotment
{
    E2EAllotment(E2EMap map, AllotmentId id, List<IntVector2> tiles, IntVector2 stand, IntVector2 beside, IntVector2 furtherOff)
    {
        Map        = map;
        Id         = id;
        Tiles      = tiles;
        Stand      = stand;
        Beside     = beside;
        FurtherOff = furtherOff;
    }

    public E2EMap            Map        { get; }
    public AllotmentId       Id         { get; }
    public IReadOnlyList<IntVector2> Tiles { get; }
    public IntVector2        Stand      { get; }
    public IntVector2        Beside     { get; }
    public IntVector2        FurtherOff { get; }

    /// <summary>The allotment's label, as the layout sheet writes it: "27" for the allotment the game shows as "Allotment 27".</summary>
    public string Label => Id.ToString();

    public int NumTiles => Tiles.Count;

    /// <summary>
    /// The tile where the map puts an owned allotment's sign: the leftmost tile of its lowest row (<c>world-map.js</c>).
    /// </summary>
    public IntVector2 SignTile => Tiles.OrderByDescending(tile => tile.Y).ThenBy(tile => tile.X).First();

    /// <summary>
    /// The middle of the allotment's tiles, in tile units.
    /// For a rectangular allotment, this is where the "My allotment" button pans the view to.
    /// </summary>
    public (double X, double Y) Middle => (Tiles.Average(tile => tile.X + 0.5), Tiles.Average(tile => tile.Y + 0.5));

    public bool Contains(IntVector2 tile) => Map.Layout.IsWithinMap(tile) && Map.Layout.TryGetAllotmentAt(tile) == Id;

    /// <summary>
    /// Returns the first tile of the allotment next to <paramref name="from"/>, in <see cref="PositionRules.Neighbours"/> order.
    /// The tests plant a second seed there.
    /// </summary>
    public IntVector2 FirstNeighbourOnIt(IntVector2 from) => E2EMap.Neighbours(from).First(Contains);

    /// <summary>
    /// Returns the allotment with the tiles to use it from, or null if it has no such tiles or fewer than two tiles in all.
    /// The tiles are a tile of the allotment whose neighbour along a row or a column is open ground that offers this allotment,
    /// with more open ground in line beyond that.
    /// Of the tiles that qualify, those whose open ground is nearest the spawn point by route win.
    /// </summary>
    public static E2EAllotment? TryCreate(E2EMap map, AllotmentId id)
    {
        List<IntVector2> tiles = map.Layout.GetAllotmentTiles(id);
        if (tiles.Count < 2)
            return null;

        E2EAllotment? best = null;
        int bestLength = int.MaxValue;
        foreach (IntVector2 stand in tiles)
        {
            foreach (IntVector2 offset in new[] { new IntVector2(0, 1), new IntVector2(1, 0), new IntVector2(-1, 0), new IntVector2(0, -1) })
            {
                IntVector2 beside     = stand + offset;
                IntVector2 furtherOff = stand + 2 * offset;
                if (!map.IsOpenGround(beside) || map.AllotmentInReach(beside) != id || !map.IsOpenGround(furtherOff))
                    continue;
                int length = map.RouteLength(map.Spawn, beside);
                if (length < bestLength)
                {
                    best       = new E2EAllotment(map, id, tiles, stand, beside, furtherOff);
                    bestLength = length;
                }
            }
        }
        return best;
    }

    public override string ToString() => $"allotment {Label}";
}

/// <summary>
/// The clearing art pack that the client draws with (<c>GameAssets/Clearing/manifest.json</c>).
/// A test that checks which sprite something is drawn with reads the pack's sprite ids from here.
/// </summary>
internal static class E2EArtPack
{
    /// <summary>Each sprite id in the pack, and its image file relative to the pack.</summary>
    static readonly Lazy<Dictionary<string, string>> _assets = new Lazy<Dictionary<string, string>>(() =>
    {
        DirectoryInfo projectRoot = TestBuild.FindProjectRoot() ?? throw new InvalidOperationException($"Found no checkout above {AppContext.BaseDirectory} to read the art pack from.");
        using System.Text.Json.JsonDocument manifest = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(projectRoot.FullName, "GameAssets", "Clearing", "manifest.json")));
        return manifest.RootElement.GetProperty("assets").EnumerateObject().ToDictionary(asset => asset.Name, asset => asset.Value.GetProperty("file").GetString()!);
    });

    /// <summary>Whether the art pack has the sprite <paramref name="id"/>.</summary>
    public static bool Has(string id) => _assets.Value.ContainsKey(id);

    /// <summary>The image files of all the sprites in the pack, relative to the pack. The client loads every one of them.</summary>
    public static IReadOnlyCollection<string> Files => _assets.Value.Values;

    /// <summary>
    /// Returns the sprite that a crop of <paramref name="art"/> is drawn with at <paramref name="stage"/>, as <c>cropSprite</c> in
    /// <c>world-map.js</c> picks it:
    /// <list type="bullet">
    /// <item>at the first stage, the crop's own sprout if the pack has one, and otherwise the sprout that every crop shares;</item>
    /// <item>at the later stages, the crop's growing sprite;</item>
    /// <item>when ripe, the crop's ripe sprite.</item>
    /// </list>
    /// Returns null if the pack doesn't have that sprite, in which case the crop is drawn with plain shapes.
    /// </summary>
    public static string? CropSprite(string art, int stage, bool ripe)
    {
        string id = ripe ? $"crop.{art}-ripe" : stage <= 0 ? (Has($"crop.{art}-sprout") ? $"crop.{art}-sprout" : "crop.sprout") : $"crop.{art}-growing";
        return Has(id) ? id : null;
    }
}

/// <summary>
/// The map renderer's own constants that tests check the map against: the zoom limits and the background's colour.
/// They are read from the renderer's source (<c>WebClient/wwwroot/js/world-map.js</c>) rather than restated.
/// </summary>
internal static class E2EMapRenderer
{
    static readonly Lazy<string> _source = new Lazy<string>(() =>
    {
        DirectoryInfo projectRoot = TestBuild.FindProjectRoot() ?? throw new InvalidOperationException($"Found no checkout above {AppContext.BaseDirectory} to read the map renderer from.");
        return File.ReadAllText(Path.Combine(projectRoot.FullName, "WebClient", "wwwroot", "js", "world-map.js"));
    });

    /// <summary>The farthest zoom, in CSS pixels per tile (<c>TILE_PX_FARTHEST</c>), the same on every map and view.</summary>
    public static double TilePxFarthest => double.Parse(Constant("TILE_PX_FARTHEST", @"\d+(\.\d+)?"), CultureInfo.InvariantCulture);

    /// <summary>The nearest zoom, in CSS pixels per tile (<c>TILE_PX_NEAREST</c>).</summary>
    public static double TilePxNearest => double.Parse(Constant("TILE_PX_NEAREST", @"\d+(\.\d+)?"), CultureInfo.InvariantCulture);

    /// <summary>The background drawn wherever the view reaches past the map's edges (<c>COLOR_OUTSIDE</c>), as red, green and blue.</summary>
    public static (int R, int G, int B) OutsideColour
    {
        get
        {
            string hex = Constant("COLOR_OUTSIDE", @"'#[0-9a-fA-F]{6}'").Trim('\'', '#');
            return (Convert.ToInt32(hex[..2], 16), Convert.ToInt32(hex[2..4], 16), Convert.ToInt32(hex[4..], 16));
        }
    }

    /// <summary>
    /// Returns the value of the top-level <c>const <paramref name="name"/> = ...;</c> in the renderer's source.
    /// The value must match <paramref name="valuePattern"/>.
    /// </summary>
    static string Constant(string name, string valuePattern)
    {
        Match match = Regex.Match(_source.Value, $@"^const {name} = ({valuePattern});", RegexOptions.Multiline);
        if (!match.Success)
            throw new InvalidOperationException($"world-map.js has no 'const {name} = <{valuePattern}>;' for the tests to read.");
        return match.Groups[1].Value;
    }
}
