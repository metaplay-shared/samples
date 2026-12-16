using Metaplay.Core;
using System.Collections.Generic;

namespace Game.Server.Matchmaking
{
    /// <summary>
    /// The co-op queue's tickets and the decisions taken on them: which battles can be formed now, and when the queue next
    /// has to look again. The current time and the fill wait are passed in, so the unit tests run it without an actor
    /// (MatchQueueTests). <see cref="MatchmakerActor"/> keeps the timer, forms the battles and sends the messages.
    /// </summary>
    public sealed class MatchQueue
    {
        /// <summary>The waiting tickets in arrival order, at most one per player.</summary>
        readonly List<MatchmakingTicket> _tickets = new List<MatchmakingTicket>();

        /// <summary>How many tickets are waiting.</summary>
        public int Count => _tickets.Count;

        /// <summary>The longest lane a request may name.</summary>
        public const int MaxLaneLength = 64;

        /// <summary>
        /// The lane a ticket waits in for the lane a request names: the one lane every player shares (null) when the server
        /// does not allow lanes (<paramref name="allowLanes"/>, <see cref="MatchmakingOptions.AllowLanes"/>), and for none,
        /// an empty one or one longer than <see cref="MaxLaneLength"/>.
        /// </summary>
        public static string LaneOf(string requested, bool allowLanes)
            => !allowLanes || string.IsNullOrEmpty(requested) || requested.Length > MaxLaneLength ? null : requested;

        /// <summary>When the queue stops waiting for a partner for <paramref name="ticket"/>, and forms its battle with the sidekick.</summary>
        public static MetaTime WaitEndsAt(MatchmakingTicket ticket, MetaDuration fillWait) => ticket.ArrivedAt + fillWait;

        /// <summary>Add a ticket at the back. A player has one ticket: queueing again replaces the old one, which gets no answer.</summary>
        public void Enqueue(MatchmakingTicket ticket)
        {
            Take(ticket.PlayerId);
            _tickets.Add(ticket);
        }

        /// <summary>
        /// Take the player's ticket out of the queue, to cancel it or to form its battle with the sidekick at once. Returns
        /// it, or null if the queue holds none: either wins only while the ticket waits, and once its battle is being
        /// formed, the answer the player gets is the battle.
        /// </summary>
        public MatchmakingTicket Take(EntityId playerId)
        {
            int index = _tickets.FindIndex(ticket => ticket.PlayerId == playerId);
            if (index < 0)
                return null;
            MatchmakingTicket removed = _tickets[index];
            _tickets.RemoveAt(index);
            return removed;
        }

        /// <summary>
        /// Take out the tickets of every battle that can be formed at <paramref name="now"/>, one list per battle, in the
        /// order to form them. In each lane, the two tickets that have waited longest are paired, the first of them in
        /// seat 0. A ticket left alone in its lane is formed on its own, with the sidekick, once its fill wait has passed.
        /// </summary>
        public List<List<MatchmakingTicket>> TakeFormable(MetaTime now, MetaDuration fillWait)
        {
            List<List<MatchmakingTicket>> battles = new List<List<MatchmakingTicket>>();
            for (int first = 0; first < _tickets.Count;)
            {
                string lane   = _tickets[first].Lane;
                int    second = _tickets.FindIndex(first + 1, ticket => ticket.Lane == lane);
                if (second < 0)
                {
                    first++;
                    continue;
                }
                battles.Add(new List<MatchmakingTicket> { _tickets[first], _tickets[second] });
                _tickets.RemoveAt(second);
                _tickets.RemoveAt(first);
            }
            // Each ticket left is alone in its lane.
            for (int index = 0; index < _tickets.Count;)
            {
                if (now < WaitEndsAt(_tickets[index], fillWait))
                {
                    index++;
                    continue;
                }
                battles.Add(new List<MatchmakingTicket> { _tickets[index] });
                _tickets.RemoveAt(index);
            }
            return battles;
        }

        /// <summary>
        /// When the queue next has to look again: the soonest end of a waiting ticket's fill wait, or null when it is
        /// empty. Tickets arrive in about the order they were stamped, not exactly, so each one is looked at.
        /// </summary>
        public MetaTime? NextWakeAt(MetaDuration fillWait)
        {
            MetaTime? next = null;
            foreach (MatchmakingTicket ticket in _tickets)
            {
                MetaTime endsAt = WaitEndsAt(ticket, fillWait);
                if (next == null || endsAt < next.Value)
                    next = endsAt;
            }
            return next;
        }
    }
}
