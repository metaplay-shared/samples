using Game.Logic;
using Metaplay.Cloud.Application;
using Metaplay.Cloud.Entity;
using Metaplay.Cloud.Persistence;
using Metaplay.Cloud.RuntimeOptions;
using Metaplay.Core;
using Metaplay.Core.Model;
using Metaplay.Server.MultiplayerEntity.InternalMessages;
using System;
using System.Threading.Tasks;

// Development and testing utilities for the world actor.

namespace Game.Server.World
{
    /// <summary>
    /// For testing: asks the world to hold its check-outs back (<see cref="Hold"/> true), or to let them go again (false), or, with null,
    /// only to respond whether they are held.
    /// While the check-outs are held, the world gives back no player's belongings, just like a world that can't start, so that a test
    /// can see what such a player sees.
    /// The world answers with <see cref="InternalWorldDevCheckOutHoldResponse"/>.
    /// Only enabled if the environment has development features enabled.
    /// </summary>
    [MetaMessage(MessageCodes.InternalWorldDevCheckOutHoldRequest, MessageDirection.ServerInternal)]
    public class InternalWorldDevCheckOutHoldRequest : EntityAskRequest<InternalWorldDevCheckOutHoldResponse>
    {
        public bool? Hold { get; private set; }

        InternalWorldDevCheckOutHoldRequest() { }

        public InternalWorldDevCheckOutHoldRequest(bool? hold)
        {
            Hold = hold;
        }
    }

    /// <summary>
    /// The world's answer to <see cref="InternalWorldDevCheckOutHoldRequest"/>: whether its check-outs are held, and how many it has held
    /// back since they were last held.
    /// </summary>
    [MetaMessage(MessageCodes.InternalWorldDevCheckOutHoldResponse, MessageDirection.ServerInternal)]
    public class InternalWorldDevCheckOutHoldResponse : EntityAskResponse
    {
        /// <summary>Why nothing changed, or null.</summary>
        public string Refusal     { get; private set; }
        public bool   IsHeld      { get; private set; }

        /// <summary>
        /// How many check-outs the world has held back since its check-outs were last held, counting each time it would have given a
        /// player's belongings back.
        /// </summary>
        public int    NumHeldBack { get; private set; }

        InternalWorldDevCheckOutHoldResponse() { }

        public InternalWorldDevCheckOutHoldResponse(string refusal, bool isHeld, int numHeldBack)
        {
            Refusal     = refusal;
            IsHeld      = isHeld;
            NumHeldBack = numHeldBack;
        }
    }

    /// <summary>
    /// For testing: asks the world to remove its database row, as if someone deleted it by hand, along with the players' belongings that
    /// it has in custody, which it doesn't give back.
    /// That lets a test see what a player sees whose belongings such a world has in custody, and test the operator's release that gives
    /// them back.
    /// The world answers with <see cref="InternalWorldDevRemoveRowResponse"/>, and the row goes as the world stops, a moment later.
    /// Only enabled if the environment has development features enabled.
    /// </summary>
    [MetaMessage(MessageCodes.InternalWorldDevRemoveRowRequest, MessageDirection.ServerInternal)]
    public class InternalWorldDevRemoveRowRequest : EntityAskRequest<InternalWorldDevRemoveRowResponse>
    {
    }

    /// <summary>
    /// The world's answer to <see cref="InternalWorldDevRemoveRowRequest"/>: why it refused, or how many players' belongings it had in
    /// custody.
    /// </summary>
    [MetaMessage(MessageCodes.InternalWorldDevRemoveRowResponse, MessageDirection.ServerInternal)]
    public class InternalWorldDevRemoveRowResponse : EntityAskResponse
    {
        /// <summary>Why the row stays, or null.</summary>
        public string Refusal       { get; private set; }

        /// <summary>How many players' belongings the world had in custody as it went (<see cref="WorldModel.Custody"/>).</summary>
        public int    NumInCustody  { get; private set; }

        InternalWorldDevRemoveRowResponse() { }

        public InternalWorldDevRemoveRowResponse(string refusal, int numInCustody)
        {
            Refusal       = refusal;
            NumInCustody = numInCustody;
        }
    }

    /// <summary>
    /// For testing: asks the world to crash its actor, as an unexpected error would, so that a test can see what the players in it, and
    /// those whose belongings it has in custody, go through.
    /// The world answers with <see cref="InternalWorldDevCrashResponse"/>, and its actor crashes right after, with no final save, so the
    /// world's next start is from its last save.
    /// Only enabled if the environment has development features enabled.
    /// </summary>
    [MetaMessage(MessageCodes.InternalWorldDevCrashRequest, MessageDirection.ServerInternal)]
    public class InternalWorldDevCrashRequest : EntityAskRequest<InternalWorldDevCrashResponse>
    {
    }

    /// <summary>
    /// The world's answer to <see cref="InternalWorldDevCrashRequest"/>: why it refused, or how many players were in it and how many
    /// players' belongings it had in custody.
    /// </summary>
    [MetaMessage(MessageCodes.InternalWorldDevCrashResponse, MessageDirection.ServerInternal)]
    public class InternalWorldDevCrashResponse : EntityAskResponse
    {
        /// <summary>Why the world didn't crash, or null.</summary>
        public string Refusal       { get; private set; }

        /// <summary>
        /// How many players had a session in the world as it crashed: those whose characters were there, and those whose sessions were
        /// still waiting for their check-ins (<see cref="WorldAdmissions.NumPlayersInSession"/>).
        /// </summary>
        public int    NumPlayers    { get; private set; }

        /// <summary>
        /// How many players' belongings the world had in custody as it crashed (<see cref="WorldModel.Custody"/>), as its running model had
        /// them.
        /// </summary>
        public int    NumInCustody  { get; private set; }

        InternalWorldDevCrashResponse() { }

        public InternalWorldDevCrashResponse(string refusal, int numPlayers, int numInCustody)
        {
            Refusal       = refusal;
            NumPlayers    = numPlayers;
            NumInCustody = numInCustody;
        }
    }

    /// <summary>
    /// For testing: asks the world to refuse the next <see cref="Count"/> check-ins delivered to it, or, with null, only to say how many
    /// it has refused.
    /// The world fails each of those deliveries without deciding it, as a world that can't be reached would, so that a test can see the
    /// player's actor deliver its check-in again.
    /// The world answers with <see cref="InternalWorldDevRefuseCheckInsResponse"/>.
    /// Only enabled if the environment has development features enabled.
    /// </summary>
    [MetaMessage(MessageCodes.InternalWorldDevRefuseCheckInsRequest, MessageDirection.ServerInternal)]
    public class InternalWorldDevRefuseCheckInsRequest : EntityAskRequest<InternalWorldDevRefuseCheckInsResponse>
    {
        public int? Count { get; private set; }

        InternalWorldDevRefuseCheckInsRequest() { }

        public InternalWorldDevRefuseCheckInsRequest(int? count)
        {
            Count = count;
        }
    }

    /// <summary>
    /// The world's answer to <see cref="InternalWorldDevRefuseCheckInsRequest"/>: how many more check-ins it will refuse, and how many it
    /// has refused since it was last asked to.
    /// </summary>
    [MetaMessage(MessageCodes.InternalWorldDevRefuseCheckInsResponse, MessageDirection.ServerInternal)]
    public class InternalWorldDevRefuseCheckInsResponse : EntityAskResponse
    {
        /// <summary>Why nothing changed, or null.</summary>
        public string Refusal    { get; private set; }
        public int    Remaining  { get; private set; }
        public int    NumRefused { get; private set; }

        InternalWorldDevRefuseCheckInsResponse() { }

        public InternalWorldDevRefuseCheckInsResponse(string refusal, int remaining, int numRefused)
        {
            Refusal    = refusal;
            Remaining  = remaining;
            NumRefused = numRefused;
        }
    }

    public sealed partial class WorldActor
    {
        /// <summary>
        /// How long a hold of the world's check-outs keeps the world running at most
        /// (<see cref="HandleInternalWorldDevHoldCheckOutsRequest"/>).
        /// After that, an empty world stops as usual, and its next start gives back what it has in custody.
        /// </summary>
        static readonly TimeSpan CheckOutHoldMaxAwake = TimeSpan.FromMinutes(5);

        /// <summary>True while the development hook holds the world's check-outs back (<see cref="CheckOut"/>).</summary>
        bool _checkOutsHeld;

        /// <summary>
        /// Keeps the world running while a hold request holds its check-outs, because the hold lives only on the actor and would end with
        /// it.
        /// Null unless a hold request holds the check-outs.
        /// </summary>
        Wakelock _checkOutHoldWakelock;

        /// <summary>How many check-outs the world held back since its check-outs were last held.</summary>
        int _numCheckOutsHeldBack;

        /// <summary>
        /// For testing (<see cref="InternalWorldDevCheckOutHoldRequest"/>): holds the world's check-outs back from now on, or lets them go
        /// again.
        /// <list type="bullet">
        /// <item>While the check-outs are held, the world gives nothing back, however it is asked to (a session ending, a player's
        /// request, its periodic retries), and counts each check-out that it held back.
        /// It keeps running meanwhile, for <see cref="CheckOutHoldMaxAwake"/> at most.</item>
        /// <item>Letting them go gives back at once the belongings of every player who has neither a session nor a place here.</item>
        /// </list>
        /// The hold lives on the actor, so it ends when the actor stops.
        /// </summary>
        [EntityAskHandler]
        InternalWorldDevCheckOutHoldResponse HandleInternalWorldDevHoldCheckOutsRequest(InternalWorldDevCheckOutHoldRequest request)
        {
            if (Model == null)
                throw new InternalEntityAskNotSetUpRefusal();
            if (!RuntimeOptionsRegistry.Instance.GetCurrent<EnvironmentOptions>().EnableDevelopmentFeatures)
                return new InternalWorldDevCheckOutHoldResponse("Development features are off in this environment.", _checkOutsHeld, _numCheckOutsHeldBack);

            if (request.Hold == true && !_checkOutsHeld)
            {
                try
                {
                    _checkOutHoldWakelock = CreateWakelock(CheckOutHoldMaxAwake);
                }
                catch (EntityAlreadyShuttingDownException)
                {
                    return new InternalWorldDevCheckOutHoldResponse("The world is stopping. Try again.", _checkOutsHeld, _numCheckOutsHeldBack);
                }
                _checkOutsHeld        = true;
                _numCheckOutsHeldBack = 0;
                _log.Warning("Holding the world's check-outs back, for testing");
            }
            else if (request.Hold == false && _checkOutsHeld)
            {
                _checkOutsHeld = false;
                _checkOutHoldWakelock?.Dispose();
                _checkOutHoldWakelock = null;
                _log.Warning("Letting the world's check-outs go again, after holding back {NumHeldBack}", _numCheckOutsHeldBack);
                CheckOutUnattended("check-outs are no longer held");
            }
            return new InternalWorldDevCheckOutHoldResponse(null, _checkOutsHeld, _numCheckOutsHeldBack);
        }

        /// <summary>
        /// How long a request to refuse check-ins lasts at most, and keeps the world running meanwhile
        /// (<see cref="HandleInternalWorldDevRefuseCheckInsRequest"/>).
        /// </summary>
        static readonly TimeSpan CheckInRefusalMaxDuration = TimeSpan.FromMinutes(5);

        /// <summary>How many more check-ins the development hook has asked the world to refuse (<see cref="RefuseCheckInForTesting"/>).</summary>
        int _checkInsToRefuse;

        /// <summary>When the development hook's request to refuse check-ins lapses, whatever is left of it.</summary>
        DateTime _refuseCheckInsUntil;

        /// <summary>How many check-ins the world has refused since the development hook last asked it to.</summary>
        int _numCheckInsRefused;

        /// <summary>
        /// Keeps the world running while a request to refuse check-ins is on, because the request, and its count of refusals, live only on
        /// the actor and would end with it.
        /// </summary>
        Wakelock _checkInRefusalWakelock;

        /// <summary>
        /// For testing (<see cref="InternalWorldDevRefuseCheckInsRequest"/>): the world refuses the next check-ins delivered to it, as many
        /// as asked, without deciding them (<see cref="RefuseCheckInForTesting"/>).
        /// Each refused delivery fails at the player's actor as a world that can't be reached would, so the player's actor delivers the
        /// check-in again at its next periodic retry.
        /// <para>
        /// The request replaces any earlier one, and a count of 0 ends it.
        /// It keeps the world running until it is ended, or for <see cref="CheckInRefusalMaxDuration"/> at most, when it lapses.
        /// So a test can ask for it before a player joins, and read how many check-ins were refused once the player is in.
        /// It lives on the actor, so it also ends if the actor stops.
        /// </para>
        /// </summary>
        [EntityAskHandler]
        InternalWorldDevRefuseCheckInsResponse HandleInternalWorldDevRefuseCheckInsRequest(InternalWorldDevRefuseCheckInsRequest request)
        {
            if (Model == null)
                throw new InternalEntityAskNotSetUpRefusal();
            if (!RuntimeOptionsRegistry.Instance.GetCurrent<EnvironmentOptions>().EnableDevelopmentFeatures)
                return new InternalWorldDevRefuseCheckInsResponse("Development features are off in this environment.", CheckInsToRefuse, _numCheckInsRefused);

            if (request.Count is int count)
            {
                _checkInRefusalWakelock?.Dispose();
                _checkInRefusalWakelock = null;
                if (count > 0)
                {
                    try
                    {
                        _checkInRefusalWakelock = CreateWakelock(CheckInRefusalMaxDuration);
                    }
                    catch (EntityAlreadyShuttingDownException)
                    {
                        return new InternalWorldDevRefuseCheckInsResponse("The world is stopping. Try again.", 0, _numCheckInsRefused);
                    }
                }
                _checkInsToRefuse    = Math.Max(count, 0);
                _refuseCheckInsUntil = DateTime.UtcNow + CheckInRefusalMaxDuration;
                _numCheckInsRefused  = 0;
                if (_checkInsToRefuse > 0)
                    _log.Warning("Refusing the next {Count} check-ins delivered to the world, for testing", _checkInsToRefuse);
                else
                    _log.Warning("No longer refusing check-ins delivered to the world");
            }
            return new InternalWorldDevRefuseCheckInsResponse(null, CheckInsToRefuse, _numCheckInsRefused);
        }

        /// <summary>How many more check-ins the world refuses, now that the request may have lapsed.</summary>
        int CheckInsToRefuse => DateTime.UtcNow < _refuseCheckInsUntil ? _checkInsToRefuse : 0;

        /// <summary>
        /// Returns whether the world refuses <paramref name="checkIn"/> without deciding it, because the development hook asked it to
        /// (<see cref="HandleInternalWorldDevRefuseCheckInsRequest"/>), and counts it if so.
        /// </summary>
        bool RefuseCheckInForTesting(CheckIn checkIn)
        {
            if (CheckInsToRefuse == 0)
                return false;
            _checkInsToRefuse--;
            _numCheckInsRefused++;
            _log.Warning("Refusing {CheckIn} without deciding it, for testing; {Remaining} more to refuse", checkIn, _checkInsToRefuse);
            return true;
        }

        /// <summary>
        /// For testing (<see cref="InternalWorldDevRemoveRowRequest"/>): stops the world, and deletes its database row as it stops
        /// (<c>RequestShutdownAndEntityDeletion</c>), along with the players' belongings that it has in custody.
        /// Its check-outs are held back from now on, as by <see cref="HandleInternalWorldDevHoldCheckOutsRequest"/>, so that nothing it
        /// handles before it stops gives any belongings back.
        /// </summary>
        [EntityAskHandler]
        InternalWorldDevRemoveRowResponse HandleInternalWorldDevRemoveRowRequest(InternalWorldDevRemoveRowRequest _)
        {
            if (Model == null)
                throw new InternalEntityAskNotSetUpRefusal();
            if (!RuntimeOptionsRegistry.Instance.GetCurrent<EnvironmentOptions>().EnableDevelopmentFeatures)
                return new InternalWorldDevRemoveRowResponse("Development features are off in this environment.", 0);
            int numInSession = _admissions.NumPlayersInSession;
            if (numInSession > 0)
                return new InternalWorldDevRemoveRowResponse(FormattableString.Invariant($"{numInSession} players are in the world, or on their way in. Remove its row once they have left."), 0);

            int numInCustody = Model.Custody.ByPlayer.Count;
            _checkOutsHeld = true;
            _log.Warning("Removing the world's row, for testing: the world stops, and the belongings of {NumInCustody} players that it has in custody go with it", numInCustody);
            RequestShutdownAndEntityDeletion();
            return new InternalWorldDevRemoveRowResponse(null, numInCustody);
        }

        /// <summary>
        /// For testing (<see cref="InternalWorldDevCrashRequest"/>): answers, then crashes the actor, as an unexpected error would.
        /// The crash is an exception thrown from work queued on the actor (<c>EnqueueOnActorContext</c>), whose exceptions crash the actor.
        /// The actor then stops without <c>OnShutdown</c>, so with no final save, and the shard logs the crash.
        /// Whatever the world did since its last save is lost, and its next start, at the next message for it, is from that save.
        /// </summary>
        [EntityAskHandler]
        InternalWorldDevCrashResponse HandleInternalWorldDevCrashRequest(InternalWorldDevCrashRequest _)
        {
            if (Model == null)
                throw new InternalEntityAskNotSetUpRefusal();
            if (!RuntimeOptionsRegistry.Instance.GetCurrent<EnvironmentOptions>().EnableDevelopmentFeatures)
                return new InternalWorldDevCrashResponse("Development features are off in this environment.", 0, 0);

            int numPlayers   = _admissions.NumPlayersInSession;
            int numInCustody = Model.Custody.ByPlayer.Count;
            _log.Warning("Crashing the world, for testing: {NumPlayers} players have sessions in it, and it has the belongings of {NumInCustody} players in custody", numPlayers, numInCustody);
            EnqueueOnActorContext(CrashForTesting);
            return new InternalWorldDevCrashResponse(null, numPlayers, numInCustody);
        }

        static void CrashForTesting() => throw new InvalidOperationException("The world crashed on purpose, for testing (the admin API's development crash)");
    }
}
