using Metaplay.Core;
using Metaplay.Core.Math;
using Metaplay.Core.Model;
using Metaplay.Core.MultiplayerEntity;
using Metaplay.Core.Serialization;
using System;
using System.Collections.Generic;
using System.Runtime.Serialization;

namespace Game.Logic
{
    /// <summary>
    /// The shared state of one world: a persistent place that players join and leave.
    /// The server owns the model, and changes its shared state only through world actions (<see cref="WorldAction"/>), which every
    /// client in the world runs on its own copy.
    /// </summary>
    [MetaSerializableDerived(100)]
    [SupportedSchemaVersions(1, 1)]
    public class WorldModel : MultiplayerModelBase<WorldModel>
    {
        /// <summary>
        /// The world's name, as players see it.
        /// It is set when the world is created, and an operator can change it later from the LiveOps Dashboard (<see cref="WorldRename"/>).
        /// <para>
        /// There are copies of it elsewhere:
        /// <list type="bullet">
        /// <item>The world's database row has one, which the world list is read from. Every save of the world writes it.</item>
        /// <item>A player in the world has one in the player's custody and in the world to rejoin (<see cref="PlayerCustody.WorldName"/>,
        /// <see cref="WorldToRejoin.WorldName"/>), taken at the player's check-in.
        /// So a rename reaches those at the player's next check-in.</item>
        /// </list>
        /// Nothing is decided by the name: a world is always identified by its entity id.
        /// </para>
        /// </summary>
        [MetaMember(1)] public string Name { get; set; }

        /// <summary>
        /// The id of the world's map layout, which is set when the world is created and never changes.
        /// The layout itself is in the game config (<see cref="SharedGameConfig.MapLayouts"/>), and the model holds only its id.
        /// The layout is assumed always to be in the config (<see cref="Layout"/>), because the world's actor refuses to start a world
        /// whose layout isn't.
        /// </summary>
        [MetaMember(3)] public MapLayoutId LayoutId { get; set; }

        /// <summary>
        /// A player limit for this world only, in place of <see cref="GlobalConfig.MaxPlayersPerWorld"/>, or 0 to use that.
        /// Only the development-only create (<see cref="PlayerCreateWorld"/>) sets it, so that a full world can be tried out without
        /// filling one of the normal size.
        /// </summary>
        [MetaMember(4)] public int PlayerLimitOverride { get; set; }

        /// <summary>
        /// The characters of the players currently in the world, by player id.
        /// Only players with a session in the world are here, a lingering session included (shown as away).
        /// So this is sent to clients but never saved: a world restored from the database starts with nobody in it.
        /// </summary>
        [MetaMember(5), Transient] public MetaDictionary<EntityId, WorldCharacter> Characters { get; set; } = new MetaDictionary<EntityId, WorldCharacter>();

        /// <summary>
        /// The item stacks lying on the ground, by id.
        /// They are saved, so dropped items stay while nobody is in the world.
        /// <para>
        /// Stacks on open ground expire (<see cref="GroundItemRules.ExpiresAt"/>), and an occasional server action removes them
        /// (<see cref="WorldRemoveExpiredGroundItems"/>).
        /// So an expired stack may still be here for a moment; <see cref="GroundItemRules.HasExpired"/> says whether it counts for a pick-up;
        /// it still takes room on the ground until it is removed.
        /// </para>
        /// <para>
        /// A drop is refused once there are <see cref="GlobalConfig.MaxGroundItemsPerWorld"/> stacks.
        /// The serializer takes up to as many stacks as the largest map has tiles (<see cref="MapLayoutParser.MaxMapTiles"/>).
        /// </para>
        /// </summary>
        [MetaMember(6), MaxCollectionSize(MapLayoutParser.MaxMapTiles)] public MetaDictionary<int, GroundItem> GroundItems { get; private set; } = new MetaDictionary<int, GroundItem>();

        /// <summary>The id that the next ground stack gets. Ids are never reused in a world.</summary>
        [MetaMember(7)] public int NextGroundItemId { get; set; } = 1;

        /// <summary>
        /// The world's "check-outs" that their players haven't answered yet, oldest first.
        /// Each check-out gives a player's belongings in custody back home (<see cref="CustodyRules"/>).
        /// The world's actor saves before it delivers them, delivers each one until the player answers, and drops it on the answer,
        /// whatever the answer is.
        /// <para>
        /// This is server-only: it is saved, but never sent to clients, and left out of checksums.
        /// Clients run the same actions against an empty list, so actions may change it, but never read it to decide what happens to
        /// the visible state.
        /// </para>
        /// </summary>
        [MetaMember(8), ServerOnly] public List<CheckOut> CheckOuts { get; private set; } = new List<CheckOut>();

        /// <summary>
        /// True only on the server's copy of the world.
        /// The world's actor sets it when it takes up the model; it is saved, but never sent to clients.
        /// <para>
        /// Actions do the server-only parts of their work only where this is set: they queue check-outs into <see cref="CheckOuts"/>,
        /// and record the treasure's secrets.
        /// A client's copy has only its own player's belongings in custody (<see cref="WorldCustody.ByPlayer"/>).
        /// This flag decides only server-only state, so every copy still agrees on everything visible.
        /// </para>
        /// </summary>
        [MetaMember(10), ServerOnly] public bool IsServerCopy { get; set; }

        /// <summary>
        /// Who owns each allotment that has an owner, by the allotment's label.
        /// This is the world's side of the ownership record; the player's side is the allotments in the player's belongings
        /// (<see cref="Belongings.Allotments"/>).
        /// It is saved, and sent to clients, which draw it on the map and apply the rules that depend on it, such as who may pick up
        /// items from an allotment.
        /// <para>
        /// An allotment gets or loses its owner only when a player buys it (<see cref="WorldBuyAllotment"/>), or when its owner sells it
        /// (<see cref="WorldSellAllotment"/>).
        /// Admission relies on the owners, because they always get in (<see cref="CanAdmit"/>).
        /// </para>
        /// <para>
        /// Every label here is one that the layout has, because allotments are never removed from a layout.
        /// The labels compare case-sensitively.
        /// There is at most one entry per allotment, so there are never more entries than a map has tiles
        /// (<see cref="MapLayoutParser.MaxMapTiles"/>).
        /// </para>
        /// </summary>
        [MetaMember(11), MaxCollectionSize(MapLayoutParser.MaxMapTiles)] public MetaDictionary<AllotmentId, AllotmentOwnership> AllotmentOwners { get; private set; } = new MetaDictionary<AllotmentId, AllotmentOwnership>();

        /// <summary>
        /// The crops growing on the world's allotments, by tile, only on owned allotments.
        /// They are saved, and sent to clients, which draw them.
        /// A crop is added when its owner plants it (<see cref="WorldPlantSeed"/>), and removed when its owner harvests it
        /// (<see cref="WorldHarvestCrop"/>) or sells the allotment (<see cref="WorldSellAllotment"/>).
        /// How far a crop has grown is worked out from the time (<see cref="Crop.StageAt"/>), so growing changes nothing in the
        /// model.
        /// There is at most one crop per tile, so there are never more crops than a map has tiles
        /// (<see cref="MapLayoutParser.MaxMapTiles"/>).
        /// </summary>
        [MetaMember(12), MaxCollectionSize(MapLayoutParser.MaxMapTiles)] public MetaDictionary<IntVector2, Crop> Crops { get; private set; } = new MetaDictionary<IntVector2, Crop>();

        /// <summary>
        /// The world's recent chat (<see cref="WorldChat"/>).
        /// It is sent to clients, so a player arriving sees the last few messages, and it is checksummed like the rest of the shared
        /// state.
        /// Like <see cref="Characters"/>, it is never saved.
        /// </summary>
        [MetaMember(20), Transient] public WorldChat Chat { get; private set; } = new WorldChat();

        /// <summary>
        /// The trades between players that are under way here (<see cref="TradeRules"/>).
        /// They are sent to clients, but never saved (<see cref="WorldTrades.ById"/>): every client in the world has the trades in
        /// progress, but only the two traders' clients show a trade.
        /// A trade commits in one action, so no trade is ever half done.
        /// </summary>
        [MetaMember(30)] public WorldTrades Trades { get; private set; } = new WorldTrades();

        /// <summary>
        /// The treasure waiting to be found, if any, as clients see it (<see cref="WorldTreasure"/>): its hint's label and the part of
        /// the world it is in, and nothing more.
        /// It is saved, and sent to clients.
        /// </summary>
        [MetaMember(60)] public WorldTreasure Treasure { get; private set; } = new WorldTreasure();

        /// <summary>
        /// Where the treasure is, what it holds, and when the next one is buried (<see cref="TreasureSecrets"/>).
        /// This is server-only: it is saved, but never sent to clients, and left out of checksums.
        /// Actions record into it only on the server's copy, and only the server reads it: the world's actor, and a dig as it reaches
        /// the server (<see cref="WorldDig.AugmentOnServer"/>).
        /// </summary>
        [MetaMember(61), ServerOnly] public TreasureSecrets TreasureSecrets { get; private set; } = new TreasureSecrets();

        /// <summary>
        /// What the merchant here has in stock to sell second-hand, which players sold to the merchant (<see cref="MerchantStock"/>).
        /// It is saved, sent to clients and checksummed: every client in the world sees the same stock, and only world actions change
        /// it.
        /// </summary>
        [MetaMember(70)] public MerchantStock MerchantStock { get; private set; } = new MerchantStock();

        /// <summary>
        /// The players' belongings that the world has in custody while the players are in it (<see cref="CustodyRules"/>).
        /// They come in with the player's check-in, which the world accepts as the player joins, and go back home in the world's
        /// check-out as the player leaves.
        /// <para>
        /// This is server-only: it is saved, but never sent to clients as part of the model, and left out of checksums.
        /// Each owner's client gets its own entry as member private state (<see cref="GetMemberPrivateState"/>), and the per-member
        /// actions that follow keep it up to date; no other client has it.
        /// </para>
        /// </summary>
        [MetaMember(80), ServerOnly] public WorldCustody Custody { get; private set; } = new WorldCustody();

        /// <summary>
        /// Returns the member's private state, for the member's client to start from: its own belongings in custody, or null, which sends
        /// the member nothing, if this world has none of the member's belongings in custody.
        /// A member whose session subscribes before the world accepts its check-in gets its belongings in custody with the per-member
        /// action that follows the check-in (<see cref="WorldSetOwnBelongingsInCustody"/>), before its character arrives.
        /// </summary>
        public override MultiplayerMemberPrivateStateBase GetMemberPrivateState(EntityId memberId)
            => Custody.ByPlayer.TryGetValue(memberId, out BelongingsInCustody inCustody) ? new WorldMemberPrivateState(memberId, MetaSerialization.CloneTagged(inCustody, MetaSerializationFlags.IncludeAll, LogicVersion, GameConfig)) : null;

        [IgnoreDataMember] public SharedGameConfig SharedConfig => (SharedGameConfig)GameConfig;

        /// <summary>
        /// The client's listener for what actions do beyond changing the model's state, such as the client's own move being refused.
        /// </summary>
        [IgnoreDataMember] public IWorldModelClientListener ClientListener { get; set; } = EmptyWorldModelClientListener.Instance;

        /// <summary>
        /// The server's listener for what actions do that the world's actor reacts to, such as a treasure being found.
        /// The world's actor sets itself as the listener of the server's copy; every other copy has the empty listener.
        /// </summary>
        [IgnoreDataMember] public IWorldModelServerListener ServerListener { get; set; } = EmptyWorldModelServerListener.Instance;

        /// <summary>
        /// The runtime data that the SDK carries from one copy of the model to the next, the client listener included.
        /// </summary>
        public override IModelRuntimeData<WorldModel> GetRuntimeData() => new WorldModelRuntimeData(this);

        /// <summary>
        /// The world's layout, from the config.
        /// A world's layout is always in the config, because the world's actor checks it when it starts and refuses a world whose
        /// layout isn't. So this throws only on a copy of the model that no actor checked.
        /// </summary>
        [IgnoreDataMember] public MapLayoutInfo Layout
            => LayoutId != null && SharedConfig.MapLayouts.TryGetValue(LayoutId, out MapLayoutInfo layout)
                ? layout
                : throw new KeyNotFoundException($"World '{Name}' has layout '{LayoutId}', which is not in the game config");

        /// <summary>
        /// Returns the most players that the world holds at once: its own limit (<see cref="PlayerLimitOverride"/>), or the configured
        /// one.
        /// </summary>
        public int GetPlayerLimit() => PlayerLimitOverride > 0 ? PlayerLimitOverride : SharedConfig.Global.MaxPlayersPerWorld;

        /// <summary>Returns whether the player owns an allotment here.</summary>
        public bool OwnsAllotment(EntityId playerId) => CountAllotmentsOwnedBy(playerId) > 0;

        /// <summary>
        /// Returns who owns the allotment, or <see cref="EntityId.None"/> if nobody does.
        /// The rules that depend on ownership, such as who may pick up items from an allotment
        /// (<see cref="GroundItemRules.IsAllowedToPickUp"/>), ask here.
        /// </summary>
        public EntityId TryGetAllotmentOwner(AllotmentId allotmentId)
            => allotmentId != null && AllotmentOwners.TryGetValue(allotmentId, out AllotmentOwnership ownership) ? ownership.Owner : EntityId.None;

        /// <summary>
        /// Returns who owns the allotment that <paramref name="tile"/> is part of, or <see cref="EntityId.None"/> if the tile is on
        /// open ground.
        /// Open ground is any tile that isn't part of an owned allotment, so a vacant allotment counts as open ground too.
        /// </summary>
        public EntityId TryGetOwnerOfAllotmentAt(IntVector2 tile) => TryGetAllotmentOwner(Layout.TryGetAllotmentAt(tile));

        /// <summary>Returns how many allotments <paramref name="playerId"/> owns here.</summary>
        public int CountAllotmentsOwnedBy(EntityId playerId)
        {
            int count = 0;
            foreach (AllotmentOwnership ownership in AllotmentOwners.Values)
            {
                if (ownership.Owner == playerId)
                    count++;
            }
            return count;
        }

        /// <summary>
        /// Puts a new stack on the ground, with the next id, and returns it.
        /// The caller must have checked the tile and the room on the ground.
        /// </summary>
        public GroundItem AddGroundItem(ItemTypeId type, int count, IntVector2 tile, EntityId droppedBy, MetaTime droppedAt)
        {
            GroundItem item = new GroundItem(NextGroundItemId++, type, count, tile, droppedBy, droppedAt);
            GroundItems.Add(item.Id, item);
            return item;
        }

        public int GetNumVacantAllotments() => Layout.AllotmentCount - AllotmentOwners.Count;

        /// <summary>Returns how many of the players present are visitors, who own no allotment here.</summary>
        public int GetNumVisitorsPresent()
        {
            int numVisitors = 0;
            foreach (EntityId playerId in Characters.Keys)
            {
                if (!OwnsAllotment(playerId))
                    numVisitors++;
            }
            return numVisitors;
        }

        /// <summary>
        /// Returns how many "visitors", the players who own no allotment here, the world holds at once: the player limit minus the
        /// allotments that have an owner, but never less than zero.
        /// <para>
        /// This is the world's capacity rule.
        /// "Owners", the players who own an allotment here, always get in (<see cref="CanAdmit"/>), so room is kept for every allotment
        /// that has an owner, whether the owner is online or not.
        /// The visitors share the rest of the room.
        /// </para>
        /// <para>
        /// The visitor room is the player limit minus the allotments that have an owner, rather than minus all allotments.
        /// So an allotment changing hands never pushes anyone over a limit, and a world with a lot of vacant allotments lets in more of
        /// the visitors who might buy them.
        /// For example, with a player limit of 20 and 8 allotments of which 3 are owned, 17 visitors can be in the world at once.
        /// </para>
        /// </summary>
        public int GetVisitorRoom() => GetVisitorRoom(GetPlayerLimit(), AllotmentOwners.Count);

        /// <summary>
        /// Returns the visitor room of a world with <paramref name="playerLimit"/> and <paramref name="numOwnedAllotments"/>, by the same
        /// rule as <see cref="GetVisitorRoom()"/>.
        /// The world list uses this with the values in a world's database row.
        /// </summary>
        public static int GetVisitorRoom(int playerLimit, int numOwnedAllotments) => Math.Max(0, playerLimit - numOwnedAllotments);

        /// <summary>
        /// Returns whether a player may have a place in the world.
        /// Owners always may; a visitor may if the visitor room isn't full (<see cref="GetVisitorRoom()"/>).
        /// <para>
        /// <paramref name="occupants"/> are the players who already have a place: those in the world, and those with a place reserved for
        /// a session on its way (<c>WorldAdmissions.IterateOccupants</c>).
        /// Each player counts once, however many places it has, and the joining player's own places don't count against it.
        /// So a player coming back while a reservation from its earlier join is still here is never refused because of it: for
        /// example, its session ended while its join waited for the world's answer, and its next session joins again before the
        /// reservation runs out.
        /// </para>
        /// </summary>
        public bool CanAdmit(EntityId playerId, IEnumerable<EntityId> occupants)
        {
            if (OwnsAllotment(playerId))
                return true;

            HashSet<EntityId> otherVisitors = new HashSet<EntityId>();
            foreach (EntityId occupant in occupants)
            {
                if (occupant != playerId && !OwnsAllotment(occupant))
                    otherVisitors.Add(occupant);
            }

            return otherVisitors.Count < GetVisitorRoom();
        }

        /// <summary>Returns how long a character's steps take, from the configured walking speed.</summary>
        public WalkTiming GetWalkTiming() => WalkTiming.FromSpeed(SharedConfig.Global.WalkingSpeed);

        /// <summary>
        /// Returns where the character is at <paramref name="at"/>: its position, its facing, and whether it is walking.
        /// </summary>
        public CharacterPose GetPose(WorldCharacter character, MetaTime at) => CharacterMotion.PoseAt(character, GetWalkTiming(), at);

        // A character's position is derived from its route and the time, so movement needs no ticks.
        // The world ticks so that its model time (CurrentTime), which actions stamp routes with, closely follows real time on the
        // server: at ten ticks a second, a move's start is within 100 ms of when the server ran it.
        // Clients get the ticks with each action, and otherwise once per send interval (the server's WorldActor.TickRate), and
        // they draw the world at a time of their own (WorldDrawingTime).
        // The only thing that changes on a tick is trades: two traders walking out of reach of each other is noticed at a tick
        // (TradeRules.OnTick), and the ticks fall at the same model times on every copy.
        public override int TicksPerSecond => 10;
        public override void OnTick() => TradeRules.OnTick(this);
        public override void OnFastForwardTime(MetaDuration elapsedTime) { }
    }
}
