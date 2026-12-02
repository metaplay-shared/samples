using Metaplay.Core;
using Metaplay.Core.Config;
using Metaplay.Core.Model;
using Metaplay.Core.Player;
using System.Runtime.Serialization;

namespace Game.Logic
{
    /// <summary>
    /// Class for storing the state and updating the logic for a single player.
    /// <para>
    /// The persisted player state is the player's identity and the match they are in. The gameplay state is in the
    /// <see cref="MatchModel"/>.
    /// </para>
    /// </summary>
    [MetaSerializableDerived(1)]
    [SupportedSchemaVersions(1, 1)]
    public class PlayerModel : PlayerModelBase<PlayerModel, PlayerStatisticsCore>
    {
        public const int TicksPerSecond = 10;
        protected override int GetTicksPerSecond() => TicksPerSecond;

        // External services, not serialized or PrettyPrinted
        [IgnoreDataMember] public new SharedGameConfig       GameConfig => GetGameConfig<SharedGameConfig>();
        [IgnoreDataMember] public IPlayerModelServerListener ServerListener { get; set; } = EmptyPlayerModelServerListener.Instance;
        [IgnoreDataMember] public IPlayerModelClientListener ClientListener { get; set; } = EmptyPlayerModelClientListener.Instance;

        // Player profile
        [MetaMember(100)] public sealed override EntityId           PlayerId    { get; set; }
        [MetaMember(101), NoChecksum] public sealed override string PlayerName  { get; set; }
        [MetaMember(102)] public sealed override int                PlayerLevel { get; set; }

        // The match the player is in, persisted so that the player rejoins it in a later session. Only the PlayerActor
        // writes it. The client does not receive it and learns of the match from its entity association. Being queued
        // for a match lasts only for the session, so it is not stored.
        [MetaMember(110), ServerOnly] public EntityId CurrentMatch { get; set; } = EntityId.None;

        protected override void GameInitializeNewPlayerModel(MetaTime now, ISharedGameConfig gameConfig, EntityId playerId, string name)
        {
            PlayerId   = playerId;
            PlayerName = name;
        }

        protected override void GameTick(IChecksumContext checksumCtx)
        {
            // The player has no per-tick logic. The gameplay runs in the match entity.
        }
    }
}
