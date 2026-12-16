using Game.Logic;
using Game.Server.Matchmaking;
using Metaplay.Core;
using NUnit.Framework;
using System.Collections.Generic;
using System.Linq;

namespace Game.Server.Tests
{
    /// <summary>
    /// The co-op queue: who is paired with whom, what a second ticket and a cancel do, when a lone player gets the
    /// sidekick, and when the queue next looks again.
    /// </summary>
    [TestFixture]
    public class MatchQueueTests
    {
        static readonly MetaTime     Start    = MetaTime.FromMillisecondsSinceEpoch(1_800_000_000_000);
        static readonly MetaDuration FillWait = MetaDuration.FromSeconds(20);

        static EntityId Player(int index) => EntityId.Create(EntityKindCore.Player, (ulong)index);

        static MatchmakingTicket Ticket(int player, MetaTime arrivedAt, string island = null, string lane = null)
            => new MatchmakingTicket(new BattleSeat { PlayerId = Player(player), IslandVote = island != null ? IslandId.FromString(island) : null }, arrivedAt, lane);

        /// <summary>Each battle formed at <paramref name="now"/>, as its players' numbers in seat order.</summary>
        static List<string> Form(MatchQueue queue, MetaTime now)
            => queue.TakeFormable(now, FillWait).Select(tickets => string.Join(" ", tickets.Select(ticket => ticket.PlayerId.Value))).ToList();

        [Test]
        public void TicketsArePaired_InArrivalOrder()
        {
            MatchQueue queue = new MatchQueue();
            for (int player = 1; player <= 5; player++)
                queue.Enqueue(Ticket(player, Start + MetaDuration.FromSeconds(player)));

            Assert.That(Form(queue, Start + MetaDuration.FromSeconds(5)), Is.EqualTo(new[] { "1 2", "3 4" }), "the two who waited longest are paired, the first in seat 0");
            Assert.That(queue.Count, Is.EqualTo(1), "the last waits on");
        }

        [Test]
        public void TicketsArePaired_OnlyWithinTheirLane_AndALoneTicketGetsTheSidekick_WhateverWaitsInOtherLanes()
        {
            MatchQueue queue = new MatchQueue();
            queue.Enqueue(Ticket(1, Start, lane: "a"));
            queue.Enqueue(Ticket(2, Start + MetaDuration.FromSeconds(1)));
            queue.Enqueue(Ticket(3, Start + MetaDuration.FromSeconds(2), lane: "b"));
            queue.Enqueue(Ticket(4, Start + MetaDuration.FromSeconds(3), lane: "a"));
            queue.Enqueue(Ticket(5, Start + MetaDuration.FromSeconds(4)));

            Assert.That(Form(queue, Start + MetaDuration.FromSeconds(4)), Is.EqualTo(new[] { "1 4", "2 5" }), "each lane pairs its own two, the first in seat 0");
            Assert.That(queue.NextWakeAt(FillWait), Is.EqualTo(Start + MetaDuration.FromSeconds(2) + FillWait));
            Assert.That(Form(queue, Start + MetaDuration.FromSeconds(2) + FillWait), Is.EqualTo(new[] { "3" }), "alone in its lane, it gets the sidekick");
        }

        [Test]
        public void TheQueueWakes_AtTheSoonestWaitEnd_WhateverOrderTheTicketsArrivedIn()
        {
            MatchQueue queue = new MatchQueue();
            queue.Enqueue(Ticket(1, Start + MetaDuration.FromMilliseconds(5), lane: "a"));
            queue.Enqueue(Ticket(2, Start + MetaDuration.FromMilliseconds(3), lane: "b"));

            Assert.That(queue.NextWakeAt(FillWait), Is.EqualTo(Start + MetaDuration.FromMilliseconds(3) + FillWait));
        }

        [Test]
        public void ARequestWithNoLane_AnEmptyOne_OrOneTooLong_WaitsInTheSharedLane()
        {
            Assert.That(MatchQueue.LaneOf(null, allowLanes: true), Is.Null);
            Assert.That(MatchQueue.LaneOf("", allowLanes: true), Is.Null);
            Assert.That(MatchQueue.LaneOf(new string('x', MatchQueue.MaxLaneLength + 1), allowLanes: true), Is.Null);
            Assert.That(MatchQueue.LaneOf("test-lane", allowLanes: true), Is.EqualTo("test-lane"));
        }

        [Test]
        public void ALane_IsIgnored_WhereTheServerDoesNotAllowLanes()
        {
            Assert.That(MatchQueue.LaneOf("test-lane", allowLanes: false), Is.Null, "a player cannot wait apart from the shared lane");
        }

        [Test]
        public void QueueingAgain_ReplacesThePlayersTicket()
        {
            MatchQueue queue = new MatchQueue();
            queue.Enqueue(Ticket(1, Start, "Old"));
            queue.Enqueue(Ticket(1, Start + MetaDuration.FromSeconds(5), "New"));

            Assert.That(queue.Count, Is.EqualTo(1), "a player has one ticket, and is not paired with themselves");
            Assert.That(Form(queue, Start + MetaDuration.FromSeconds(5)), Is.Empty);
            Assert.That(queue.NextWakeAt(FillWait), Is.EqualTo(Start + MetaDuration.FromSeconds(5) + FillWait), "the wait runs from the new ticket");

            queue.Enqueue(Ticket(2, Start + MetaDuration.FromSeconds(6)));
            List<List<MatchmakingTicket>> formed = queue.TakeFormable(Start + MetaDuration.FromSeconds(6), FillWait);
            Assert.That(formed[0][0].Seat.IslandVote, Is.EqualTo(IslandId.FromString("New")), "the battle is formed with the new ticket's seat");
        }

        [Test]
        public void ACancel_WinsOnlyWhileTheTicketWaits()
        {
            MatchQueue queue = new MatchQueue();
            MatchmakingTicket waiting = Ticket(1, Start);
            queue.Enqueue(waiting);

            Assert.That(queue.Take(Player(1)), Is.SameAs(waiting));
            Assert.That(queue.Count, Is.EqualTo(0));
            Assert.That(queue.Take(Player(1)), Is.Null, "a cancelled ticket is gone");

            queue.Enqueue(Ticket(1, Start));
            queue.Enqueue(Ticket(2, Start));
            Assert.That(Form(queue, Start), Has.Count.EqualTo(1));
            Assert.That(queue.Take(Player(1)), Is.Null, "a ticket taken to form a battle cannot be cancelled");
        }

        [Test]
        public void StartNow_TakesTheTicketOnlyWhileItWaits()
        {
            MatchQueue queue = new MatchQueue();
            MatchmakingTicket waiting = Ticket(1, Start);
            queue.Enqueue(waiting);
            queue.Enqueue(Ticket(2, Start + MetaDuration.FromSeconds(1), lane: "other"));

            Assert.That(queue.Take(Player(1)), Is.SameAs(waiting), "the actor forms the taken ticket's battle with the sidekick");
            Assert.That(queue.NextWakeAt(FillWait), Is.EqualTo(Start + MetaDuration.FromSeconds(1) + FillWait), "only the other ticket's wait is left");
        }

        [Test]
        public void ALoneTicket_GetsTheSidekick_OnlyOnceTheFillWaitHasPassed()
        {
            MatchQueue queue = new MatchQueue();
            queue.Enqueue(Ticket(1, Start));

            Assert.That(Form(queue, Start + FillWait - MetaDuration.FromMilliseconds(1)), Is.Empty);
            Assert.That(Form(queue, Start + FillWait), Is.EqualTo(new[] { "1" }));
            Assert.That(queue.Count, Is.EqualTo(0));
        }

        [Test]
        public void AnOddTicketLeftAfterPairing_GetsTheSidekickIfItsWaitHasPassed()
        {
            MatchQueue queue = new MatchQueue();
            queue.Enqueue(Ticket(1, Start));
            queue.Enqueue(Ticket(2, Start + MetaDuration.FromSeconds(1)));
            queue.Enqueue(Ticket(3, Start + MetaDuration.FromSeconds(2)));

            Assert.That(Form(queue, Start + FillWait + MetaDuration.FromSeconds(2)), Is.EqualTo(new[] { "1 2", "3" }));
        }

        [Test]
        public void TheQueueWakes_AtTheEndOfTheOldestTicketsWait()
        {
            MatchQueue queue = new MatchQueue();
            Assert.That(queue.NextWakeAt(FillWait), Is.Null, "an empty queue waits for nothing");

            queue.Enqueue(Ticket(1, Start));
            Assert.That(queue.NextWakeAt(FillWait), Is.EqualTo(Start + FillWait));

            queue.Take(Player(1));
            Assert.That(queue.NextWakeAt(FillWait), Is.Null);
        }
    }
}
