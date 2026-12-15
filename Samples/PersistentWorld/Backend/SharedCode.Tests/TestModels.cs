using Metaplay.Core;
using Metaplay.Core.Config;
using Metaplay.Core.InGameMail;
using Metaplay.Core.Localization;
using Metaplay.Core.Math;
using Metaplay.Core.Model;
using Metaplay.Core.MultiplayerEntity;
using Metaplay.Core.Player;
using Metaplay.Core.Rewards;
using Metaplay.Core.Serialization;
using NUnit.Framework;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;

namespace Game.Logic.Tests
{
    /// <summary>
    /// Helpers that create the players, worlds and configs for the shared code's tests.
    /// The models use the shipped game config, and are created, saved, restored and copied the same way as the server and the
    /// clients do it, so a test sees what the game would.
    /// The server's tests compile this in, and add the helpers that act as the player's actor (<c>TestModels.PlayerActor.cs</c>).
    /// </summary>
    static partial class TestModels
    {
        /// <summary>
        /// The path of the committed game config archive that the server boots from, relative to the test project's directory.
        /// </summary>
        public const string StaticGameConfigPath = "../Server/GameConfig/StaticGameConfig.mpa";

        public static readonly MetaTime    T0      = MetaTime.FromMillisecondsSinceEpoch(1_700_000_000_000);
        public static readonly EntityId    WorldId = EntityId.Create(EntityKindGame.World, 7);

        // The items and layouts that the tests use.
        // They are picked from the config by what the config makes them (a seed, a garment, ...) rather than by id, so the tests hold
        // whatever the sheets contain.
        // A helper that picks one throws, naming what it looked for, if the config has none.

        /// <summary>The coin (<see cref="SharedGameConfig.CoinType"/>).</summary>
        public static ItemTypeId Coin => Config.CoinType.Id;

        /// <summary>The seeds, meaning the item types that have a crop, in the config's order.</summary>
        public static List<ItemTypeId> SeedTypes => Config.Items.Keys.Where(Config.Crops.ContainsKey).ToList();

        /// <summary>The produce, meaning the item types that some crop gives, in the config's order.</summary>
        public static List<ItemTypeId> ProduceTypes => Config.Items.Keys.Where(item => Config.Crops.Values.Any(crop => crop.Produce.GetItem(Config).Id == item)).ToList();

        /// <summary>The garments, meaning the item types that have a clothing slot, in the config's order.</summary>
        public static List<ItemTypeId> GarmentTypes => Config.Items.Values.Where(item => item.ClothingSlot != null).Select(item => item.Id).ToList();

        /// <summary>The config's first seed.</summary>
        public static ItemTypeId Seed => Pick(SeedTypes, 0, "a seed");

        /// <summary>The config's second seed, which is different from <see cref="Seed"/>.</summary>
        public static ItemTypeId OtherSeed => Pick(SeedTypes, 1, "a second seed");

        /// <summary>Returns the produce that a harvest of the crop grown from <paramref name="seed"/> gives.</summary>
        public static ItemTypeId ProduceOf(ItemTypeId seed) => Config.Crops[seed].Produce.GetItem(Config).Id;

        /// <summary>The produce that the crop grown from <see cref="Seed"/> gives.</summary>
        public static ItemTypeId Produce => ProduceOf(Seed);

        /// <summary>The config's first garment.</summary>
        public static ItemTypeId Garment => Pick(GarmentTypes, 0, "a garment");

        /// <summary>
        /// Returns the clothing slot <paramref name="id"/>.
        /// Slot ids are permanent, like item type ids, so a test may name the slot it needs; this fails the test if the config doesn't
        /// have it.
        /// </summary>
        public static ClothingSlotId Slot(string id)
        {
            ClothingSlotId slot = ClothingSlotId.FromString(id);
            return Config.ClothingSlots.ContainsKey(slot) ? slot : throw new InvalidOperationException($"The game config has no '{id}' slot, which the test needs.");
        }

        /// <summary>The head slot, which has at least two garments in the config.</summary>
        public static ClothingSlotId HeadSlot => Slot("head");

        public static ClothingSlotId TopSlot => Slot("top");

        public static ClothingSlotId BottomSlot => Slot("bottom");

        public static ClothingSlotId FeetSlot => Slot("feet");

        /// <summary>Returns the slot that <paramref name="garment"/> is worn in, in <paramref name="config"/> or else <see cref="Config"/>.</summary>
        public static ClothingSlotId SlotOf(ItemTypeId garment, SharedGameConfig config = null)
        {
            config ??= Config;
            return config.Items[garment].ClothingSlot.GetItem(config).Id;
        }

        /// <summary>Returns the garments that are worn in <paramref name="slot"/>, in the config's order.</summary>
        public static List<ItemTypeId> GarmentsFor(ClothingSlotId slot) => Config.Items.Values.Where(item => item.ClothingSlot?.GetItem(Config).Id == slot).Select(item => item.Id).ToList();

        /// <summary>Returns the <paramref name="n"/>th garment (counting from 0) that is worn in <paramref name="slot"/>.</summary>
        public static ItemTypeId GarmentFor(ClothingSlotId slot, int n = 0) => Pick(GarmentsFor(slot), n, $"garment {n + 1} for the '{slot}' slot");

        /// <summary>The item that a player digs with (<see cref="GlobalConfig.ShovelItem"/>).</summary>
        public static ItemTypeId Shovel => Config.ShovelType.Id;

        /// <summary>Returns the label of the treasure hint of <paramref name="spot"/>, a treasure tile of a layout in <see cref="Config"/>.</summary>
        public static TreasureHintId HintOf(TreasureSpot spot) => spot.Label.GetItem(Config).Label;

        /// <summary>Produce that the merchant buys but doesn't sell.</summary>
        public static ItemTypeId SellableProduce => Pick(ProduceTypes.Where(item => Config.MerchantPrices[item].SellPrice != null && Config.MerchantPrices[item].BuyPrice == null).ToList(), 0, "produce the merchant buys and doesn't sell");

        /// <summary>A seed that the merchant sells.</summary>
        public static ItemTypeId BuyableSeed => Pick(SeedTypes.Where(item => Config.MerchantPrices[item].BuyPrice != null).ToList(), 0, "seed the merchant sells");

        /// <summary>Produce that the merchant buys and sells second-hand from its stock, meaning that the produce has a second-hand price.</summary>
        public static ItemTypeId SecondHandProduce => Pick(ProduceTypes.Where(item => Config.MerchantPrices[item].SecondHandPrice != null).ToList(), 0, "produce the merchant sells second-hand");

        static ItemTypeId Pick(List<ItemTypeId> candidates, int n, string what)
            => n < candidates.Count ? candidates[n] : throw new InvalidOperationException($"The game config has no {what}, which the test needs.");

        /// <summary>The map layout that the tests' worlds get unless a test asks for another: the config's first.</summary>
        public static MapLayoutId ShippedLayoutId => Config.MapLayouts.Keys.First();

        /// <summary>The map layout of <see cref="ShippedLayoutId"/>.</summary>
        public static MapLayoutInfo ShippedLayout => Config.MapLayouts[ShippedLayoutId];

        /// <summary>Returns the <paramref name="n"/>th allotment (counting from 0) of the shipped layout, in the layout's order.</summary>
        public static AllotmentId Allotment(int n) => Allotment(ShippedLayout, n);

        /// <summary>Returns the <paramref name="n"/>th allotment (counting from 0) of the world's layout, in the layout's order.</summary>
        public static AllotmentId Allotment(WorldModel world, int n) => Allotment(world.Layout, n);

        static AllotmentId Allotment(MapLayoutInfo layout, int n)
            => n < layout.AllotmentCount ? layout.AllotmentIds[n] : throw new InvalidOperationException($"Layout '{layout.Id}' has {layout.AllotmentCount} allotments; the test needs at least {n + 1}.");

        /// <summary>
        /// Returns a config like the shipped one, except that <paramref name="change"/> is made to a copy of its
        /// <see cref="GlobalConfig"/>.
        /// This is for tests of a rule at a limit other than the shipped one.
        /// </summary>
        public static SharedGameConfig ConfigWithGlobal(Action<GlobalConfig> change) => ConfigWith(change);

        /// <summary>
        /// Returns a config like the shipped one, with <paramref name="changeGlobal"/> made to a copy of its <see cref="GlobalConfig"/>.
        /// If any <paramref name="layouts"/> are given, they are the config's only map layouts.
        /// </summary>
        public static SharedGameConfig ConfigWith(Action<GlobalConfig> changeGlobal = null, params MapLayoutInfo[] layouts)
            => CopyOfConfig(changeGlobal, layouts.Length > 0 ? GameConfigLibrary<MapLayoutId, MapLayoutInfo>.CreateSolo(layouts.ToList()) : null, merchantPrices: null, props: null);

        /// <summary>Returns a config like the shipped one, with <paramref name="props"/> as its only props.</summary>
        public static SharedGameConfig ConfigWithProps(params PropInfo[] props)
            => CopyOfConfig(changeGlobal: null, layouts: null, merchantPrices: null, GameConfigLibrary<PropId, PropInfo>.CreateSolo(props.ToList()));

        /// <summary>
        /// Returns a config like the shipped one, with <paramref name="changeGlobal"/> made to a copy of its <see cref="GlobalConfig"/>,
        /// and with <paramref name="rows"/> in the merchant's prices.
        /// Each row replaces the shipped row for the same item type, or is added if there is none.
        /// The config isn't validated, so a test can give the merchant prices that the config build would refuse.
        /// </summary>
        public static SharedGameConfig ConfigWithMerchantPrices(Action<GlobalConfig> changeGlobal, params MerchantPriceInfo[] rows)
        {
            List<MerchantPriceInfo> prices = Config.MerchantPrices.Values.Where(price => !rows.Any(row => row.ConfigKey == price.ConfigKey)).Concat(rows).ToList();
            return CopyOfConfig(changeGlobal, layouts: null, GameConfigLibrary<ItemTypeId, MerchantPriceInfo>.CreateSolo(prices), props: null);
        }

        /// <summary>
        /// Returns a copy of the shipped config, with <paramref name="changeGlobal"/> made to a copy of its <see cref="GlobalConfig"/>, and
        /// with <paramref name="layouts"/>, <paramref name="merchantPrices"/> and <paramref name="props"/> in place of its own where they
        /// aren't null.
        /// The copy is set up as a loaded config is, so that its <c>MetaConfigId</c>s resolve against its own libraries.
        /// </summary>
        static SharedGameConfig CopyOfConfig(Action<GlobalConfig> changeGlobal, GameConfigLibrary<MapLayoutId, MapLayoutInfo> layouts, GameConfigLibrary<ItemTypeId, MerchantPriceInfo> merchantPrices, GameConfigLibrary<PropId, PropInfo> props)
        {
            SharedGameConfig config = new SharedGameConfig();
            foreach (GameConfigEntryInfo entry in GameConfigRepository.Instance.GetGameConfigTypeInfo(typeof(SharedGameConfig)).Entries.Values)
                entry.SetEntry(config, entry.GetEntry(Config));
            GlobalConfig global = (GlobalConfig)typeof(object).GetMethod("MemberwiseClone", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(Config.Global, null);
            changeGlobal?.Invoke(global);
            typeof(SharedGameConfig).GetProperty(nameof(SharedGameConfig.Global)).SetValue(config, global);
            if (layouts != null)
                typeof(SharedGameConfig).GetProperty(nameof(SharedGameConfig.MapLayouts)).SetValue(config, layouts);
            if (merchantPrices != null)
                typeof(SharedGameConfig).GetProperty(nameof(SharedGameConfig.MerchantPrices)).SetValue(config, merchantPrices);
            if (props != null)
                typeof(SharedGameConfig).GetProperty(nameof(SharedGameConfig.Props)).SetValue(config, props);
            config.OnConfigEntriesPopulated(importParams: null);
            return config;
        }

        /// <summary>
        /// Parses a map layout that is drawn as one string per row, with one character per tile.
        /// The characters are the sheet's tile codes (<c>.</c> grass, <c>#</c> obstacle, <c>S</c> the spawn point,
        /// <c>T</c> the merchant, ...), except that a lower-case letter is a tile of the allotment with that label
        /// (<c>a</c> stands for the sheet's <c>A:a</c>).
        /// </summary>
        public static MapLayoutInfo ParseMap(string id, params string[] rows)
        {
            List<IReadOnlyList<string>> cells = rows
                .Select(row => (IReadOnlyList<string>)row.Select(code => char.IsLower(code) ? MapTileCodes.AllotmentPrefix + code : code.ToString()).ToList())
                .ToList();
            return ParseCells(id, cells);
        }

        /// <summary>
        /// Returns a layout of the largest size, <see cref="MapLayoutParser.MaxMapSide"/> tiles a side, with as many allotments as a
        /// layout can have.
        /// Every tile is an allotment of its own, labelled from <c>1</c> in reading order, except for the spawn point in the top-left
        /// corner and the merchant beside it.
        /// So a world on this layout can have as many allotment owners, crops and ground stacks as any world can.
        /// </summary>
        public static MapLayoutInfo MostAllotmentsLayout(string id)
        {
            const int Side = MapLayoutParser.MaxMapSide;
            List<IReadOnlyList<string>> cells = new List<IReadOnlyList<string>>();
            int label = 0;
            for (int y = 0; y < Side; y++)
            {
                List<string> row = new List<string>(Side);
                for (int x = 0; x < Side; x++)
                {
                    if (x == 0 && y == 0)
                        row.Add(MapTileCodes.Spawn.ToString());
                    else if (x >= 1 && x <= MapLayoutInfo.MerchantSize && y < MapLayoutInfo.MerchantSize)
                        row.Add(MapTileCodes.Merchant.ToString());
                    else
                        row.Add(MapTileCodes.AllotmentPrefix + (++label).ToString(CultureInfo.InvariantCulture));
                }
                cells.Add(row);
            }
            return ParseCells(id, cells);
        }

        static MapLayoutInfo ParseCells(string id, List<IReadOnlyList<string>> cells)
        {
            List<string>  errors = new List<string>();
            MapLayoutInfo layout = MapLayoutParser.TryParse(MapLayoutId.FromString(id), cells, errors);
            if (errors.Count > 0)
                throw new InvalidOperationException($"Map '{id}' doesn't parse: {string.Join("; ", errors)}");
            return layout;
        }

        /// <summary>
        /// A small open map for the tests of walking and standing.
        /// Inside an edge of obstacles, it has:
        /// <list type="bullet">
        /// <item>the spawn point, with at least four tiles of grass in every direction;</item>
        /// <item>two allotments of three by two tiles to the north-west, with grass to their left;</item>
        /// <item>the merchant to the south-east, with grass all around it.</item>
        /// </list>
        /// </summary>
        public static readonly string[] OpenField =
        {
            "####################",
            "#..................#",
            "#.aaa..bbb.........#",
            "#.aaa..bbb.........#",
            "#..................#",
            "#..................#",
            "#.........S........#",
            "#..................#",
            "#..................#",
            "#..............TT..#",
            "#..............TT..#",
            "#..................#",
            "#..................#",
            "#..................#",
            "####################",
        };

        static SharedGameConfig _config;

        public static SharedGameConfig Config => _config ?? throw new InvalidOperationException("Call LoadConfigAsync first");

        public static async Task<SharedGameConfig> LoadConfigAsync()
        {
            if (_config == null)
            {
                ConfigArchive        staticArchive = await ConfigArchive.FromFileAsync(StaticGameConfigPath);
                ReadOnlyMemory<byte> sharedBytes   = staticArchive.GetEntryByName("Shared.mpa").Bytes;
                _config = (SharedGameConfig)GameConfigUtil.ImportSharedConfig(ConfigArchive.FromBytes(sharedBytes));
            }
            return _config;
        }

        /// <summary>The logic version that the tests' players and worlds run at: the newest that the game supports.</summary>
        public static int LatestLogicVersion => IntegrationRegistry.Get<IMetaplayCoreOptionsProvider>().Options.SupportedLogicVersions.MaxVersion;

        /// <summary>Creates a new player as the server does, with the starter kit.</summary>
        public static PlayerModel CreatePlayer(EntityId playerId, SharedGameConfig config = null)
        {
            PlayerModel player = PlayerModelUtil.CreateNewPlayerModel<PlayerModel>(T0, config ?? Config, playerId, name: playerId.ToString());
            player.LogicVersion = LatestLogicVersion;
            player.OnInitialLogin();
            return player;
        }

        /// <summary>
        /// Creates a player with nothing in its inventory or outfit, so that tests count only what they give the player.
        /// </summary>
        public static PlayerModel CreateEmptyPlayer(EntityId playerId, SharedGameConfig config = null)
        {
            PlayerModel player = CreatePlayer(playerId, config);
            foreach ((ItemTypeId type, int count) in new List<(ItemTypeId, int)>(ToList(player.Belongings.Inventory.Items)))
                player.Belongings.Inventory.Remove(type, count);
            player.Belongings.Outfit.Worn.Clear();
            return player;
        }

        static List<(ItemTypeId, int)> ToList(MetaDictionary<ItemTypeId, int> items)
        {
            List<(ItemTypeId, int)> list = new List<(ItemTypeId, int)>();
            foreach ((ItemTypeId type, int count) in items)
                list.Add((type, count));
            return list;
        }

        /// <summary>Serializes the player as the server saves it in the database.</summary>
        public static byte[] Save(PlayerModel player) => MetaSerialization.SerializeTagged(player, MetaSerializationFlags.Persisted, logicVersion: player.LogicVersion);

        /// <summary>
        /// Restores a player from <see cref="Save(PlayerModel)"/>, as the server does when the player's actor starts again.
        /// </summary>
        public static PlayerModel RestorePlayer(byte[] saved)
        {
            PlayerModel player = MetaSerialization.DeserializeTagged<PlayerModel>(saved, MetaSerializationFlags.Persisted, resolver: Config, logicVersion: LatestLogicVersion);
            player.SetGameConfig(Config);
            player.LogicVersion = LatestLogicVersion;
            return player;
        }

        /// <summary>Returns a copy of the player as its client receives it.</summary>
        public static PlayerModel ClientCopyOf(PlayerModel player)
        {
            PlayerModel copy = MetaSerialization.CloneTagged(player, MetaSerializationFlags.SendOverNetwork, logicVersion: player.LogicVersion, resolver: Config);
            copy.SetGameConfig(Config);
            copy.LogicVersion = player.LogicVersion;
            return copy;
        }

        /// <summary>
        /// Creates a world at <see cref="T0"/>, with the shipped config or <paramref name="config"/>, and with the shipped layout
        /// (<see cref="ShippedLayoutId"/>) or <paramref name="layoutId"/>.
        /// Its custody is in an epoch of <see cref="T0"/>, as the world's actor starts one when it takes up a new world.
        /// </summary>
        public static WorldModel CreateWorld(SharedGameConfig config = null, MapLayoutId layoutId = null)
        {
            // This is the server's copy, like the one that the world's actor works on.
            WorldModel world = new WorldModel { Name = "Fernhollow", LayoutId = layoutId ?? ShippedLayoutId, EntityId = WorldId, IsServerCopy = true };
            world.GameConfig   = config ?? Config;
            world.LogicVersion = LatestLogicVersion;
            ((IMultiplayerModel)world).ResetTime(T0);
            world.Custody.StartNewEpoch(T0);
            return world;
        }

        /// <summary>Serializes the world as the server saves it in the database.</summary>
        public static byte[] Save(WorldModel world) => MetaSerialization.SerializeTagged(world, MetaSerializationFlags.Persisted, logicVersion: null);

        /// <summary>
        /// Restores a world from <see cref="Save(WorldModel)"/>, with the shipped config or <paramref name="config"/>.
        /// Nobody is in the restored world, because characters aren't saved.
        /// Its custody is in the epoch that was saved; the world's actor starts a new one as it takes up the model
        /// (<see cref="WorldCustody.StartNewEpoch"/>), which a test that makes tokens after the restore does too.
        /// </summary>
        public static WorldModel RestoreWorld(byte[] saved, MetaTime now, SharedGameConfig config = null)
        {
            config ??= Config;
            WorldModel world = MetaSerialization.DeserializeTagged<WorldModel>(saved, MetaSerializationFlags.Persisted, resolver: config, logicVersion: null);
            world.GameConfig   = config;
            world.LogicVersion = LatestLogicVersion;
            ((IMultiplayerModel)world).ResetTime(now);
            return world;
        }

        /// <summary>
        /// Returns the action that checks the player's belongings in to <paramref name="world"/>, as the player's actor queues it once the
        /// world has given the player a place for a join: under a new custody token that the world makes for the join
        /// (<see cref="WorldCustody.NewToken"/>).
        /// </summary>
        public static PlayerCheckIn CheckInTo(WorldModel world, EntityId playerId, string worldName = null)
            => new PlayerCheckIn(worldName, world.Custody.NewToken(playerId, world.EntityId));

        /// <summary>
        /// Returns a copy of the world as a client in it receives it, with the shipped config or <paramref name="config"/>.
        /// The copy has none of the world's server-only state.
        /// </summary>
        public static WorldModel ClientCopyOf(WorldModel world, SharedGameConfig config = null)
        {
            config ??= Config;
            WorldModel copy = MetaSerialization.CloneTagged(world, MetaSerializationFlags.SendOverNetwork, logicVersion: null, resolver: config);
            copy.GameConfig   = config;
            copy.LogicVersion = world.LogicVersion;
            return copy;
        }

        /// <summary>
        /// Returns a copy of the world as the client of <paramref name="playerId"/> receives it.
        /// Like <see cref="ClientCopyOf(WorldModel, SharedGameConfig)"/>, the copy has none of the world's server-only state.
        /// On top of that, it has that player's member private state (<see cref="WorldModel.GetMemberPrivateState"/>), sent over the
        /// network and applied as the client applies it, if the world has one for the player.
        /// </summary>
        public static WorldModel OwnerCopyOf(WorldModel world, EntityId playerId)
        {
            WorldModel                        copy         = ClientCopyOf(world);
            MultiplayerMemberPrivateStateBase privateState = world.GetMemberPrivateState(playerId);
            if (privateState != null)
                MetaSerialization.CloneTagged(privateState, MetaSerializationFlags.SendOverNetwork, logicVersion: null, resolver: Config).ApplyToModel(copy);
            return copy;
        }

        /// <summary>Returns a copy of the action as the world sends it to its clients, without its <c>[ServerOnly]</c> members.</summary>
        public static WorldAction AsSent(WorldAction action) => MetaSerialization.CloneTagged(action, MetaSerializationFlags.SendOverNetwork, logicVersion: null, resolver: Config);

        /// <summary>Serializes the world's state as the checksums see it: the part that every client has and agrees on.</summary>
        public static byte[] Checksummed(WorldModel world) => MetaSerialization.SerializeTagged(world, MetaSerializationFlags.ComputeChecksum, logicVersion: null);

        /// <summary>Serializes the player's state as the checksums see it: the part that the client and the server agree on.</summary>
        public static byte[] Checksummed(PlayerModel player) => MetaSerialization.SerializeTagged(player, MetaSerializationFlags.ComputeChecksum, logicVersion: player.LogicVersion);

        /// <summary>
        /// Sets the property <paramref name="name"/> of <paramref name="target"/> through reflection, even if its setter is private.
        /// A test uses this to set up what the game's own code wouldn't, such as a config with map layouts of the test's own, or a move
        /// that names another player as its sender.
        /// A property of a base class is set through that class, because reflection sees a private setter only there.
        /// </summary>
        public static void SetMember(object target, string name, object value)
        {
            PropertyInfo property = target.GetType().GetProperty(name);
            property.DeclaringType.GetProperty(name).SetValue(target, value);
        }

        /// <summary>
        /// Runs a client action from <paramref name="issuer"/> on the server's copy, as the world's actor runs it:
        /// first the server fills in what it decides (<see cref="WorldClientAction.ValidateOnServer"/>), and then the action runs.
        /// </summary>
        public static MetaActionResult ExecuteFrom(WorldModel world, EntityId issuer, WorldClientAction action)
        {
            action.ValidateOnServer(world, issuer);
            return Execute(world, action);
        }

        /// <summary>Returns the player's belongings that the world has in custody, or null if it has none.</summary>
        public static BelongingsInCustody InCustodyOf(WorldModel world, EntityId playerId) => world.Custody.ByPlayer.GetValueOrDefault(playerId);

        /// <summary>
        /// Puts the player's belongings in the world's custody, with <paramref name="items"/> in the inventory, as an accepted check-in
        /// leaves them on the server's copy.
        /// The belongings in custody get a new custody token that the world makes, as it does for a join
        /// (<see cref="WorldCustody.NewToken"/>).
        /// This is for tests of what happens to belongings in custody; <see cref="CustodyTests"/> test the check-in itself.
        /// </summary>
        public static BelongingsInCustody PutInCustody(WorldModel world, EntityId playerId, params (ItemTypeId Type, int Count)[] items)
        {
            BelongingsInCustody inCustody = new BelongingsInCustody { Token = world.Custody.NewToken(playerId, world.EntityId) };
            foreach ((ItemTypeId type, int count) in items)
                inCustody.Belongings.Inventory.Add(type, count);
            world.Custody.ByPlayer[playerId] = inCustody;
            return inCustody;
        }

        /// <summary>Puts the player's character in the world, standing on <paramref name="tile"/>.</summary>
        public static WorldCharacter StandAt(WorldModel world, EntityId playerId, IntVector2 tile)
        {
            WorldCharacter character = new WorldCharacter(playerId, playerId.ToString(), CharacterRoute.StandingAt(tile, world.CurrentTime), Facing.South, new Outfit());
            world.Characters[playerId] = character;
            return character;
        }

        /// <summary>Returns the first tile of the allotment labelled <paramref name="label"/> in the world's layout.</summary>
        public static IntVector2 AllotmentTile(WorldModel world, string label) => AllotmentTile(world, AllotmentId.FromString(label));

        /// <summary>Returns the first tile of <paramref name="allotment"/> in the world's layout.</summary>
        public static IntVector2 AllotmentTile(WorldModel world, AllotmentId allotment) => world.Layout.GetAllotmentTiles(allotment)[0];

        /// <summary>
        /// Makes the player the owner of the allotment labelled <paramref name="label"/>, as a purchase does, but without the coins.
        /// The world records the owner, and if the world already has the player's belongings in custody, the allotment is added to them
        /// too.
        /// This is for tests of the rules that depend on ownership.
        /// </summary>
        public static void GiveAllotment(WorldModel world, EntityId playerId, string label) => GiveAllotment(world, playerId, AllotmentId.FromString(label));

        /// <summary>
        /// Makes the player the owner of <paramref name="allotment"/>, as <see cref="GiveAllotment(WorldModel, EntityId, string)"/> does.
        /// </summary>
        public static void GiveAllotment(WorldModel world, EntityId playerId, AllotmentId allotment)
        {
            world.AllotmentOwners[allotment] = new AllotmentOwnership(playerId, playerId.ToString(), world.CurrentTime);
            world.Custody.ByPlayer.GetValueOrDefault(playerId)?.Belongings.Allotments.Add(new OwnedAllotment(world.EntityId, allotment));
        }

        /// <summary>Returns a tile of open ground: the spawn point.</summary>
        public static IntVector2 OpenGroundTile(WorldModel world) => world.Layout.Spawn;

        /// <summary>
        /// Returns a walkable tile next to <paramref name="tile"/> that isn't on any allotment: the first such tile in
        /// <see cref="PositionRules.Neighbours"/> order.
        /// </summary>
        public static IntVector2 OpenGroundNextTo(WorldModel world, IntVector2 tile)
        {
            foreach (IntVector2 offset in PositionRules.Neighbours)
            {
                IntVector2 next = tile + offset;
                if (world.Layout.IsWalkable(next) && world.Layout.TryGetAllotmentAt(next) == null)
                    return next;
            }
            throw new InvalidOperationException($"Layout '{world.Layout.Id}' has no open ground next to {tile}.");
        }

        public static MetaActionResult Execute(PlayerModel player, PlayerActionBase action) => action.InvokeExecute(player, commit: true);

        public static MetaActionResult Execute(WorldModel world, WorldAction action) => action.InvokeExecute(world, commit: true);

        /// <summary>
        /// Returns a mail with a title, a text and the given items as its attachments (<see cref="RewardItems"/>), as an operator sends
        /// one from the LiveOps Dashboard.
        /// </summary>
        public static SimplePlayerMail MailWith(params (ItemTypeId Item, int Count)[] items)
        {
            List<MetaPlayerRewardBase> attachments = items.Select(item => (MetaPlayerRewardBase)new RewardItems(item.Item, item.Count)).ToList();
            return new SimplePlayerMail(LanguageId.FromString("en"), "A gift", "Something for your clearing.", attachments, MetaGuid.NewWithTime(DateTime.UtcNow));
        }

        /// <summary>
        /// Puts <paramref name="mail"/> in the player's inbox, as the server does when an operator sends it (<see cref="PlayerAddMail"/>),
        /// and claims its attachments, as the player does at home (<see cref="PlayerConsumeMail"/>), which adds its items at home.
        /// </summary>
        public static void DeliverAndClaim(PlayerModel player, SimplePlayerMail mail)
        {
            Assert.That(Execute(player, new PlayerAddMail(mail, player.CurrentTime)), Is.EqualTo(MetaActionResult.Success));
            Assert.That(Execute(player, new PlayerConsumeMail(mail.Id)), Is.EqualTo(MetaActionResult.Success));
        }

        /// <summary>
        /// Delivers <paramref name="checkIn"/> to the world, which handles it as the world's actor does, up to the save before the answer.
        /// The world decides by the check-in's custody token (<see cref="CustodyRules.DecideCheckIn"/>).
        /// If the check-in is new, the world accepts it (<see cref="CustodyRules.AcceptCheckIn"/>), and <paramref name="onAccepted"/> is called.
        /// Returns the world's answer.
        /// </summary>
        public static CheckInOutcome WorldReceives(WorldModel world, CheckIn checkIn, bool hasPlace, Action<CheckIn> onAccepted = null)
        {
            (CheckInOutcome outcome, bool isNew, _) = CustodyRules.DecideCheckIn(world, checkIn, hasPlace);
            if (isNew)
            {
                CustodyRules.AcceptCheckIn(world, checkIn);
                onAccepted?.Invoke(checkIn);
            }
            return outcome;
        }

        /// <summary>Sets the world's current time to <paramref name="at"/>.</summary>
        public static void SetTime(WorldModel world, MetaTime at) => ((IMultiplayerModel)world).ResetTime(at);

        /// <summary>
        /// Returns how many items of <paramref name="type"/> there are anywhere:
        /// in the player's inventory, outfit and pending check-in, and in the world's ground stacks, pending check-outs and the belongings
        /// that it has in custody.
        /// The player's mirror is only a copy of what the world has in custody, so it isn't counted.
        /// </summary>
        public static int CountEverywhere(ItemTypeId type, PlayerModel player, WorldModel world)
        {
            long count = player.Belongings.Inventory.Items.GetValueOrDefault(type);
            foreach (ItemTypeId worn in player.Belongings.Outfit.Worn.Values)
                count += worn == type ? 1 : 0;
            count += player.Custody.CheckIn?.Belongings.CountOf(type) ?? 0;
            foreach (GroundItem item in world.GroundItems.Values)
                count += item.Type == type ? item.Count : 0;
            foreach (CheckOut checkOut in world.CheckOuts)
                count += checkOut.Belongings.CountOf(type);
            foreach (BelongingsInCustody inCustody in world.Custody.ByPlayer.Values)
                count += inCustody.Belongings.CountOf(type);
            return (int)count;
        }

        /// <summary>
        /// Returns whether <paramref name="a"/> and <paramref name="b"/> are the same belongings, with their collections in the same order,
        /// by their checksums; for example, whether one is a copy of the other.
        /// </summary>
        public static bool SameBelongings(Belongings a, Belongings b)
        {
            if (a == null || b == null)
                return false;
            return ChecksumUtil.ComputeHashForMetaSerialized(a, MetaSerializationFlags.ComputeChecksum, LatestLogicVersion)
                == ChecksumUtil.ComputeHashForMetaSerialized(b, MetaSerializationFlags.ComputeChecksum, LatestLogicVersion);
        }

        /// <summary>Returns how long walking the whole of <paramref name="route"/> takes.</summary>
        public static MetaDuration RouteDuration(CharacterRoute route, WalkTiming timing)
        {
            long totalMs = 0;
            List<IntVector2> points = route.TurningPoints;
            for (int ndx = 0; ndx + 1 < points.Count; ndx++)
                totalMs += (long)CharacterMotion.LegSteps(points[ndx], points[ndx + 1]) * timing.StepMs(CharacterMotion.UnitStep(points[ndx], points[ndx + 1]));
            return MetaDuration.FromMilliseconds(totalMs);
        }
    }

    /// <summary>Queries on the player's and the world's models that only the tests need.</summary>
    static class ModelTestExtensions
    {
        /// <summary>
        /// Returns how many coins (<see cref="SharedGameConfig.CoinType"/>) the player has in its inventory at "home", i.e. in the
        /// player's model itself.
        /// </summary>
        public static int GetCoins(this PlayerModel player) => player.Belongings.Inventory.Items.GetValueOrDefault(player.GameConfig.CoinType.Id);

        /// <summary>Returns the allotments that the player owns in <paramref name="world"/>, in the order they were bought.</summary>
        public static List<AllotmentId> GetAllotmentsOwnedBy(this WorldModel world, EntityId playerId)
        {
            List<AllotmentId> owned = new List<AllotmentId>();
            foreach ((AllotmentId allotmentId, AllotmentOwnership ownership) in world.AllotmentOwners)
            {
                if (ownership.Owner == playerId)
                    owned.Add(allotmentId);
            }
            return owned;
        }

        /// <summary>
        /// Returns the "ground stacks" (stacks of items lying on the ground) on <paramref name="tile"/> that haven't expired at
        /// <paramref name="at"/>, in the order they were dropped.
        /// </summary>
        public static List<GroundItem> GetGroundItemsAt(this WorldModel world, IntVector2 tile, MetaTime at)
        {
            List<GroundItem> items = new List<GroundItem>();
            foreach (GroundItem item in world.GroundItems.Values)
            {
                if (item.Tile == tile && !GroundItemRules.HasExpired(world, item, at))
                    items.Add(item);
            }
            return items;
        }
    }

    static class WorldClientActionTestExtensions
    {
        /// <summary>
        /// Prepares the action as the server does when <paramref name="issuer"/> sends it: the server fills in what it decides
        /// (<see cref="WorldClientAction.ValidateOnServer"/>).
        /// Asserts that the server accepts the action, and returns it.
        /// </summary>
        public static TAction WithIssuer<TAction>(this TAction action, WorldModel world, EntityId issuer) where TAction : WorldClientAction
        {
            Assert.That(action.ValidateOnServer(world, issuer), Is.True);
            return action;
        }
    }
}
