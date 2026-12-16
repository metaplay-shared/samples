using Game.Logic;
using Metaplay.Core;
using Metaplay.Core.Message;
using Metaplay.Core.Model;
using Metaplay.Server.MultiplayerEntity.InternalMessages;
using System.Collections.Generic;
using System.Linq;

namespace Game.Server.SeaChart
{
    /// <summary>The Sea Chart is set up with nothing: it fills from what players and battles report.</summary>
    [MetaSerializableDerived(201)]
    public class SeaChartSetupParams : IMultiplayerEntitySetupParams
    {
        public SeaChartSetupParams() { }
    }

    /// <summary>
    /// A player's account telling the chart what its ship shows now. Sent when it changes and never repeated: the
    /// chart drops the ship itself when the player's session leaves.
    /// </summary>
    [MetaMessage(MessageCodes.SeaChartShipReport, MessageDirection.ServerInternal)]
    public class InternalSeaChartShipReport : MetaMessage
    {
        public ChartShip Ship { get; private set; }

        InternalSeaChartShipReport() { }

        public InternalSeaChartShipReport(ChartShip ship)
        {
            Ship = ship;
        }
    }

    /// <summary>
    /// A battle telling the chart how it stands. It always carries the whole battle, party included, so a chart
    /// that has lost its state learns of the battle again from its next report.
    /// </summary>
    [MetaMessage(MessageCodes.SeaChartBattleReport, MessageDirection.ServerInternal)]
    public class InternalSeaChartBattleReport : MetaMessage
    {
        public ChartBattle Battle { get; private set; }

        InternalSeaChartBattleReport() { }

        public InternalSeaChartBattleReport(ChartBattle battle)
        {
            Battle = battle;
        }
    }

    /// <summary>
    /// The reports the chart's host has received and not yet applied. A newer report of the same ship or battle
    /// replaces the older one, so however many arrive between two flushes, each ship and battle is sent to the
    /// clients at most once per flush.
    /// </summary>
    public class SeaChartPending
    {
        readonly Dictionary<EntityId, ChartShip>   _ships   = new Dictionary<EntityId, ChartShip>();
        readonly HashSet<EntityId>                 _gone    = new HashSet<EntityId>();
        readonly Dictionary<EntityId, ChartBattle> _battles = new Dictionary<EntityId, ChartBattle>();

        public bool IsEmpty => _ships.Count == 0 && _gone.Count == 0 && _battles.Count == 0;

        public void ReportShip(ChartShip ship)
        {
            _gone.Remove(ship.PlayerId);
            _ships[ship.PlayerId] = ship;
        }

        public void ShipGone(EntityId playerId)
        {
            _ships.Remove(playerId);
            _gone.Add(playerId);
        }

        public void ReportBattle(ChartBattle battle)
        {
            _battles[battle.Id] = battle;
        }

        /// <summary>
        /// Take everything gathered as one action against the chart as it stands, or null if the reports say
        /// nothing the chart does not already show. A battle the chart knows gives only its progress.
        /// </summary>
        public SeaChartApplyChanges Take(SeaChartModel chart)
        {
            if (IsEmpty)
                return null;

            SeaChartApplyChanges changes = new SeaChartApplyChanges();

            foreach (EntityId gone in _gone)
            {
                if (chart.Ships.ContainsKey(gone))
                    changes.ShipsGone.Add(gone);
            }
            foreach (ChartShip ship in _ships.Values)
            {
                if (!chart.Ships.TryGetValue(ship.PlayerId, out ChartShip shown) || !shown.SameReport(ship))
                    changes.Ships.Add(ship);
            }
            foreach (ChartBattle battle in _battles.Values)
            {
                if (!chart.Battles.TryGetValue(battle.Id, out ChartBattle shown))
                    changes.NewBattles.Add(battle);
                else if (!shown.Progress.Same(battle.Progress))
                    changes.Progress.Add(new ChartBattleUpdate(battle.Id, battle.Progress));
            }

            _ships.Clear();
            _gone.Clear();
            _battles.Clear();
            return changes.IsEmpty() ? null : changes;
        }
    }

    /// <summary>
    /// The newest ship report of each player the chart's host has heard from and not yet forgotten, numbered in the
    /// order they arrived. The host puts a player's ship back from here when a session of the player arrives, so a
    /// ship removed by an earlier session's end that reached the host after the newer report comes back. It also holds
    /// which players' clients are away: their reports are kept, and shown again when the client is back.
    /// </summary>
    public class SeaChartLastShips
    {
        readonly Dictionary<EntityId, (ChartShip Ship, long Number)> _last = new Dictionary<EntityId, (ChartShip Ship, long Number)>();
        readonly HashSet<EntityId>                                   _away = new HashSet<EntityId>();
        long _lastNumber;

        /// <summary>Record whether the player's client is away. Returns whether that changed.</summary>
        public bool SetAway(EntityId playerId, bool away) => away ? _away.Add(playerId) : _away.Remove(playerId);

        /// <summary>The ship the chart shows for the player: their newest report, or null if none is kept or their client is away.</summary>
        public ChartShip ShownShipOf(EntityId playerId) => _away.Contains(playerId) ? null : ShipOf(playerId);

        public int Count => _last.Count;

        /// <summary>Keep the player's newest report. Returns its number.</summary>
        public long Record(ChartShip ship)
        {
            long number = ++_lastNumber;
            _last[ship.PlayerId] = (ship, number);
            return number;
        }

        /// <summary>The number of the player's newest report, or 0 if none is kept.</summary>
        public long NumberOf(EntityId playerId) => _last.TryGetValue(playerId, out (ChartShip Ship, long Number) last) ? last.Number : 0;

        /// <summary>The player's newest report, or null if none is kept.</summary>
        public ChartShip ShipOf(EntityId playerId) => _last.TryGetValue(playerId, out (ChartShip Ship, long Number) last) ? last.Ship : null;

        /// <summary>
        /// Forget the player's report if <paramref name="number"/> is still its newest. Returns false, and keeps the
        /// report, if a newer one has arrived since.
        /// </summary>
        public bool Forget(EntityId playerId, long number)
        {
            if (NumberOf(playerId) != number)
                return false;
            _last.Remove(playerId);
            return true;
        }
    }

    /// <summary>What a battle shows on the chart.</summary>
    public static class SeaChartReports
    {
        /// <summary>
        /// How the battle is going, or null while it has no island, which is until the muster ends. The boss is the
        /// enemy worth the most score.
        /// </summary>
        public static ChartBattleProgress? ProgressOf(BattleModel battle)
        {
            if (battle.Island == null)
                return null;

            int downMask = 0;
            if (!battle.IsEnded)
            {
                for (int seat = 0; seat < battle.Seats.Count && seat < battle.Figures.Count; seat++)
                {
                    if (!battle.HeroFigure(seat).Alive)
                        downMask |= 1 << seat;
                }
            }

            EnemyInfo boss = null;
            foreach (EnemyInfo enemy in battle.Content.Enemies.Values)
            {
                if (boss == null || enemy.Score > boss.Score)
                    boss = enemy;
            }
            bool bossOnIsland = !battle.IsEnded && boss != null && battle.Figures.Any(figure => !figure.IsHero && figure.Alive && figure.Enemy == boss.Id);

            int score = battle.IsEnded ? battle.Result.FinalScore : battle.Score;
            return new ChartBattleProgress
            {
                Round    = battle.Round,
                Score    = score,
                Kills    = battle.Kills,
                DownMask = downMask,
                Boss     = bossOnIsland,
                Tier     = battle.IsEnded ? battle.Result.Tier : battle.IslandInfo.TierFor(score),
                Ended    = battle.IsEnded,
                Outcome  = battle.IsEnded ? battle.Result.Outcome : BattleOutcome.None,
            };
        }

        /// <summary>
        /// The whole battle as the chart shows it, with the progress <see cref="ProgressOf"/> gave. A seat whose player never
        /// came, who declined the battle or missed the muster, is shown as the sidekick that plays it: no player, and the
        /// hero's name, so that player's ship gets no pennant from the battle.
        /// </summary>
        public static ChartBattle OfBattle(BattleModel battle, ChartBattleProgress progress)
        {
            ChartBattle shown = new ChartBattle { Id = battle.EntityId, Island = battle.Island, Progress = progress };
            foreach (BattleSeat seat in battle.Seats)
            {
                bool neverCame = seat.Kind == SeatKind.Human && !seat.HasArrived;
                shown.Party.Add(new ChartPartyMember
                {
                    PlayerId = neverCame ? EntityId.None : seat.PlayerId,
                    Name     = neverCame ? battle.Content.Heroes[seat.Hero].Name : seat.Name,
                    Hero     = seat.Hero,
                });
            }
            return shown;
        }
    }
}
