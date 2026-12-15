using Metaplay.Core;
using Metaplay.Core.Config;
using Metaplay.Core.Model;
using Metaplay.Core.Player;
using System.Collections.Generic;
using System.Runtime.Serialization;

namespace Game.Logic
{
    /// <summary>
    /// The player's own state.
    /// It is kept in sync between the client and the server, saved in the database, and changed through actions: the client's
    /// <see cref="PlayerAction"/>s and the server's <see cref="PlayerSynchronizedServerAction"/>s.
    /// Everything here belongs to the player and stays with them from world to world. State that belongs to a world, such as its map,
    /// its crops and the items on its ground, is in the world's model (<see cref="WorldModel"/>) instead.
    /// </summary>
    [MetaSerializableDerived(1)]
    [SupportedSchemaVersions(1, 1)]
    public class PlayerModel : PlayerModelBase<PlayerModel, PlayerStatisticsCore>
    {
        public const int TicksPerSecond = 10;
        protected override int GetTicksPerSecond() => TicksPerSecond;

        // External services, not serialized or PrettyPrinted.
        [IgnoreDataMember] public new SharedGameConfig       GameConfig => GetGameConfig<SharedGameConfig>();
        [IgnoreDataMember] public IPlayerModelServerListener ServerListener { get; set; } = EmptyPlayerModelServerListener.Instance;
        [IgnoreDataMember] public IPlayerModelClientListener ClientListener { get; set; } = EmptyPlayerModelClientListener.Instance;

        // Player profile.
        [MetaMember(100)] public sealed override EntityId           PlayerId    { get; set; }
        [MetaMember(101), NoChecksum] public sealed override string PlayerName  { get; set; }
        [MetaMember(102)] public sealed override int                PlayerLevel { get; set; }

        /// <summary>
        /// Whether the server's environment has development features enabled.
        /// The server sets this at the start of each session.
        /// <para>
        /// This is for the client, and is valid only during a session; server code asks the runtime options directly instead.
        /// </para>
        /// </summary>
        [MetaMember(104), Transient] public bool DevelopmentFeaturesEnabled { get; set; }

        /// <summary>
        /// Whether the player is allowed to run <see cref="DevelopmentOnlyActionAttribute">development-only</see> actions.
        /// True if the environment has development features globally enabled or this player is marked as a developer.
        /// The client uses this to decide whether to show or hide development-only tools.
        /// <para>
        /// Like <see cref="DevelopmentFeaturesEnabled"/>, this is only for the client and only valid during a session.
        /// </para>
        /// </summary>
        public bool CanRunDevelopmentActions => DevelopmentFeaturesEnabled || IsDeveloper;

        /// <summary>
        /// This contains the player's belongings that are at "home", i.e. stored in the PlayerModel itself.
        /// <para>
        /// When no world has the player's belongings in custody, this is all of them.
        /// Note that this isn't yet the case right after the player leaves a world: the world gives the belongings back a moment later.
        /// </para>
        /// <para>
        /// When the player is in a world, the belongings are moved to that world's "custody",
        /// and this becomes empty. Then, this remains empty until the player exits the world
        /// and the belongings are moved back here, with one exception: if the player gains
        /// items etc. from outside the world (e.g. claimed from an in-game mail that an admin sent via the LiveOps Dashboard),
        /// they're added here, waiting for the player to come back.
        /// </para>
        /// </summary>
        [MetaMember(106)] public Belongings Belongings { get; private set; } = new Belongings();

        /// <summary>
        /// The world that the player should automatically rejoin on the next session, if any.
        /// This is for when the previous session ended while the player was still in the world.
        /// The rejoin is driven by the client (server simply sees it as a join).
        /// <para>
        /// This is unset when the player explicitly leaves the world.
        /// This is also unset when the player starts joining any world;
        /// this includes the rejoin attempt, meaning that failed rejoins are not automatically retried.
        /// </para>
        /// </summary>
        [MetaMember(108)] public WorldToRejoin WorldToRejoin { get; set; }

        /// <summary>
        /// The player's side of custody: which world, if any, has the player's belongings in custody right now.
        /// <see cref="CustodyRules"/> explains how custody works as a whole.
        /// <para>
        /// When the player goes into a world and the player's belongings move there, this records:
        /// <list type="bullet">
        /// <item>which world has them in custody, and the token that identifies this particular stay, which the world made for the
        /// join;</item>
        /// <item>the check-in sent to the world, until the world has answered it;</item>
        /// <item>a copy of what the world has in custody ("the mirror"), updated after each world save that changed it.</item>
        /// </list>
        /// When the belongings come back home, all of this is cleared.
        /// </para>
        /// <para>
        /// The <see cref="PlayerCustody.BelongingsMirror"/> mirror is for display and targeting: segments, offers, LiveOps targeting, the dashboard and analytics.
        /// Game rules never use it, because it lags behind the world's own copy, which is the real one.
        /// Its only other use is as a last resort: if the custodian world no longer exists, an operator's release gives the mirror back.
        /// </para>
        /// <para>
        /// The client runs the actions that change this too, so it is checksummed and only synchronized server actions change it.
        /// </para>
        /// </summary>
        [MetaMember(191)] public PlayerCustody Custody { get; private set; } = new PlayerCustody();

        /// <summary>
        /// Takes all of the belongings out of home, leaving a fresh, empty set, when they are checked in to a world
        /// (<see cref="PlayerCheckIn"/>).
        /// Returns the belongings taken.
        /// </summary>
        public Belongings TakeBelongings()
        {
            Belongings taken = Belongings;
            Belongings = new Belongings();
            return taken;
        }

        /// <summary>
        /// Returns how many items of <paramref name="type"/> the player has anywhere: at home (in the inventory and worn), and in the
        /// mirror of what a world has in custody.
        /// This is for segments and the dashboard (<see cref="PlayerPropertyItemCount"/>).
        /// Game rules never use it, because the mirror lags behind the world's own copy.
        /// </summary>
        public long CountAnywhere(ItemTypeId type) => Belongings.CountOf(type) + (Custody.BelongingsMirror?.CountOf(type) ?? 0);

        protected override void GameInitializeNewPlayerModel(MetaTime now, ISharedGameConfig gameConfig, EntityId playerId, string name)
        {
            PlayerId   = playerId;
            PlayerName = name;
            GrantStarterKit((SharedGameConfig)gameConfig);
        }

        /// <summary>
        /// Gives a new player the starter kit (<see cref="SharedGameConfig.StarterKit"/>).
        /// For each row marked <see cref="StarterKitItem.Wear"/>, one of its items is worn.
        /// </summary>
        void GrantStarterKit(SharedGameConfig config)
        {
            foreach ((ItemTypeId type, StarterKitItem kitItem) in config.StarterKit)
            {
                Belongings.Inventory.Add(type, kitItem.Count);

                if (kitItem.Wear)
                {
                    ItemInfo item = kitItem.Item.GetItem(config);
                    ClothingSlotId slot = item.ClothingSlot.GetItem(config).Id;
                    // The garment has just been added, and no other row of the kit is worn in its slot
                    // (ClothingRules.ValidateStarterKit), so nothing stops it being worn.
                    Belongings.Wear(slot, type);
                }
            }
        }

        protected override void GameTick(IChecksumContext checksumCtx)
        {
        }

        protected override void GameFastForwardTime(MetaDuration elapsedTime)
        {
        }
    }
}
