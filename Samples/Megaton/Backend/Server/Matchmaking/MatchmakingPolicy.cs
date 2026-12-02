using Game.Logic;
using Metaplay.Core;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Game.Server
{
    /// <summary>
    /// The matchmaker's rules, kept apart from the actor so that they can be tested without one
    /// (<c>Backend/Server.Tests/MatchmakingTests.cs</c>).
    /// </summary>
    public static class MatchmakingPolicy
    {
        /// <summary>
        /// When <paramref name="queue"/> forms its next match, or null for an empty queue, which forms none until a
        /// player joins. A full table forms at once. Fewer players form a match once the longest-waiting of them has
        /// waited <paramref name="fillWait"/>. Nothing forms before <paramref name="earliestFormTime"/>.
        /// </summary>
        public static MetaTime? ComputeFormTime(IReadOnlyList<MatchmakingTicket> queue, MetaDuration fillWait, MetaTime earliestFormTime)
        {
            if (queue.Count == 0)
                return null;

            MetaTime formsAt = queue.Count >= MatchModel.NationsPerMatch ? earliestFormTime : queue[0].EnqueuedAt + fillWait;
            return formsAt < earliestFormTime ? earliestFormTime : formsAt;
        }

        /// <summary>
        /// The seats of a match formed from <paramref name="queue"/>: up to <see cref="MatchModel.NationsPerMatch"/>
        /// queued players in queue order, then CPU nations in the remaining seats. <paramref name="mustSeat"/>, the
        /// player who pressed Start now, is always seated. Returns no seats if <paramref name="mustSeat"/> is set but
        /// not queued.
        /// </summary>
        public static MatchSeat[] PickSeats(IReadOnlyList<MatchmakingTicket> queue, EntityId? mustSeat, Func<EntityId> createCpuId)
        {
            List<MatchSeat> queued = queue.Select(ticket => ticket.Seat).ToList();
            if (mustSeat is EntityId required)
            {
                int index = queued.FindIndex(entry => entry.PlayerId == required);
                if (index < 0)
                    return Array.Empty<MatchSeat>();
                MatchSeat requester = queued[index];
                queued.RemoveAt(index);
                queued.Insert(0, requester);
            }

            List<MatchSeat> seats = queued.Take(MatchModel.NationsPerMatch).ToList();
            for (int cpuNumber = 1; seats.Count < MatchModel.NationsPerMatch; cpuNumber++)
                seats.Add(new MatchSeat(createCpuId(), $"CPU {cpuNumber}"));
            return seats.ToArray();
        }
    }
}
