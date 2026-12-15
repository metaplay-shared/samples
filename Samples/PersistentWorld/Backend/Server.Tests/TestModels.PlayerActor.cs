using Game.Server.Custody;
using System;

namespace Game.Logic.Tests
{
    /// <summary>
    /// The helpers of <see cref="TestModels"/> that handle custody's deliveries to the player as the player's actor does.
    /// They note the actions that the actor queues in the server's <see cref="PendingCustodyActions"/>, so they are in the server's
    /// tests.
    /// </summary>
    static partial class TestModels
    {
        /// <summary>
        /// Delivers a check-out to the player, who decides by its custody token whether to take it, as the player's actor does
        /// (<see cref="ReceiveCheckOut"/>).
        /// If the player takes it, the belongings come home right away here.
        /// The actor instead queues the action that brings them home, and that action runs on the player's model later.
        /// </summary>
        public static CheckOutDecision Receive(PlayerModel player, CheckOut checkOut)
            => ReceiveCheckOut(player, checkOut, new PendingCustodyActions(), action => Execute(player, action));

        /// <summary>
        /// Handles a check-out delivered to the player as the player's actor does (<c>PlayerActor.HandleInternalCheckOutRequest</c>),
        /// up to the save before the answer.
        /// It decides by the check-out's custody token whether to take it (<see cref="PlayerCustodyRules.DecideCheckOut"/>).
        /// If it takes it, it queues <see cref="PlayerAcceptCheckOut"/> with <paramref name="enqueue"/>, and notes in
        /// <paramref name="pending"/> that the action brings the belongings home and settles the stay's check-in, so a copy of the
        /// check-out delivered again is refused.
        /// Returns the decision.
        /// </summary>
        public static CheckOutDecision ReceiveCheckOut(PlayerModel player, CheckOut checkOut, PendingCustodyActions pending, Action<PlayerSynchronizedServerAction> enqueue)
        {
            CheckOutDecision decision = PlayerCustodyRules.DecideCheckOut(player, checkOut, pending);
            if (decision == CheckOutDecision.Take)
            {
                PlayerAcceptCheckOut receive = new PlayerAcceptCheckOut(checkOut);
                pending.OnHomecomingQueued(receive, checkOut.Token);
                enqueue(receive);
            }
            return decision;
        }

        /// <summary>
        /// Acts on the world's answer (<paramref name="outcome"/>) to the check-in of the stay that <paramref name="token"/> identifies,
        /// as the player's actor does (<c>PlayerActor.ResolveCheckIn</c>).
        /// It queues <see cref="PlayerResolveCheckIn"/> with <paramref name="enqueue"/>, and notes it in <paramref name="pending"/>,
        /// which counts the check-in as settled from then on, and the belongings as home if the answer gives them back.
        /// Returns false, and does nothing, if the check-in is no longer to be delivered (<see cref="PlayerCustodyRules.TryGetCheckInToDeliver"/>).
        /// </summary>
        public static bool ResolveCheckIn(PlayerModel player, CustodyToken token, CheckInOutcome outcome, PendingCustodyActions pending, Action<PlayerSynchronizedServerAction> enqueue)
        {
            CheckIn checkIn = PlayerCustodyRules.TryGetCheckInToDeliver(player, pending);
            if (checkIn == null || checkIn.Token != token)
                return false;

            PlayerResolveCheckIn resolve = new PlayerResolveCheckIn(token, outcome);
            if (outcome.GivesBack())
                pending.OnHomecomingQueued(resolve, token);
            else
                pending.OnCheckInSettlingQueued(resolve, token);
            enqueue(resolve);
            return true;
        }
    }
}
