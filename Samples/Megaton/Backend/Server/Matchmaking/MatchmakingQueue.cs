using Metaplay.Core;
using System.Collections.Generic;

namespace Game.Server
{
    /// <summary>A player waiting for a match: the seat they get, and when they joined the queue.</summary>
    public readonly struct MatchmakingTicket
    {
        public readonly MatchSeat Seat;
        public readonly MetaTime  EnqueuedAt;

        public EntityId PlayerId => Seat.PlayerId;

        public MatchmakingTicket(MatchSeat seat, MetaTime enqueuedAt)
        {
            Seat       = seat;
            EnqueuedAt = enqueuedAt;
        }
    }

    /// <summary>
    /// The <see cref="MatchmakerActor"/>'s queue, longest-waiting player first.
    /// </summary>
    public class MatchmakingQueue
    {
        readonly List<MatchmakingTicket> _tickets = new List<MatchmakingTicket>();

        public IReadOnlyList<MatchmakingTicket> Tickets => _tickets;


        /// <summary>
        /// Queues the ticket's player at the back. Returns false, and changes nothing, if the player is already
        /// queued.
        /// </summary>
        public bool TryEnqueue(MatchmakingTicket ticket)
        {
            if (IndexOf(ticket.PlayerId) >= 0)
                return false;
            _tickets.Add(ticket);
            return true;
        }

        /// <summary>Returns whether the player was queued.</summary>
        public bool Remove(EntityId playerId)
        {
            int index = IndexOf(playerId);
            if (index < 0)
                return false;
            _tickets.RemoveAt(index);
            return true;
        }

        /// <summary>
        /// Puts <paramref name="tickets"/> at the front of the queue, in the given order. Each ticket keeps its
        /// <see cref="MatchmakingTicket.EnqueuedAt"/>, so players whose match could not be set up keep their wait.
        /// </summary>
        public void RequeueAtFront(IReadOnlyList<MatchmakingTicket> tickets)
        {
            for (int ndx = tickets.Count - 1; ndx >= 0; ndx--)
            {
                Remove(tickets[ndx].PlayerId);
                _tickets.Insert(0, tickets[ndx]);
            }
        }

        int IndexOf(EntityId playerId) => _tickets.FindIndex(ticket => ticket.PlayerId == playerId);
    }
}
