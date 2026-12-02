using Game.Logic;
using Game.Server.Player;
using Metaplay.Core;
using NUnit.Framework;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Game.Server.Tests
{
    /// <summary>
    /// The matchmaker's rules (<see cref="MatchmakingPolicy"/>, <see cref="MatchmakingQueue"/>): when a match forms,
    /// when the matchmaker looks again, and who gets the seats.
    /// </summary>
    [TestFixture]
    public class MatchmakingPolicyTests
    {
        static readonly MetaTime     Start    = MetaTime.FromMillisecondsSinceEpoch(1_000_000);
        static readonly MetaDuration FillWait = MetaDuration.FromSeconds(10);

        static MetaTime After(double seconds) => Start + MetaDuration.FromMilliseconds((long)(seconds * 1000));

        static EntityId NewPlayer() => EntityId.CreateRandom(EntityKindCore.Player);

        /// <summary>A queue of <paramref name="count"/> players who joined one second apart, the first at <see cref="Start"/>.</summary>
        static MatchmakingQueue Queue(int count)
        {
            MatchmakingQueue queue = new MatchmakingQueue();
            for (int n = 0; n < count; n++)
                queue.TryEnqueue(new MatchmakingTicket(new MatchSeat(NewPlayer(), $"Player {n + 1}"), After(n)));
            return queue;
        }

        static MetaTime? ComputeFormTime(MatchmakingQueue queue, MetaTime? earliestFormTime = null) =>
            MatchmakingPolicy.ComputeFormTime(queue.Tickets, FillWait, earliestFormTime ?? MetaTime.Epoch);

        [Test]
        public void AnEmptyQueueWaitsForAPlayer()
        {
            Assert.That(ComputeFormTime(Queue(0)), Is.Null);
        }

        [Test]
        public void AFullTableFormsAtOnce()
        {
            Assert.That(ComputeFormTime(Queue(MatchModel.NationsPerMatch)), Is.LessThanOrEqualTo(After(3)));
        }

        [Test]
        public void FewerPlayersFormOnceTheLongestWaitingHasWaitedTheFillWait()
        {
            MatchmakingQueue queue = Queue(2);

            // The second player joined a second later, and the wait still counts from the first.
            Assert.That(ComputeFormTime(queue), Is.EqualTo(After(10)));
        }

        [Test]
        public void APlayerLeftBehindByAFormationKeepsTheirOwnWait()
        {
            MatchmakingQueue queue = Queue(MatchModel.NationsPerMatch + 1);
            EntityId last = queue.Tickets[^1].PlayerId;
            foreach (MatchmakingTicket ticket in queue.Tickets.Take(MatchModel.NationsPerMatch).ToList())
                queue.Remove(ticket.PlayerId);

            Assert.That(queue.Tickets.Single().PlayerId, Is.EqualTo(last));
            Assert.That(ComputeFormTime(queue), Is.EqualTo(After(MatchModel.NationsPerMatch + 10)));
        }

        [Test]
        public void NothingFormsBeforeTheRetryPauseIsOver()
        {
            MatchmakingQueue queue = Queue(MatchModel.NationsPerMatch);

            Assert.That(ComputeFormTime(queue, earliestFormTime: After(21)), Is.EqualTo(After(21)));
        }

        [Test]
        public void AZeroFillWaitFormsAMatchForALonePlayerAtOnce()
        {
            Assert.That(MatchmakingPolicy.ComputeFormTime(Queue(1).Tickets, MetaDuration.Zero, MetaTime.Epoch), Is.LessThanOrEqualTo(Start));
        }

        [Test]
        public void ALonePlayerGetsAFullTableOfCpuNations()
        {
            MatchmakingQueue queue = Queue(1);

            MatchSeat[] seats = MatchmakingPolicy.PickSeats(queue.Tickets, mustSeat: null, MatchSeat.CreateCpuId);

            Assert.That(seats, Has.Length.EqualTo(MatchModel.NationsPerMatch));
            Assert.That(seats[0].PlayerId, Is.EqualTo(queue.Tickets[0].PlayerId));
            Assert.That(seats[0].IsCpu, Is.False);
            Assert.That(seats.Skip(1).Select(seat => seat.Name), Is.EqualTo(new[] { "CPU 1", "CPU 2", "CPU 3" }));
            Assert.That(seats.Skip(1).All(seat => seat.IsCpu), Is.True);
            Assert.DoesNotThrow(() => MatchSeat.Validate(seats), "the match accepts the seats");
        }

        [Test]
        public void StartNowAlwaysSeatsTheRequesterEvenFromTheBackOfALongQueue()
        {
            MatchmakingQueue queue = Queue(MatchModel.NationsPerMatch + 1);
            EntityId requester = queue.Tickets[^1].PlayerId;

            MatchSeat[] seats = MatchmakingPolicy.PickSeats(queue.Tickets, mustSeat: requester, MatchSeat.CreateCpuId);

            Assert.That(seats.Select(seat => seat.PlayerId), Does.Contain(requester));
            Assert.That(seats.Any(seat => seat.IsCpu), Is.False);
            Assert.That(seats, Has.Length.EqualTo(MatchModel.NationsPerMatch));
        }

        [Test]
        public void StartNowFromAPlayerWhoIsNotQueuedFormsNothing()
        {
            MatchSeat[] seats = MatchmakingPolicy.PickSeats(Queue(2).Tickets, mustSeat: NewPlayer(), MatchSeat.CreateCpuId);

            Assert.That(seats, Is.Empty);
        }

        [Test]
        public void AFormationWithoutARequesterSeatsTheQueueInOrder()
        {
            MatchmakingQueue queue = Queue(MatchModel.NationsPerMatch + 2);

            MatchSeat[] seats = MatchmakingPolicy.PickSeats(queue.Tickets, mustSeat: null, MatchSeat.CreateCpuId);

            Assert.That(seats.Select(seat => seat.PlayerId), Is.EqualTo(queue.Tickets.Take(MatchModel.NationsPerMatch).Select(ticket => ticket.PlayerId)));
        }

        [Test]
        public void APlayerWhoIsAlreadyQueuedKeepsTheirPlace()
        {
            MatchmakingQueue queue = Queue(2);
            MatchmakingTicket first = queue.Tickets[0];

            bool wasAdded = queue.TryEnqueue(new MatchmakingTicket(first.Seat, After(30)));

            Assert.That(wasAdded, Is.False);
            Assert.That(queue.Tickets[0].EnqueuedAt, Is.EqualTo(first.EnqueuedAt));
            Assert.That(queue.Tickets.Count, Is.EqualTo(2));
        }

        [Test]
        public void RequeuedPlayersGoToTheFrontOfTheQueueWithTheirFirstTimes()
        {
            MatchmakingQueue queue = Queue(3);
            List<MatchmakingTicket> formed = queue.Tickets.Take(2).ToList();
            EntityId later = queue.Tickets[2].PlayerId;
            foreach (MatchmakingTicket ticket in formed)
                queue.Remove(ticket.PlayerId);

            queue.RequeueAtFront(formed);

            Assert.That(queue.Tickets.Select(ticket => ticket.PlayerId), Is.EqualTo(new[] { formed[0].PlayerId, formed[1].PlayerId, later }));
            Assert.That(queue.Tickets[0].EnqueuedAt, Is.EqualTo(Start));
            Assert.That(ComputeFormTime(queue), Is.LessThanOrEqualTo(After(10)), "they have already waited");
        }

        [Test]
        public void TheShippedFillWaitIsTenSeconds()
        {
            MatchmakingOptions options = new MatchmakingOptions();

            // The browser tests assume this fill wait when the harness passes none (WebClient.Tests/MegatonPageTest.cs).
            Assert.That(options.FillWait, Is.EqualTo(System.TimeSpan.FromSeconds(10)));
            Assert.DoesNotThrowAsync(() => options.OnLoadedAsync());
        }
    }

    /// <summary>
    /// Tests <see cref="MatchSeat.Validate"/>. The seats that the matchmaker picks are tested in
    /// <see cref="MatchmakingPolicyTests"/>.
    /// </summary>
    [TestFixture]
    public class MatchSeatTests
    {
        [Test]
        public void APlayerSeatedTwiceIsRejected()
        {
            EntityId player = EntityId.CreateRandom(EntityKindCore.Player);
            MatchSeat[] seats = { new MatchSeat(player, "Player 1"), new MatchSeat(player, "Player 1") };
            Assert.Throws<InvalidOperationException>(() => MatchSeat.Validate(seats));
        }
    }

    /// <summary>
    /// What the player actor does when a match refuses the player's session (<see cref="PlayerMatchmaking"/>).
    /// </summary>
    [TestFixture]
    public class PlayerMatchmakingTests
    {
        static EntityId Match(ulong value) => value == 0 ? EntityId.None : EntityId.Create(EntityKindGame.Match, value);

        // A refusal from the player's match, or from any match while the player has none, forgets the match. A refusal
        // from a match the player has moved on from changes nothing.
        [TestCase(1ul, 1ul, ExpectedResult = AssociationRefusalStep.ForgetMatch)]
        [TestCase(1ul, 0ul, ExpectedResult = AssociationRefusalStep.ForgetMatch)]
        [TestCase(1ul, 2ul, ExpectedResult = AssociationRefusalStep.IgnoreOldMatch)]
        public AssociationRefusalStep ARefusalFromAMatch(ulong refusedMatch, ulong currentMatch)
            => PlayerMatchmaking.DecideRefusalStep(ClientSlotGame.Match, Match(refusedMatch), Match(currentMatch));
    }
}
