using Game.Logic;
using Metaplay.Cloud.Entity;
using Metaplay.Core;
using System.Collections.Generic;

namespace Game.Server.World
{
    /// <summary>
    /// The world's actor's record of who has a "place" in the world:
    /// <list type="bullet">
    /// <item>the places reserved for sessions that are about to subscribe to the world,</item>
    /// <item>the player sessions currently subscribed to the world, and whether that session's character has arrived yet.</item>
    /// </list>
    /// <para>
    /// Every place is identified by the custody token of its join (<see cref="WorldCustody.NewToken"/>), which the player's actor passes
    /// to its session in the world association.
    /// Tying places and presence to tokens rather than to player ids keeps overlapping events of the same player apart.
    /// For example, a reservation left by an earlier join of the same player (a join whose session ended while it waited for the
    /// world's answer, or one of a rapid sequence of joins) never takes the current session's place, and a check-in counts only the
    /// place or the session of its own join (<see cref="HasPlaceForCustody"/>).
    /// </para>
    /// <para>
    /// A session that has entered "waits" until the world accepts the player's check-in under the session's token.
    /// Only then does the player's character arrive (<see cref="TryArrive"/>), so a character in the world always has its belongings in
    /// custody there.
    /// The session keeps the name that the character arrives with, and whether its client is away, until then.
    /// </para>
    /// </summary>
    public sealed class WorldAdmissions
    {
        /// <summary>A reservation: a place kept for a session that has not subscribed yet.</summary>
        sealed class Reservation
        {
            public string               PlayerName;
            public MetaTime             ReservedUntil;
            public EntityActor.Wakelock Wakelock;
        }

        /// <summary>
        /// A player's current session in the world.
        /// The check-in of the player's belongings may or may not have yet arrived (<see cref="HasCheckedIn"/>).
        /// </summary>
        sealed class Session
        {
            public CustodyToken Token;
            public string       PlayerName;
            /// <summary>
            /// Whether the world has received and accepted the player's check-in.
            /// Until it has, the session is "waiting" and the player's character doesn't arrive in the world.
            /// </summary>
            public bool         HasCheckedIn;
            /// <summary>
            /// Tracks the client's "away" status (disconnected or paused),
            /// but only while <see cref="HasCheckedIn"/> is false.
            /// After the check-in, the away status is tracked in the world state (<see cref="WorldCharacter.IsAway"/>).
            /// </summary>
            public bool         IsAway;
        }

        readonly MetaDuration                        _reservationDuration;
        readonly Dictionary<CustodyToken, Reservation> _reservations = new Dictionary<CustodyToken, Reservation>();
        readonly Dictionary<EntityId, Session>       _sessions   = new Dictionary<EntityId, Session>();

        /// <param name="reservationDuration">How long a place is reserved for a session that has not subscribed yet.</param>
        public WorldAdmissions(MetaDuration reservationDuration)
        {
            _reservationDuration = reservationDuration;
        }

        /// <summary>How many places are reserved for sessions that have not subscribed yet.</summary>
        public int NumReservations => _reservations.Count;

        /// <summary>
        /// How many players have a session in the world: those whose characters have arrived, and those whose sessions are still waiting
        /// for their check-ins.
        /// </summary>
        public int NumPlayersInSession => _sessions.Count;

        /// <summary>
        /// The players who have a place: those with a session in the world, whether their characters have arrived or not, and those with
        /// a reservation for a session that hasn't subscribed yet.
        /// A player with several of those is listed more than once.
        /// Both kinds count against the world's capacity (<see cref="WorldModel.CanAdmit"/>).
        /// Call <see cref="RemoveExpired"/> first, so that reservations that have run out don't count.
        /// </summary>
        public IEnumerable<EntityId> IterateOccupants()
        {
            foreach (EntityId playerId in _sessions.Keys)
                yield return playerId;
            foreach (CustodyToken token in _reservations.Keys)
                yield return token.PlayerId;
        }

        /// <summary>Returns whether <paramref name="token"/> still reserves a place that no session has taken.</summary>
        public bool IsReserved(CustodyToken token) => _reservations.ContainsKey(token);

        /// <summary>
        /// Returns whether there's a reservation or a session with <paramref name="token"/>.
        /// The world accepts a check-in only if this is true for the check-in's token (<see cref="CustodyRules.DecideCheckIn"/>), so a
        /// reservation or a session of another join of the same player doesn't count.
        /// Call <see cref="RemoveExpired"/> first, so that a reservation that has run out doesn't count.
        /// </summary>
        public bool HasPlaceForCustody(CustodyToken token)
            => token != null && (_reservations.ContainsKey(token) || IsCurrentSession(token));

        /// <summary>
        /// Reserves a place for <paramref name="token"/>, which the world's actor has just made for the join
        /// (<see cref="WorldCustody.NewToken"/>).
        /// The player's session must present the token to take the place.
        /// <para>
        /// <paramref name="wakelock"/> keeps the world's actor running for the session to come: a join request isn't a subscription,
        /// so it alone would not be enough to keep the world actor running.
        /// The reservation releases it when the session takes the place, or when the reservation runs out.
        /// It may be null where nothing needs keeping running, as in unit tests.
        /// </para>
        /// </summary>
        public void Reserve(CustodyToken token, string playerName, MetaTime now, EntityActor.Wakelock wakelock)
        {
            _reservations[token] = new Reservation
            {
                PlayerName    = playerName,
                ReservedUntil = now + _reservationDuration,
                Wakelock      = wakelock,
            };
        }

        /// <summary>
        /// Call this when a player's session subscribes with <paramref name="token"/>.
        /// If there's a non-expired reservation with that token, the session takes the place and becomes the
        /// player's current session, and this returns true.
        /// The session then waits for the player's check-in, until <see cref="TryArrive"/>.
        /// Otherwise the session has no place, and must be refused.
        /// </summary>
        public bool TryEnter(CustodyToken token, MetaTime now)
        {
            if (token == null || !_reservations.TryGetValue(token, out Reservation reservation) || reservation.ReservedUntil < now)
                return false;

            _reservations.Remove(token);
            reservation.Wakelock?.Dispose();
            _sessions[token.PlayerId] = new Session
            {
                Token      = token,
                PlayerName = reservation.PlayerName,
            };
            return true;
        }

        /// <summary>
        /// Returns whether the session with <paramref name="token"/> is its player's current session in the
        /// world, and its character hasn't arrived yet,
        /// because the world hasn't yet accepted the player's check-in under that token.
        /// </summary>
        public bool HasSessionWaitingForCheckIn(CustodyToken token)
            => TryGetSession(token)?.HasCheckedIn == false;

        /// <summary>
        /// If the player session with <paramref name="token"/> is the player's current session in the world,
        /// returns that session.
        /// Returns null otherwise: either the player has no session here, or has a session with a different token.
        /// </summary>
        Session TryGetSession(CustodyToken token)
            => _sessions.TryGetValue(token.PlayerId, out Session session) && session.Token == token ? session : null;

        /// <summary>
        /// Records that the character of the player's session that entered with <paramref name="token"/> has arrived.
        /// Call this only once the world has accepted the player's check-in under that token.
        /// Returns true if it records the arrival, with the name that the character arrives with and whether the session's client is away.
        /// Returns false, changing nothing, if the character has already arrived, the session isn't the player's current one, or no
        /// session has entered with that token yet.
        /// </summary>
        public bool TryArrive(CustodyToken token, out string playerName, out bool isAway)
        {
            playerName = null;
            isAway     = false;
            if (!HasSessionWaitingForCheckIn(token))
                return false;

            Session session = _sessions[token.PlayerId];
            session.HasCheckedIn = true;
            playerName         = session.PlayerName;
            isAway             = session.IsAway;
            return true;
        }

        /// <summary>
        /// Records whether a player's client is "away" (disconnected or paused), but only while the player isn't yet checked in.
        /// This is done because before the player checks in, its <see cref="WorldCharacter"/> doesn't exist in the world,
        /// so its awayness cannot be tracked there. Instead it's tracked in its <see cref="Session"/> state
        /// and is copied into the character when it arrives (<see cref="TryArrive"/>).
        /// <para>
        /// Returns true if the session with <paramref name="token"/> is waiting for its check-in.
        /// Otherwise changes nothing and returns false.
        /// </para>
        /// </summary>
        public bool SetAwayWhileHasSessionWaitingForCheckIn(CustodyToken token, bool isAway)
        {
            if (!HasSessionWaitingForCheckIn(token))
                return false;

            _sessions[token.PlayerId].IsAway = isAway;
            return true;
        }

        /// <summary>
        /// Call this when the player's session that entered with <paramref name="token"/> has ended.
        /// Returns true if it was the player's current session, in which case the player is no longer in the world, whether its
        /// character had arrived or not.
        /// Returns false, changing nothing, for a session that isn't the player's current one.
        /// </summary>
        public bool EndSession(CustodyToken token)
        {
            if (!IsCurrentSession(token))
                return false;

            _sessions.Remove(token.PlayerId);
            return true;
        }

        /// <summary>
        /// Returns whether the session with <paramref name="token"/> is its player's current session in the
        /// world, whether its character has arrived or not.
        /// </summary>
        public bool IsCurrentSession(CustodyToken token)
            => TryGetSession(token) != null;

        /// <summary>Drops the reservations that have run out without a session taking them.</summary>
        public void RemoveExpired(MetaTime now)
        {
            List<CustodyToken> expired = new List<CustodyToken>();
            foreach ((CustodyToken token, Reservation reservation) in _reservations)
            {
                if (reservation.ReservedUntil < now)
                    expired.Add(token);
            }

            // The wakelock lapses by itself at the same time, so releasing it here only makes sure.
            foreach (CustodyToken token in expired)
            {
                _reservations[token].Wakelock?.Dispose();
                _reservations.Remove(token);
            }
        }
    }
}
