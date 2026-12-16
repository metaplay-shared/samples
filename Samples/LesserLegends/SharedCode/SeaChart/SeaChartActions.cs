using Metaplay.Core;
using Metaplay.Core.Model;
using System.Collections.Generic;

namespace Game.Logic
{
    /// <summary>A known battle's new progress.</summary>
    [MetaSerializable]
    public struct ChartBattleUpdate
    {
        [MetaMember(1)] public EntityId            Id;
        [MetaMember(2)] public ChartBattleProgress Progress;

        public ChartBattleUpdate(EntityId id, ChartBattleProgress progress)
        {
            Id       = id;
            Progress = progress;
        }
    }

    /// <summary>
    /// Everything that changed on the Sea Chart since the last update, in one action. The chart's host issues it,
    /// at most once per flush interval, and every client replays it. It carries only what changed: a ship that
    /// changed, a ship that left, a battle the chart has not seen (with its party), and for a known battle only
    /// its progress.
    /// </summary>
    [ModelAction(ActionCodes.SeaChartApplyChanges)]
    [ModelActionExecuteFlags(ModelActionExecuteFlags.LeaderSynchronized)]
    public class SeaChartApplyChanges : ModelAction<SeaChartModel>
    {
        /// <summary>Ships that are new or show something new. Their pennants are not sent: the chart keeps its own.</summary>
        public List<ChartShip>         Ships      { get; private set; } = new List<ChartShip>();
        public List<EntityId>          ShipsGone  { get; private set; } = new List<EntityId>();
        /// <summary>Battles the chart has not shown yet, with their party.</summary>
        public List<ChartBattle>       NewBattles { get; private set; } = new List<ChartBattle>();
        /// <summary>The new progress of battles the chart already shows.</summary>
        public List<ChartBattleUpdate> Progress   { get; private set; } = new List<ChartBattleUpdate>();

        public SeaChartApplyChanges() { }

        public bool IsEmpty() => Ships.Count == 0 && ShipsGone.Count == 0 && NewBattles.Count == 0 && Progress.Count == 0;

        public override MetaActionResult InvokeExecute(SeaChartModel chart, bool commit)
        {
            if (!commit)
                return MetaActionResult.Success;

            foreach (EntityId gone in ShipsGone)
                chart.Ships.Remove(gone);

            // The chart keeps copies: the host still holds this action after running it, to send it to the clients.
            foreach (ChartShip reported in Ships)
            {
                ChartShip ship = reported.Copy();
                // The pennant is the chart's own, so a report keeps the one the ship flies.
                if (chart.Ships.TryGetValue(ship.PlayerId, out ChartShip existing))
                {
                    ship.Pennant      = existing.Pennant;
                    ship.PennantUntil = existing.PennantUntil;
                }
                else
                {
                    ship.Pennant      = LegendTier.None;
                    ship.PennantUntil = MetaTime.Epoch;
                }
                chart.Ships[ship.PlayerId] = ship;
            }

            foreach (ChartBattle reported in NewBattles)
            {
                ChartBattle battle = reported.Copy();
                battle.HeardAt = chart.CurrentTime;
                battle.EndedAt = MetaTime.Epoch;
                chart.Battles[battle.Id] = battle;
                if (battle.Progress.Ended)
                    OnEnded(chart, battle);
            }

            foreach (ChartBattleUpdate update in Progress)
            {
                if (!chart.Battles.TryGetValue(update.Id, out ChartBattle battle))
                    continue;
                bool endsNow = update.Progress.Ended && !battle.Progress.Ended;
                battle.Progress = update.Progress;
                battle.HeardAt  = chart.CurrentTime;
                if (endsNow)
                    OnEnded(chart, battle);
            }

            chart.OnRemovalTimesChanged();
            chart.ClientListener.OnChartChanged();
            return MetaActionResult.Success;
        }

        /// <summary>A battle ended: start its linger, and raise its tier as a pennant on the ships of its party.</summary>
        static void OnEnded(SeaChartModel chart, ChartBattle battle)
        {
            battle.EndedAt = chart.CurrentTime;
            if (battle.Progress.Tier == LegendTier.None)
                return;
            foreach (ChartPartyMember member in battle.Party)
            {
                if (member.PlayerId.IsValid && chart.Ships.TryGetValue(member.PlayerId, out ChartShip ship))
                {
                    ship.Pennant      = battle.Progress.Tier;
                    ship.PennantUntil = chart.CurrentTime + SeaChartModel.PennantDuration;
                }
            }
        }
    }
}
