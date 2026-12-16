using Metaplay.Core;
using Metaplay.Core.Model;
using Metaplay.Core.MultiplayerEntity;
using System.Collections.Generic;
using System.Runtime.Serialization;

namespace Game.Logic
{
    /// <summary>Where a player's ship is on the Sea Chart.</summary>
    [MetaSerializable]
    public enum ShipState
    {
        /// <summary>Online and not looking for a battle: moored at the port.</summary>
        Port      = 0,
        /// <summary>Waiting in the co-op queue for a partner.</summary>
        Searching = 1,
        /// <summary>Seated in a battle.</summary>
        Battle    = 2,
    }

    /// <summary>One online player on the Sea Chart.</summary>
    [MetaSerializable]
    public class ChartShip
    {
        [MetaMember(1)] public EntityId   PlayerId     { get; set; }
        [MetaMember(2)] public string     Name         { get; set; }
        [MetaMember(3)] public HeroId     Hero         { get; set; }
        [MetaMember(4)] public int        Level        { get; set; }
        [MetaMember(5)] public ShipState  State        { get; set; }
        /// <summary>The battle the player is seated in while <see cref="State"/> is <see cref="ShipState.Battle"/>.</summary>
        [MetaMember(6)] public EntityId   Battle       { get; set; }
        /// <summary>When the queue stops waiting and forms the battle with the sidekick, while searching.</summary>
        [MetaMember(7)] public MetaTime   SearchEndsAt { get; set; }
        /// <summary>The tier of the player's last battle, flown as a pennant until <see cref="PennantUntil"/>. The chart sets it, not the player's report.</summary>
        [MetaMember(8)] public LegendTier Pennant      { get; set; }
        [MetaMember(9)] public MetaTime   PennantUntil { get; set; }
        /// <summary>The island the player waits at for a partner while searching, or null when the search asks for any island.</summary>
        [MetaMember(10)] public IslandId  SearchIsland { get; set; }
        /// <summary>How long the queue waits in all before it forms the battle with the sidekick, while searching.</summary>
        [MetaMember(11)] public MetaDuration SearchWait { get; set; }

        /// <summary>A copy that shares nothing with this ship, so the chart never holds an object an action carries.</summary>
        public ChartShip Copy() => (ChartShip)MemberwiseClone();

        /// <summary>Whether a report says the same as this ship. The pennant is the chart's own and is not compared.</summary>
        public bool SameReport(ChartShip other)
            => PlayerId == other.PlayerId && Name == other.Name && Hero == other.Hero && Level == other.Level
            && State == other.State && Battle == other.Battle && SearchEndsAt == other.SearchEndsAt && SearchIsland == other.SearchIsland
            && SearchWait == other.SearchWait;
    }

    /// <summary>One member of a battle's party, as the chart names them. It never changes during a battle.</summary>
    [MetaSerializable]
    public class ChartPartyMember
    {
        /// <summary>The player, or <see cref="EntityId.None"/> for the sidekick.</summary>
        [MetaMember(1)] public EntityId PlayerId { get; set; }
        [MetaMember(2)] public string   Name     { get; set; }
        [MetaMember(3)] public HeroId   Hero     { get; set; }
    }

    /// <summary>The part of a battle that changes while it runs. It is all a chart update carries for a known battle.</summary>
    [MetaSerializable]
    public struct ChartBattleProgress
    {
        [MetaMember(1)] public int        Round;
        [MetaMember(2)] public int        Score;
        [MetaMember(3)] public int        Kills;
        /// <summary>Bit <c>n</c> is set while the hero of party member <c>n</c> is down.</summary>
        [MetaMember(4)] public int        DownMask;
        /// <summary>The boss is on the island.</summary>
        [MetaMember(5)] public bool       Boss;
        /// <summary>The tier the score has reached so far, or the final tier once the battle has ended.</summary>
        [MetaMember(6)] public LegendTier Tier;
        [MetaMember(7)] public bool       Ended;
        /// <summary>How the battle ended, once it has; <see cref="BattleOutcome.None"/> while it runs.</summary>
        [MetaMember(8)] public BattleOutcome Outcome;

        /// <summary>The battle has ended and the party won it (<see cref="BattleOutcomes.IsWin"/>).</summary>
        public bool Won => Outcome.IsWin();

        public bool Same(ChartBattleProgress other)
            => Round == other.Round && Score == other.Score && Kills == other.Kills && DownMask == other.DownMask
            && Boss == other.Boss && Tier == other.Tier && Ended == other.Ended && Outcome == other.Outcome;
    }

    /// <summary>One battle on the Sea Chart: where it is, who fights it, and how it is going.</summary>
    [MetaSerializable]
    public class ChartBattle
    {
        [MetaMember(1)] public EntityId               Id        { get; set; }
        [MetaMember(2)] public IslandId               Island    { get; set; }
        [MetaMember(3)] public List<ChartPartyMember> Party     { get; set; } = new List<ChartPartyMember>();
        [MetaMember(4)] public ChartBattleProgress    Progress  { get; set; }
        /// <summary>When the chart last heard of a change to the battle, on the chart's clock.</summary>
        [MetaMember(5)] public MetaTime               HeardAt   { get; set; }
        /// <summary>When the chart heard the battle had ended, on the chart's clock.</summary>
        [MetaMember(6)] public MetaTime               EndedAt   { get; set; }

        /// <summary>A copy that shares nothing mutable with this battle. Party members never change, so they are shared.</summary>
        public ChartBattle Copy()
        {
            ChartBattle copy = (ChartBattle)MemberwiseClone();
            copy.Party = new List<ChartPartyMember>(Party);
            return copy;
        }
    }

    /// <summary>Client-side hook of the Sea Chart. The web client repaints from it.</summary>
    public interface ISeaChartModelClientListener
    {
        /// <summary>Ships or battles changed, by an update or by the chart's own clock.</summary>
        void OnChartChanged();
    }

    public class EmptySeaChartModelClientListener : ISeaChartModelClientListener
    {
        public static readonly EmptySeaChartModelClientListener Instance = new EmptySeaChartModelClientListener();

        public void OnChartChanged() { }
    }

    /// <summary>
    /// The Sea Chart: every online player as a ship and every running battle, for all clients to see. One chart
    /// serves the whole game, and every online client holds a copy of it.
    /// <para>
    /// The chart holds nothing of its own. Player accounts report their ships and battles report their
    /// progress to the chart's host, which gathers the reports and applies them a few seconds apart as one
    /// <see cref="SeaChartApplyChanges"/>. The model's clock removes what has run its course: a finished battle,
    /// a pennant, and a battle that stopped reporting.
    /// </para>
    /// </summary>
    [MetaSerializableDerived(11)]
    [SupportedSchemaVersions(1, 1)]
    public class SeaChartModel : MultiplayerModelBase<SeaChartModel>
    {
        /// <summary>How long a finished battle stays on the chart, so clients can show how it ended.</summary>
        public static readonly MetaDuration EndedBattleLinger = MetaDuration.FromSeconds(20);
        /// <summary>How long a ship flies the pennant of its last battle.</summary>
        public static readonly MetaDuration PennantDuration   = MetaDuration.FromMinutes(3);
        /// <summary>A battle the chart has not heard from for this long has stopped reporting, as when its host was lost, and is removed.</summary>
        public static readonly MetaDuration MaxBattleSilence  = MetaDuration.FromMinutes(30);

        [MetaMember(1)] public MetaDictionary<EntityId, ChartShip>   Ships   { get; private set; } = new MetaDictionary<EntityId, ChartShip>();
        [MetaMember(2)] public MetaDictionary<EntityId, ChartBattle> Battles { get; private set; } = new MetaDictionary<EntityId, ChartBattle>();

        [IgnoreDataMember] public ISeaChartModelClientListener ClientListener { get; set; } = EmptySeaChartModelClientListener.Instance;

        public override int TicksPerSecond => 1;

        public override void OnFastForwardTime(MetaDuration elapsedTime) { }

        public override string GetDisplayNameForDashboard() => "Sea Chart";

        /// <summary>
        /// The earliest time the clock removes something, or null when it must be found again. Derived from the
        /// members above, so it is not sent: a copy that lacks it finds the same time.
        /// </summary>
        [IgnoreDataMember] MetaTime? _nextRemovalAt;

        /// <summary>Something that sets a removal time changed. The next tick finds the earliest one again.</summary>
        public void OnRemovalTimesChanged() => _nextRemovalAt = null;

        static MetaTime RemovalAt(ChartBattle battle)
            => battle.Progress.Ended ? battle.EndedAt + EndedBattleLinger : battle.HeardAt + MaxBattleSilence;

        MetaTime? FindNextRemoval()
        {
            MetaTime? next = null;
            foreach (ChartBattle battle in Battles.Values)
            {
                MetaTime at = RemovalAt(battle);
                if (!next.HasValue || at < next.Value)
                    next = at;
            }
            foreach (ChartShip ship in Ships.Values)
            {
                if (ship.Pennant != LegendTier.None && (!next.HasValue || ship.PennantUntil < next.Value))
                    next = ship.PennantUntil;
            }
            return next;
        }

        /// <summary>
        /// Remove what has run its course. Every copy of the chart does this on the same tick, so it costs no message.
        /// A tick before the earliest removal time does nothing.
        /// </summary>
        public override void OnTick()
        {
            MetaTime now = CurrentTime;
            if (!_nextRemovalAt.HasValue)
                _nextRemovalAt = FindNextRemoval() ?? MetaTime.FromMillisecondsSinceEpoch(long.MaxValue);
            if (now < _nextRemovalAt.Value)
                return;

            List<EntityId> stale = null;
            foreach ((EntityId id, ChartBattle battle) in Battles)
            {
                if (now >= RemovalAt(battle))
                    (stale ??= new List<EntityId>()).Add(id);
            }
            if (stale != null)
            {
                foreach (EntityId id in stale)
                    Battles.Remove(id);
            }

            foreach (ChartShip ship in Ships.Values)
            {
                if (ship.Pennant != LegendTier.None && now >= ship.PennantUntil)
                    ship.Pennant = LegendTier.None;
            }

            _nextRemovalAt = null;
            ClientListener.OnChartChanged();
        }
    }
}
