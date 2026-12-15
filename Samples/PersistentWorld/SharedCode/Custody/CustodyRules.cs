using Metaplay.Core;
using Metaplay.Core.Model;
using Metaplay.Core.Serialization;
using System.Collections.Generic;

namespace Game.Logic
{
    /// <summary>
    /// The rules of "custody": while a player is in a world, the world has the player's belongings in custody, and in-world features
    /// change them there with world actions.
    /// The "belongings" are everything of the player's that in-world features touch: the inventory,
    /// the outfit, etc (<see cref="Belongings"/>).
    /// The world keeps them as a <see cref="BelongingsInCustody"/>, and saves them with its own periodic saves, so an in-world operation
    /// needs no database write of its own.
    /// <para>
    /// <b>How the belongings move.</b> The player's model (<see cref="PlayerModel.Belongings"/>) is the belongings' "home".
    /// The player goes into a world only when all of the player's belongings are at home (<see cref="PlayerCustody.IsHome"/>),
    /// so at most one world has them in custody at a time.
    /// <list type="bullet">
    /// <item>As the player's session goes into a world, the player's actor sends the belongings there in a "check-in"
    /// (<see cref="PlayerCheckIn"/>). The world accepts the check-in if the player still has the place, or the session, that the
    /// world gave it for that join.</item>
    /// <item>As the player's session leaves the world (on an explicit leave, or when the session ends some time after the client has lost its connection),
    /// the world's actor sends the belongings back home in a "check-out" (<see cref="WorldCheckOut"/>).
    /// A world also checks out all the lingering belongings in custody that it finds as it starts.</item>
    /// <item>Anything that reaches home while a world has the belongings in custody waits there (<see cref="Belongings"/>).</item>
    /// </list>
    /// A new session always starts outside any world.
    /// If the last session ended in a world, the client takes the player back into it with an ordinary join, once the world has given
    /// the belongings back (<see cref="PlayerModel.WorldToRejoin"/>).
    /// </para>
    /// <para>
    /// <b>Delivery.</b> Each side delivers its check-in or check-out again until the other side answers, every
    /// <see cref="RetryIntervalSeconds"/> seconds.
    /// The player's actor delivers its one check-in, and the world's actor delivers each of its check-outs on its own.
    /// So delivery is at-least-once: the same check-in or check-out can arrive more than once, after a timeout or a restart of either side.
    /// Both sides save before they deliver and before they answer, so a crash can neither duplicate the belongings nor lose them.
    /// </para>
    /// <para>
    /// <b>Exactly once, by the custody token.</b> Each join opens a new "stay" of the belongings in the world.
    /// The world makes a "custody token" (<see cref="CustodyToken"/>), used for making check-ins and check-outs idempotent:
    /// <list type="bullet">
    /// <item>The world accepts a copy of a check-in whose stay it already has in custody, or is checking out, without changing anything
    /// (<see cref="DecideCheckIn"/>).</item>
    /// <item>The world accepts a new check-in only if the world has the player's session (or a reserved place) with that token.
    /// So it rejects a late copy of a check-in from an earlier join, whatever order the messages arrive in.</item>
    /// <item>The player takes a check-out only for its current stay (<c>PlayerCustodyRules.DecideCheckOut</c>).</item>
    /// <item>Taking the check-out also settles the player's check-in of that stay (<see cref="AcceptCheckOut"/>),
    /// so the check-in isn't delivered again once the world has dropped its check-out and can no longer tell it from a new one.</item>
    /// </list>
    /// </para>
    /// <para>
    /// <b>Presence.</b> A player's character is in the world only while the world has the player's belongings in custody: the
    /// character arrives once both the player's session has entered and the world has accepted the check-in under that session's
    /// custody token (<see cref="WorldPlayerArrived"/>), and it leaves as the world checks the belongings out.
    /// So the server's copy of the world has in custody the belongings of every player whose character is here, and the owner's client
    /// has its own player's from the moment its character appears.
    /// </para>
    /// <para>
    /// <b>Privacy.</b> Only the server and the owner's own client see a player's belongings in custody. See <see cref="WorldCustody.ByPlayer"/>.
    /// The owner's client gets its own entry as member private state, and per-member actions keep it up to date; other clients have none.
    /// Every client still runs the same world actions. That works because of two rules:
    /// <list type="bullet">
    /// <item>An action's visible (checksummed) effect depends only on its payload and the visible model.</item>
    /// <item>An action on a player's belongings in custody is a client action, and a client action is refused unless its sender's
    /// character is here (<see cref="WorldClientAction"/>), which every copy sees alike.
    /// After that, a check against the belongings in custody (does the player have the items, is there room) is made only where they are
    /// known: on the server, and on the owner's client.
    /// A copy that finds no belongings in custody for a present player can't see them (<see cref="WorldCustody.ByPlayer"/>), and the check
    /// passes there.</item>
    /// </list>
    /// This is safe because the SDK sends an action that the server refused only to the client that sent it, and every other client
    /// gets a no-op in its place.
    /// The sender's copy of its belongings in custody is the same as the server's, so the sender refuses the action the same way.
    /// When the world's actor changes belongings in custody on its own, such as when it accepts a check-in, it changes the server's
    /// copy, and right after that sends that copy to the owner's client (<see cref="WorldSetOwnBelongingsInCustody"/>).
    /// </para>
    /// </summary>
    public static class CustodyRules
    {
        /// <summary>
        /// How often custody's periodic retries run, on the player's actor and on the world's actor.
        /// <list type="bullet">
        /// <item>Each delivers again what it gives that hasn't been answered, unless a delivery of it is still in flight.</item>
        /// <item>The player's actor also asks the custodian world for the belongings while the player isn't in that world, which wakes a
        /// world that stopped before it delivered its check-out.</item>
        /// <item>The world's actor also checks out the belongings of players who have neither a session nor a place in it.</item>
        /// </list>
        /// </summary>
        public const int RetryIntervalSeconds = 10;

        #region The world's side

        /// <summary>
        /// Decides how the world answers a check-in, and whether the check-in is new, meaning that the world should accept it
        /// (<see cref="AcceptCheckIn"/>).
        /// The same check-in can be delivered more than once, so whether the world has already taken it is decided from the custody tokens
        /// that the server's copy knows for the player, and a copy of an accepted check-in is accepted again:
        /// <list type="bullet">
        /// <item>If the world already has the check-in's stay in custody, or is already checking it out (the check-out is in
        /// <see cref="WorldModel.CheckOuts"/>, unanswered), the world accepted this check-in before. It is accepted again, and nothing
        /// changes.</item>
        /// <item>If the world knows a newer stay of the player's, in custody or being checked out, this is a late copy that the player
        /// has already moved on from. The answer is <see cref="CheckInOutcome.Stale"/>.</item>
        /// <item>Otherwise the check-in is new. It may still be either refused or accepted:
        /// <list type="bullet">
        /// <item>It is refused with <see cref="CheckInOutcome.UnknownItems"/> if the belongings hold something that doesn't match the world's config.</item>
        /// <item>It is refused with <see cref="CheckInOutcome.NoPlaceInWorld"/> if the player doesn't have a reserved place here,
        /// nor has already started a session here, using the check-in token. Whether the player has that place is <paramref name="hasPlace"/>,
        /// which is provided by the world actor (it keeps it in actor state outside <paramref name="world"/>).</item>
        /// <item>It is accepted as a new check-in, otherwise.</item>
        /// </list>
        /// </item>
        /// </list>
        /// </summary>
        public static (CheckInOutcome Outcome, bool IsNewlyAccepted, ItemTypeId UnknownItemType) DecideCheckIn(WorldModel world, CheckIn checkIn, bool hasPlace)
        {
            EntityId     playerId = checkIn.PlayerId;
            CustodyToken token    = checkIn.Token;
            // Go through the custody tokens that the world knows for the player:
            // - the one it has in custody, if any (world.Custody.ByPlayer.GetValueOrDefault),
            // - and those of its unanswered check-outs.
            // Record whether this check-in's token is among them (`known`), and which one is the newest (`newest`).
            CustodyToken newest   = world.Custody.ByPlayer.GetValueOrDefault(playerId)?.Token;
            bool         known    = newest == token;
            foreach (CheckOut checkOut in world.CheckOuts)
            {
                if (checkOut.PlayerId != playerId)
                    continue;
                if (checkOut.Token == token)
                    known = true;
                if (newest == null || checkOut.Token.IsNewerThan(newest))
                    newest = checkOut.Token;
            }

            if (known)
                return (CheckInOutcome.Accepted, IsNewlyAccepted: false, null);
            if (newest != null && newest.IsNewerThan(token))
                return (CheckInOutcome.Stale, IsNewlyAccepted: false, null);
            if (checkIn.Belongings.TryFindUnknownItemType(world.SharedConfig) is ItemTypeId unknown)
                return (CheckInOutcome.UnknownItems, IsNewlyAccepted: false, unknown);
            if (!hasPlace)
                return (CheckInOutcome.NoPlaceInWorld, IsNewlyAccepted: false, null);
            return (CheckInOutcome.Accepted, IsNewlyAccepted: true, null);
        }

        /// <summary>
        /// Accepts a check-in that <see cref="DecideCheckIn"/> says is new, on the server's copy of the world.
        /// The world keeps a copy of the check-in's belongings, under the check-in's custody token.
        /// </summary>
        public static void AcceptCheckIn(WorldModel world, CheckIn checkIn)
            => world.Custody.ByPlayer[checkIn.PlayerId] = new BelongingsInCustody(MetaSerialization.CloneTagged(checkIn.Belongings, MetaSerializationFlags.IncludeAll, world.LogicVersion, world.GameConfig)) { Token = checkIn.Token };

        #endregion

        #region The player's side

        /// <summary>
        /// Brings home the belongings of a check-out that the player took (run by <see cref="PlayerAcceptCheckOut"/>).
        /// They are merged with whatever reached home meanwhile (<see cref="Belongings.MergeIn"/>),
        /// and the custody ends, the mirror with it.
        /// Returns how many items didn't fit, which are lost.
        /// <para>
        /// Ending the custody also settles the player's check-in of this stay, if it is still unanswered.
        /// The check-in's answer may never come, and the check-in must not be delivered again: once the world has had the answer to its
        /// check-out, it can no longer tell a copy of the check-in from a new one.
        /// The check-out itself proves that the world accepted the check-in.
        /// </para>
        /// </summary>
        public static int AcceptCheckOut(PlayerModel player, CheckOut checkOut)
        {
            int numLost = player.Belongings.MergeIn(checkOut.Belongings);
            player.Custody.End();
            return numLost;
        }

        /// <summary>
        /// Acts on the world's answer to the player's check-in (run by <see cref="PlayerResolveCheckIn"/>).
        /// The check-in is settled whatever the answer.
        /// <para>
        /// If the world turned the check-in away, or doesn't exist, the belongings that the check-in carried come home, merged with
        /// whatever reached home meanwhile (<see cref="Belongings.MergeIn"/>), and the custody ends.
        /// A world turns a check-in away in these cases:
        /// <list type="bullet">
        /// <item>The player's session ended, or left the world, before the check-in got there.
        /// For example, the player closed the tab right after joining, before their client had acknowledged the check-in.
        /// The check-in then runs only when the session ends, and the world has usually seen the session end by the time it
        /// arrives.</item>
        /// <item>The world restarted, and lost the player's place and session, which it keeps only in memory.</item>
        /// <item>The world's config can't represent something in the belongings (<see cref="CheckInOutcome.UnknownItems"/>).
        /// The player's actor then also takes the session out of the world, and tells the client why the join failed.</item>
        /// </list>
        /// Either way the world never had the belongings in custody, and the player's next session doesn't take them back into that world
        /// (<see cref="PlayerModel.WorldToRejoin"/>).
        /// </para>
        /// <para>
        /// An answer that doesn't give the belongings back (an acceptance, or <see cref="CheckInOutcome.Stale"/>) changes nothing else.
        /// </para>
        /// Returns how many items didn't fit, which are lost.
        /// </summary>
        public static int OnCheckInAnswered(PlayerModel player, CheckIn checkIn, CheckInOutcome outcome)
        {
            player.Custody.CheckIn = null;
            if (!outcome.GivesBack())
                return 0;

            int numLost = player.Belongings.MergeIn(checkIn.Belongings);
            player.Custody.End();
            player.WorldToRejoin = null;
            return numLost;
        }

        #endregion
    }
}
