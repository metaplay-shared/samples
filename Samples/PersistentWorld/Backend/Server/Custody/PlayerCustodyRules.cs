using Game.Logic;
using Metaplay.Core;
using Metaplay.Core.Player;

namespace Game.Server.Custody
{
    /// <summary>
    /// The custody rules that the player's actor decides by.
    /// They read the player's custody (<see cref="PlayerModel.Custody"/>) together with the custody actions that the actor has queued,
    /// but that haven't run on the server's model yet (<see cref="PendingCustodyActions"/>).
    /// So they see the custody as the actor sees it: for example, a stay counts as ended from the moment that the actor queues the action
    /// that brings the belongings home.
    /// The rest of custody's rules are in <see cref="CustodyRules"/>.
    /// </summary>
    public static class PlayerCustodyRules
    {
        /// <summary>
        /// Returns the custodian world, the one that has the player's belongings in custody, as the player's actor sees it,
        /// or <see cref="EntityId.None"/> if the belongings are at home.
        /// <para>
        /// Usually this is simply the world named in the player's custody. The exception is when the actor has already queued
        /// an action that brings the belongings home (e.g. it took a check-out from the world), but that action hasn't run yet.
        /// Queued actions run with a delay (with a session, only after the client's next flush), so for a while the model still
        /// names the world. This method already treats the belongings as home during that time.
        /// </para>
        /// <para>
        /// That matters because the actor must not act on a stay that is already over: for example, if the world sends
        /// the same check-out twice, the second copy must be refused rather than taken again.
        /// </para>
        /// <para>
        /// A crash can't lose a queued action once the model has been saved: the SDK saves queued actions with the model, and runs
        /// them when it loads the model, before the actor handles any messages.
        /// The actor saves before it answers a check-out or an operator's release, so it never answers on the strength of an action
        /// that a crash could still lose.
        /// </para>
        /// </summary>
        public static EntityId TryGetCustodianWorld(PlayerModel player, PendingCustodyActions pending)
            => player.Custody.IsHome || pending.BringsHome(player.Custody.Token) ? EntityId.None : player.Custody.WorldId;

        /// <summary>
        /// Returns the check-in that the player's actor should deliver, or null if there is none.
        /// This is the check-in kept in the player's custody, unless the actor has already queued an action that settles it: the action
        /// that acts on the world's answer, or the one that takes the check-out of the same stay (<paramref name="pending"/>).
        /// From the moment such an action is queued, the check-in isn't delivered again, and any further answer to it is ignored.
        /// </summary>
        public static CheckIn TryGetCheckInToDeliver(PlayerModel player, PendingCustodyActions pending)
            => player.Custody.CheckIn is CheckIn checkIn && !pending.Settles(checkIn.Token) ? checkIn : null;

        /// <summary>
        /// Decides whether the player takes a check-out delivered to it.
        /// The player takes only a check-out of its current stay, as the player's actor sees it (<see cref="TryGetCustodianWorld"/>).
        /// So the player refuses a second copy of a check-out from the moment it took the first, and a check-out from a world
        /// restored from an older save, whose stay has since ended.
        /// A deleted player takes nothing.
        /// The world drops its check-out whatever the decision.
        /// </summary>
        public static CheckOutDecision DecideCheckOut(PlayerModel player, CheckOut checkOut, PendingCustodyActions pending)
        {
            if (player.DeletionStatus.IsDeleted())
                return CheckOutDecision.PlayerDeleted;

            if (TryGetCustodianWorld(player, pending) == checkOut.WorldId && player.Custody.Token == checkOut.Token)
                return CheckOutDecision.Take;
            else
                return CheckOutDecision.NotCurrent;
        }
    }

    public static class CheckInOutcomeServerExtensions
    {
        /// <summary>
        /// Returns why the player's join failed, when this answer of the world's to the check-in is one that the player is told of, or
        /// <see cref="WorldJoinFailure.None"/> when it isn't.
        /// <para>
        /// The player is told when the world's config can't represent something in the belongings (<see cref="CheckInOutcome.UnknownItems"/>).
        /// That means that the world runs an older config than the active one, and restarts onto the active config shortly, so the player
        /// can try again in a moment (<see cref="WorldJoinFailure.WorldUpdating"/>).
        /// </para>
        /// <para>
        /// The other refusals aren't told, because the join they belong to has already ended: the session left the world, or the world
        /// restarted.
        /// </para>
        /// </summary>
        public static WorldJoinFailure ToJoinFailure(this CheckInOutcome outcome)
            => outcome == CheckInOutcome.UnknownItems ? WorldJoinFailure.WorldUpdating : WorldJoinFailure.None;
    }

    /// <summary>
    /// How the player decided on a check-out delivered to it (<see cref="PlayerCustodyRules.DecideCheckOut"/>).
    /// The world drops its check-out whatever the decision, so only the player's log records it.
    /// </summary>
    public enum CheckOutDecision
    {
        /// <summary>The check-out is of the player's current stay: the player takes it, and the belongings come home.</summary>
        Take,

        /// <summary>
        /// The check-out is of a stay that has ended, or that the player never had, so the player refuses it.
        /// For example, it comes from a world restored from an older save, or it is a copy of a check-out already taken.
        /// </summary>
        NotCurrent,

        /// <summary>The player has been deleted, and takes nothing.</summary>
        PlayerDeleted,
    }
}
