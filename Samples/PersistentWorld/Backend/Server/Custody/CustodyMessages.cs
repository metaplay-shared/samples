using Game.Logic;
using Metaplay.Cloud.Entity;
using Metaplay.Core;

namespace Game.Server.Custody
{
    /// <summary>
    /// Delivers the player's check-in to the world.
    /// The player's actor delivers it again every <see cref="CustodyRules.RetryIntervalSeconds"/> seconds until it gets an answer, so the
    /// same check-in can arrive more than once, after a timeout or a restart of either side.
    /// The world never accepts the same check-in twice (<see cref="CustodyRules.DecideCheckIn"/>).
    /// </summary>
    [MetaMessage(MessageCodes.InternalCheckInRequest, MessageDirection.ServerInternal)]
    public class InternalCheckInRequest : EntityAskRequest<InternalCheckInResponse>
    {
        public CheckIn CheckIn { get; private set; }

        InternalCheckInRequest() { }

        public InternalCheckInRequest(CheckIn checkIn)
        {
            CheckIn = checkIn;
        }
    }

    /// <summary>
    /// The world's answer to an <see cref="InternalCheckInRequest"/>.
    /// The world sends it only after it has made sure the check-in's effect (if any) have been saved.</summary>
    [MetaMessage(MessageCodes.InternalCheckInResponse, MessageDirection.ServerInternal)]
    public class InternalCheckInResponse : EntityAskResponse
    {
        public CheckInOutcome Outcome { get; private set; }

        InternalCheckInResponse() { }

        public InternalCheckInResponse(CheckInOutcome outcome)
        {
            Outcome = outcome;
        }
    }

    /// <summary>
    /// Delivers one of the world's check-outs to its player.
    /// The world's actor delivers it again every <see cref="CustodyRules.RetryIntervalSeconds"/> seconds until it gets an answer.
    /// The player takes it at most once, and only for its current stay (<see cref="PlayerCustodyRules.DecideCheckOut"/>).
    /// The player answers with <see cref="EntityAskOk"/> whatever the decision, after it has saved whatever effects the check-out had,
    /// and the world then drops the check-out.
    /// </summary>
    [MetaMessage(MessageCodes.InternalCheckOutRequest, MessageDirection.ServerInternal)]
    public class InternalCheckOutRequest : EntityAskRequest<EntityAskOk>
    {
        public CheckOut CheckOut { get; private set; }

        InternalCheckOutRequest() { }

        public InternalCheckOutRequest(CheckOut checkOut)
        {
            CheckOut = checkOut;
        }
    }

    /// <summary>
    /// Wakes the custodian world, when the player isn't there.
    /// This is for triggering the world to check out players who should no longer be there
    /// and to deliver its unanswered check-outs.
    /// <para>
    /// Usually, the check-out's initial happy path succeeds and this is not needed.
    /// But in failure cases that is not guaranteed, so retry is needed.
    /// </para>
    /// <para>
    /// It is fire and forget, because the player's actor needs no answer: the check-out follows on its own, and the actor sends this
    /// again periodically until the belongings are home.
    /// </para>
    /// </summary>
    [MetaMessage(MessageCodes.InternalCheckOutPoke, MessageDirection.ServerInternal)]
    public class InternalCheckOutPoke : MetaMessage
    {
    }

    /// <summary>
    /// Tells a player who is in the world what its belongings in custody were when the world last saved, for the player's mirror
    /// (<see cref="PlayerCustody.BelongingsMirror"/>).
    /// It carries a copy of the player's belongings in custody.
    /// <para>
    /// The world sends it after each save in which the player's belongings in custody differ from what the player was last told.
    /// Because it comes only after a save, the mirror never shows a change that a crash of the world could undo.
    /// The player's actor applies it only for its current stay.
    /// It's fire and forget, with the assumption that eventually another mirror will usually be delivered.
    /// </para>
    /// </summary>
    [MetaMessage(MessageCodes.InternalCustodyMirror, MessageDirection.ServerInternal)]
    public class InternalCustodyMirror : MetaMessage
    {
        /// <summary>The custody token of the stay.</summary>
        public CustodyToken Token      { get; private set; }

        /// <summary>When the world saved.</summary>
        public MetaTime     AsOf       { get; private set; }

        public Belongings   Belongings { get; private set; }

        InternalCustodyMirror() { }

        public InternalCustodyMirror(CustodyToken token, MetaTime asOf, Belongings belongings)
        {
            Token      = token;
            AsOf       = asOf;
            Belongings = belongings;
        }
    }

    /// <summary>
    /// An operator asks the player's actor to release the belongings that a world has in custody, because that world no longer exists
    /// (<see cref="PlayerReleaseFromCustody"/>).
    /// The actor refuses while the world's database row exists, because a world that exists gives the belongings back itself,
    /// and one that can't start keeps them until it is fixed.
    /// <para>
    /// This is meant for abnormal situations only.
    /// Worlds aren't normally removed, so normally a world always gives the belongings back itself.
    /// </para>
    /// </summary>
    [MetaMessage(MessageCodes.InternalPlayerReleaseFromCustodyRequest, MessageDirection.ServerInternal)]
    public class InternalPlayerReleaseFromCustodyRequest : EntityAskRequest<InternalPlayerReleaseFromCustodyResponse>
    {
        public InternalPlayerReleaseFromCustodyRequest() { }
    }

    /// <summary>
    /// The player's actor's answer to an <see cref="InternalPlayerReleaseFromCustodyRequest"/>: what it gave back, or why it didn't.
    /// </summary>
    [MetaMessage(MessageCodes.InternalPlayerReleaseFromCustodyResponse, MessageDirection.ServerInternal)]
    public class InternalPlayerReleaseFromCustodyResponse : EntityAskResponse
    {
        /// <summary>Why nothing was given back, or null if it was.</summary>
        public string       Refusal  { get; private set; }

        /// <summary>The world that had the belongings in custody.</summary>
        public EntityId     WorldId  { get; private set; }

        /// <summary>The custody token of the stay that was released.</summary>
        public CustodyToken Token    { get; private set; }

        /// <summary>What came home, as the mirror showed it (<see cref="Belongings.ToString"/>).</summary>
        public string       Released { get; private set; }

        InternalPlayerReleaseFromCustodyResponse() { }

        public static InternalPlayerReleaseFromCustodyResponse Refused(string refusal, EntityId worldId) => new InternalPlayerReleaseFromCustodyResponse { Refusal = refusal, WorldId = worldId };

        public static InternalPlayerReleaseFromCustodyResponse Done(EntityId worldId, CustodyToken token, string released) => new InternalPlayerReleaseFromCustodyResponse { WorldId = worldId, Token = token, Released = released };
    }
}
