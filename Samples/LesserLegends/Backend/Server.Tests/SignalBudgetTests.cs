using Game.Logic;
using Game.Server.Battle;
using NUnit.Framework;
using System;

namespace Game.Server.Tests
{
    /// <summary>How many signals a seat may send: a burst, then a steady rate, with pings, the pointer and the raised card apart.</summary>
    [TestFixture]
    public class SignalBudgetTests
    {
        static readonly DateTime Start = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);

        /// <summary>How many of <paramref name="count"/> signals sent at one moment the budget lets through.</summary>
        static int Spend(SignalBudget budget, int seat, BattleSignalKind kind, DateTime at, int count)
        {
            int passed = 0;
            for (int i = 0; i < count; i++)
            {
                if (budget.TrySpend(seat, kind, at))
                    passed++;
            }
            return passed;
        }

        [Test]
        public void Pings_PassABurst_ThenRefillAtTheirRate()
        {
            SignalBudget budget = new SignalBudget();
            int burst = (int)SignalBudget.Pings.Burst;
            Assert.That(Spend(budget, 0, BattleSignalKind.Here, Start, burst + 3), Is.EqualTo(burst));

            DateTime later = Start + TimeSpan.FromSeconds(2 / SignalBudget.Pings.PerSecond);
            Assert.That(Spend(budget, 0, BattleSignalKind.Attack, later, 5), Is.EqualTo(2), "two pings' worth of time refills two");

            DateTime muchLater = later + TimeSpan.FromHours(1);
            Assert.That(Spend(budget, 0, BattleSignalKind.Help, muchLater, burst + 3), Is.EqualTo(burst), "a long pause refills no more than the burst");
        }

        [Test]
        public void Seats_AndThePointer_HaveBudgetsOfTheirOwn()
        {
            SignalBudget budget = new SignalBudget();
            int burst = (int)SignalBudget.Pings.Burst;
            Spend(budget, 0, BattleSignalKind.Here, Start, burst);
            Assert.That(budget.TrySpend(0, BattleSignalKind.Here, Start), Is.False, "seat 0 spent its pings");
            Assert.That(budget.TrySpend(1, BattleSignalKind.Here, Start), Is.True, "seat 1 has its own");
            Assert.That(budget.TrySpend(0, BattleSignalKind.Pointer, Start), Is.True, "moving the mouse does not use up the pings");

            Spend(budget, 0, BattleSignalKind.Pointer, Start, (int)SignalBudget.Pointer.Burst);
            Assert.That(budget.TrySpend(0, BattleSignalKind.Pointer, Start), Is.False, "seat 0 spent its pointer");
            Assert.That(budget.TrySpend(0, BattleSignalKind.Card, Start), Is.True, "raising cards does not use up the pointer");
        }

        [Test]
        public void PointerAndCard_KeepUpWithTheClientsRate([Values(BattleSignalKind.Pointer, BattleSignalKind.Card)] BattleSignalKind kind)
        {
            // The client sends the pointer and the raised card at most five times a second each; run a minute of it.
            SignalBudget budget = new SignalBudget();
            for (int i = 0; i < 300; i++)
                Assert.That(budget.TrySpend(0, kind, Start + TimeSpan.FromMilliseconds(200 * i)), Is.True, $"send {i}");
        }

        [Test]
        public void ASeatOutsideTheBattle_SpendsNothing()
        {
            SignalBudget budget = new SignalBudget();
            Assert.That(budget.TrySpend(-1, BattleSignalKind.Here, Start), Is.False);
            Assert.That(budget.TrySpend(BattleSeats.Count, BattleSignalKind.Here, Start), Is.False);
        }
    }
}
