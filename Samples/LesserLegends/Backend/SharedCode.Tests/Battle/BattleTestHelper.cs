using Metaplay.Core;
using System.Collections.Generic;

namespace Game.Logic.Tests
{
    /// <summary>
    /// Helpers to run a <see cref="BattleModel"/> without a server: seat it the way the host does, submit
    /// intents through the same check-then-publish path, and play seats with the sidekick policy.
    /// </summary>
    public static class BattleTestHelper
    {
        public static readonly HeroId Thessa = HeroId.FromString("thessa");
        public static readonly HeroId Evadne = HeroId.FromString("evadne");

        public static BattleSeat Seat(SharedGameConfig config, HeroId hero, SeatKind kind, int level = 1, int index = 0)
        {
            return new BattleSeat
            {
                PlayerId    = kind == SeatKind.Human ? EntityId.Create(EntityKindCore.Player, (ulong)(index + 1)) : EntityId.None,
                Name        = kind == SeatKind.Human ? $"Player{index + 1}" : "Sidekick",
                Kind        = kind,
                Hero        = hero,
                Level       = level,
                Deck        = config.StartingDeck(hero),
            };
        }

        /// <summary>
        /// A battle in muster, with Thessa in seat 0 and Evadne in seat 1, and no deadlines unless timings are given.
        /// No player has arrived yet: <see cref="Arrive"/> brings one to the table.
        /// </summary>
        public static BattleModel Create(SharedGameConfig config, SeatKind seat0 = SeatKind.Human, SeatKind seat1 = SeatKind.Human, int level = 1, BattleTimings timings = default)
        {
            BattleModel battle = new BattleModel { GameConfig = config };
            List<BattleSeat> seats = new List<BattleSeat>
            {
                Seat(config, Thessa, seat0, level, 0),
                Seat(config, Evadne, seat1, level, 1),
            };
            BattleRules.Setup(battle, seats, timings);
            return battle;
        }

        /// <summary>A battle past muster on the given island, in the party turn of round 1.</summary>
        public static BattleModel CreateStarted(SharedGameConfig config, string island = "agora", ulong seed = 1, int level = 1,
                                                SeatKind seat1 = SeatKind.Human, BattleTimings timings = default)
        {
            BattleModel battle = Create(config, SeatKind.Human, seat1, level, timings);
            foreach (BattleSeat seat in battle.Seats)
                seat.IslandVote = IslandId.FromString(island);
            for (int seat = 0; seat < BattleSeats.Count; seat++)
            {
                if (battle.Seats[seat].Kind == SeatKind.Human)
                    Arrive(battle, seat, seed);
            }
            return battle;
        }

        /// <summary>
        /// A started battle of two sidekicks, each with the Deeds a hero of its level holds by default, as the host seats
        /// a CPU partner. Nobody arrives at such a battle, so it starts the way the muster deadline would start it.
        /// Islands are by vote when <paramref name="island"/> is given, otherwise drawn from the seed.
        /// </summary>
        public static BattleModel CreateSidekicks(SharedGameConfig config, ulong seed, int level = 1, string island = null)
        {
            BattleModel battle = Create(config, SeatKind.Sidekick, SeatKind.Sidekick, level);
            foreach (BattleSeat seat in battle.Seats)
            {
                seat.Deeds = config.DefaultDeeds(seat.Hero, level);
                if (island != null)
                    seat.IslandVote = IslandId.FromString(island);
            }
            BattleRules.StartBattle(battle, RandomPCG.CreateFromSeed(seed));
            return battle;
        }

        /// <summary>The host noting that a seat's player connected, which closes the muster once every human seat has.</summary>
        public static void Arrive(BattleModel battle, int seat, ulong seed = 1)
        {
            BattleSetPresence action = new BattleSetPresence(seat, isConnected: true, seed);
            if (action.Check(battle) != BattleRefusal.None)
                throw new System.InvalidOperationException($"Seat {seat} cannot arrive: {action.Check(battle)}");
            action.InvokeExecute(battle, commit: true);
        }

        /// <summary>Submit an intent the way the host does: check it, and publish it only if the check passes.</summary>
        public static BattleRefusal Submit(BattleModel battle, int seat, BattleIntent intent, ulong seed = 1)
        {
            BattleSeatAction action  = new BattleSeatAction(seat, seed, intent, requestId: 0);
            BattleRefusal    refusal = action.Check(battle);
            if (refusal == BattleRefusal.None)
                action.InvokeExecute(battle, commit: true);
            return refusal;
        }

        /// <summary>
        /// Let the sidekick policy play every seat until the battle ends or stops asking it for anything.
        /// Returns the number of intents submitted. <paramref name="afterIntent"/> is called after each one.
        /// </summary>
        public static int PlayOut(BattleModel battle, ulong seed, int maxIntents = 5000, System.Action<BattleModel> afterIntent = null)
        {
            RandomPCG rng       = RandomPCG.CreateFromSeed(seed);
            int       submitted = 0;
            while (!battle.IsEnded && submitted < maxIntents)
            {
                bool any = false;
                for (int seat = 0; seat < BattleSeats.Count && !battle.IsEnded; seat++)
                {
                    BattleIntent intent = Sidekick.Choose(battle, seat);
                    if (intent == null)
                        continue;
                    BattleRefusal refusal = Submit(battle, seat, intent, rng.NextULong());
                    if (refusal != BattleRefusal.None)
                        throw new System.InvalidOperationException($"The sidekick's {intent.GetType().Name} for seat {seat} was refused: {refusal}");
                    submitted++;
                    any = true;
                    afterIntent?.Invoke(battle);
                }
                if (!any)
                    break;
            }
            return submitted;
        }
    }

    /// <summary>Collects the events a battle emits, in order.</summary>
    public class RecordingBattleListener : IBattleModelClientListener
    {
        public List<BattleEvent> Events { get; } = new List<BattleEvent>();
        public int ActionsExecuted { get; private set; }

        public void OnBattleEvent(BattleEvent ev) => Events.Add(ev);
        public void OnActionExecuted() => ActionsExecuted++;
    }
}
