using Game.Logic;
using Game.Server.Player;
using Metaplay.Core.Model;
using System;
using System.Collections.Generic;

namespace Game.Server.Custody
{
    /// <summary>
    /// The custody actions that the player's actor has queued, but that haven't run on the server's model yet.
    /// <para>
    /// Background:<br/>
    /// The actor queues custody actions as synchronized server actions (<see href="https://docs.metaplay.io/game-server-programming/custom-server-logic"/>).
    /// An important characteristic of a synchronized server action is that although it's issued by the server,
    /// that issuance merely enqueues it, and it's up to the client to place it on the PlayerModel's timeline.
    /// This means the action runs on the server only some time after it has issued it;
    /// it does not immediately mutate the server's PlayerModel.
    /// If no client is connected, the server doesn't wait for the client, but even in this case
    /// there is a small delay before the action is executed.
    /// </para>
    /// <para>
    /// However, for the custody actions, we want the player actor to remember what actions it has queued,
    /// because those queued actions can have an effect on the actor's further operations
    /// even before the action has been executed.
    /// Effectively, in some aspects, we want the actor to behave as if the action took place immediately;
    /// this requires some ad hoc logic of tracking the pending actions and not looking only at PlayerModel.
    /// </para>
    /// <para>
    /// There are three kinds:
    /// <list type="bullet">
    /// <item>The check-in itself (<see cref="PlayerCheckIn"/>).
    /// While it is queued, the player can't go into another world, although the model still shows the belongings at home. See <see cref="PlayerActor.IsHomeForJoin"/>.</item>
    /// <item>Actions that settle the player's check-in: the one that acts on the world's answer (<see cref="PlayerResolveCheckIn"/>),
    /// and the one that takes the check-out of the same stay (<see cref="PlayerAcceptCheckOut"/>).
    /// While one is queued, the check-in isn't delivered again (<see cref="PlayerCustodyRules.TryGetCheckInToDeliver"/>).</item>
    /// <item>"Homecomings", the actions that bring the belongings home: taking a check-out, acting on an answer that turned the
    /// check-in away, and an operator's release (<see cref="PlayerReleaseFromCustody"/>). A homecoming settles the check-in too.
    /// While one is queued, the actor counts the stay as ended (<see cref="PlayerCustodyRules.TryGetCustodianWorld"/>).
    /// So it refuses another copy of a check-out it already took, and it doesn't wake the custodian world.</item>
    /// </list>
    /// </para>
    /// <para>
    /// The player's actor keeps this in memory, without saving it.
    /// That is enough, because the SDK runs the actions that the actor has queued when a session starts or ends, and runs those saved
    /// with a model when it loads the model, before the actor handles any messages.
    /// </para>
    /// </summary>
    public sealed class PendingCustodyActions
    {
        /// <summary>
        /// A queued action, for the stay that <see cref="Token"/> identifies.
        /// <see cref="IsHomecoming"/> says whether it brings the belongings home.
        /// </summary>
        readonly record struct Queued(PlayerSynchronizedServerAction Action, CustodyToken Token, bool IsHomecoming);

        /// <summary>The check-in that the actor has queued, or null if none is queued.</summary>
        PlayerSynchronizedServerAction _queuedCheckIn;

        /// <summary>
        /// The settling actions the actor has queued.
        /// "Settling" here means those that can settle a check-in;
        /// this includes the check-in answers, the check-outs and the operator's releases.
        /// </summary>
        readonly List<Queued> _queuedSettling = new List<Queued>();

        /// <summary>Returns whether the actor has queued a check-in that hasn't run on the server's model yet.</summary>
        public bool IsCheckInQueued => _queuedCheckIn != null;

        /// <summary>Call this when the actor has queued <paramref name="checkIn"/>, a <see cref="PlayerCheckIn"/>.</summary>
        public void OnCheckInQueued(PlayerSynchronizedServerAction checkIn) => _queuedCheckIn = checkIn;

        /// <summary>
        /// Call this when the actor has queued <paramref name="action"/>, which settles the check-in of the stay that
        /// <paramref name="token"/> identifies, but doesn't bring the belongings back home.
        /// <para>
        /// This is used when a check-in is:
        /// <list type="bullet">
        /// <item>Accepted by the world (the usual case). The belongings remain in the world's custody until check-out.</item>
        /// <item>Or rejected as stale by the world. Because it's stale, this check-in's belongings are ignored.</item>
        /// </list>
        /// </para>
        /// </summary>
        public void OnCheckInSettlingQueued(PlayerSynchronizedServerAction action, CustodyToken token)
            => _queuedSettling.Add(new Queued(action, token, IsHomecoming: false));

        /// <summary>
        /// Call this when the actor has queued <paramref name="action"/>, which brings home the belongings of the stay that
        /// <paramref name="token"/> identifies, and also settles that stay's check-in (if any).
        /// <para>
        /// The action may be a check-out (the usual case), a rejected check-in, or an operator's release.
        /// </para>
        /// </summary>
        public void OnHomecomingQueued(PlayerSynchronizedServerAction action, CustodyToken token)
            => _queuedSettling.Add(new Queued(action, token, IsHomecoming: true));

        /// <summary>
        /// Call this when <paramref name="action"/> has run on the server's model, whether it succeeded or not.
        /// It is no longer pending.
        /// </summary>
        public void OnAfterAction(ModelAction action)
        {
            _queuedSettling.RemoveAll(queued => ReferenceEquals(queued.Action, action));
            if (ReferenceEquals(_queuedCheckIn, action))
                _queuedCheckIn = null;
        }

        /// <summary>Returns whether a queued action settles the check-in of the stay that <paramref name="token"/> identifies.</summary>
        public bool Settles(CustodyToken token) => token != null && _queuedSettling.Exists(queued => queued.Token == token);

        /// <summary>
        /// Returns whether a queued action brings home the belongings of the stay that <paramref name="token"/> identifies.
        /// </summary>
        public bool BringsHome(CustodyToken token) => token != null && _queuedSettling.Exists(queued => queued.IsHomecoming && queued.Token == token);
    }
}
