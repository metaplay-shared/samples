using Game.Logic;
using Metaplay.Cloud.Application;
using Metaplay.Cloud.Entity;
using Metaplay.Cloud.RuntimeOptions;
using Metaplay.Core;
using System;

namespace Game.Server.Player
{
    /// <summary>
    /// For testing: asks the player's actor to refuse the next <see cref="Count"/> check-outs delivered to it, or, with null, only to
    /// say how many it has refused.
    /// The actor fails each of those deliveries without deciding it, as a player's actor that can't be reached would, so that a test can
    /// see the world deliver its check-out again.
    /// The actor answers with <see cref="InternalPlayerDevRefuseCheckOutsResponse"/>.
    /// The admin API sends this only where the environment's development features are on, and the actor checks that again.
    /// </summary>
    [MetaMessage(MessageCodes.InternalPlayerDevRefuseCheckOutsRequest, MessageDirection.ServerInternal)]
    public class InternalPlayerDevRefuseCheckOutsRequest : EntityAskRequest<InternalPlayerDevRefuseCheckOutsResponse>
    {
        public int? Count { get; private set; }

        InternalPlayerDevRefuseCheckOutsRequest() { }

        public InternalPlayerDevRefuseCheckOutsRequest(int? count)
        {
            Count = count;
        }
    }

    /// <summary>
    /// The player's actor's answer to <see cref="InternalPlayerDevRefuseCheckOutsRequest"/>: how many more check-outs it will refuse, and
    /// how many it has refused since it was last asked to.
    /// </summary>
    [MetaMessage(MessageCodes.InternalPlayerDevRefuseCheckOutsResponse, MessageDirection.ServerInternal)]
    public class InternalPlayerDevRefuseCheckOutsResponse : EntityAskResponse
    {
        /// <summary>Why nothing changed, or null.</summary>
        public string Refusal    { get; private set; }
        public int    Remaining  { get; private set; }
        public int    NumRefused { get; private set; }

        InternalPlayerDevRefuseCheckOutsResponse() { }

        public InternalPlayerDevRefuseCheckOutsResponse(string refusal, int remaining, int numRefused)
        {
            Refusal    = refusal;
            Remaining  = remaining;
            NumRefused = numRefused;
        }
    }

    /// <summary>
    /// For testing: asks the player's actor to crash, as an unexpected error would, so that a test can see that a crash loses nothing
    /// that the actor has handed on, and duplicates nothing.
    /// The actor answers with <see cref="InternalPlayerDevCrashResponse"/>, and crashes right after, with no final save, so its next start
    /// is from its last save.
    /// The admin API sends this only where the environment's development features are on, and the actor checks that again.
    /// </summary>
    [MetaMessage(MessageCodes.InternalPlayerDevCrashRequest, MessageDirection.ServerInternal)]
    public class InternalPlayerDevCrashRequest : EntityAskRequest<InternalPlayerDevCrashResponse>
    {
    }

    /// <summary>The player's actor's answer to <see cref="InternalPlayerDevCrashRequest"/>: why it refused, or null if it crashes.</summary>
    [MetaMessage(MessageCodes.InternalPlayerDevCrashResponse, MessageDirection.ServerInternal)]
    public class InternalPlayerDevCrashResponse : EntityAskResponse
    {
        public string Refusal { get; private set; }

        InternalPlayerDevCrashResponse() { }

        public InternalPlayerDevCrashResponse(string refusal)
        {
            Refusal = refusal;
        }
    }

    /// <summary>
    /// The player's actor's development hooks, for the E2E tests of custody's deliveries.
    /// The admin API's player development endpoints call them (<c>PlayerDevelopmentController</c>), and they are refused where the
    /// environment's development features are off.
    /// </summary>
    public sealed partial class PlayerActor
    {
        /// <summary>
        /// How long a request to refuse check-outs lasts at most, and keeps the player's actor running meanwhile
        /// (<see cref="HandleInternalPlayerDevRefuseCheckOutsRequest"/>).
        /// </summary>
        static readonly TimeSpan CheckOutRefusalMaxDuration = TimeSpan.FromMinutes(5);

        /// <summary>How many more check-outs the development hook has asked the actor to refuse (<see cref="RefuseCheckOutForTesting"/>).</summary>
        int _checkOutsToRefuse;

        /// <summary>When the development hook's request to refuse check-outs lapses, whatever is left of it.</summary>
        DateTime _refuseCheckOutsUntil;

        /// <summary>How many check-outs the actor has refused since the development hook last asked it to.</summary>
        int _numCheckOutsRefused;

        /// <summary>
        /// Keeps the actor running while a request to refuse check-outs is on, because the request, and its count of refusals, live only
        /// on the actor and would end with it.
        /// </summary>
        Wakelock _checkOutRefusalWakelock;

        static bool DevelopmentFeaturesEnabled => RuntimeOptionsRegistry.Instance.GetCurrent<EnvironmentOptions>().EnableDevelopmentFeatures;

        /// <summary>
        /// For testing (<see cref="InternalPlayerDevRefuseCheckOutsRequest"/>): the actor refuses the next check-outs delivered to it, as
        /// many as asked, without deciding them (<see cref="RefuseCheckOutForTesting"/>).
        /// Each refused delivery fails at the world as a player's actor that can't be reached would, so the world delivers the check-out
        /// again at its next periodic retry.
        /// <para>
        /// The request replaces any earlier one, and a count of 0 ends it.
        /// It keeps the actor running until it is ended, or for <see cref="CheckOutRefusalMaxDuration"/> at most, when it lapses.
        /// It lives on the actor, so it also ends if the actor stops.
        /// </para>
        /// </summary>
        [EntityAskHandler]
        InternalPlayerDevRefuseCheckOutsResponse HandleInternalPlayerDevRefuseCheckOutsRequest(InternalPlayerDevRefuseCheckOutsRequest request)
        {
            if (!DevelopmentFeaturesEnabled)
                return new InternalPlayerDevRefuseCheckOutsResponse("Development features are off in this environment.", CheckOutsToRefuse, _numCheckOutsRefused);

            if (request.Count is int count)
            {
                _checkOutRefusalWakelock?.Dispose();
                _checkOutRefusalWakelock = null;
                if (count > 0)
                {
                    try
                    {
                        _checkOutRefusalWakelock = CreateWakelock(CheckOutRefusalMaxDuration);
                    }
                    catch (EntityAlreadyShuttingDownException)
                    {
                        return new InternalPlayerDevRefuseCheckOutsResponse("The player's actor is stopping. Try again.", 0, _numCheckOutsRefused);
                    }
                }
                _checkOutsToRefuse    = Math.Max(count, 0);
                _refuseCheckOutsUntil = DateTime.UtcNow + CheckOutRefusalMaxDuration;
                _numCheckOutsRefused  = 0;
                if (_checkOutsToRefuse > 0)
                    _log.Warning("Refusing the next {Count} check-outs delivered to the player, for testing", _checkOutsToRefuse);
                else
                    _log.Warning("No longer refusing check-outs delivered to the player");
            }
            return new InternalPlayerDevRefuseCheckOutsResponse(null, CheckOutsToRefuse, _numCheckOutsRefused);
        }

        /// <summary>How many more check-outs the actor refuses, now that the request may have lapsed.</summary>
        int CheckOutsToRefuse => DateTime.UtcNow < _refuseCheckOutsUntil ? _checkOutsToRefuse : 0;

        /// <summary>
        /// Returns whether the actor refuses <paramref name="checkOut"/> without deciding it, because the development hook asked it to
        /// (<see cref="HandleInternalPlayerDevRefuseCheckOutsRequest"/>), and counts it if so.
        /// </summary>
        bool RefuseCheckOutForTesting(CheckOut checkOut)
        {
            if (CheckOutsToRefuse == 0)
                return false;
            _checkOutsToRefuse--;
            _numCheckOutsRefused++;
            _log.Warning("Refusing {CheckOut} without deciding it, for testing; {Remaining} more to refuse", checkOut, _checkOutsToRefuse);
            return true;
        }

        /// <summary>
        /// For testing (<see cref="InternalPlayerDevCrashRequest"/>): answers, then crashes the actor, as an unexpected error would.
        /// The actor then stops with no final save, and the shard logs the crash.
        /// The player's session ends with it, and the actor's next start, at the next message for it, is from its last save.
        /// </summary>
        [EntityAskHandler]
        InternalPlayerDevCrashResponse HandleInternalPlayerDevCrashRequest(InternalPlayerDevCrashRequest _)
        {
            if (!DevelopmentFeaturesEnabled)
                return new InternalPlayerDevCrashResponse("Development features are off in this environment.");

            _log.Warning("Crashing the player's actor, for testing: {Custody}", Model.Custody);
            // An exception thrown from work queued on the actor crashes the actor.
            EnqueueOnActorContext(CrashForTesting);
            return new InternalPlayerDevCrashResponse(null);
        }

        static void CrashForTesting() => throw new InvalidOperationException("The player's actor crashed on purpose, for testing (the admin API's development crash)");
    }
}
