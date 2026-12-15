using Metaplay.Core;
using Metaplay.Core.Model;
using Metaplay.Core.MultiplayerEntity;
using Metaplay.Core.Serialization;
using System;
using System.Collections.Generic;

namespace Game.Logic
{
    /// <summary>
    /// A player's belongings while a world has them in custody, because the player is in it (<see cref="CustodyRules"/>).
    /// This class keeps the player's <see cref="Belongings"/>, together with the custody's bookkeeping.
    /// <para>
    /// This object stays in the world's model; what goes home with the check-out, and what the player's mirror shows, is a copy of the
    /// belongings in it.
    /// The server's copy is the world's record of what it has in custody for the player, and the owner's client has its own copy
    /// as private state (<see cref="WorldCustody"/>). World actions change both.
    /// The belongings come in with the player's check-in (<see cref="Logic.CheckIn"/>), and go back home with the check-out
    /// (<see cref="Logic.CheckOut"/>).
    /// </para>
    /// </summary>
    [MetaSerializable]
    public sealed class BelongingsInCustody
    {
        /// <summary>
        /// The player's belongings, as the world has them in custody.
        /// They hold only item types that the world's config has, because the world refuses a check-in that holds any other
        /// (<see cref="Belongings.TryFindUnknownItemType"/>).
        /// </summary>
        [MetaMember(1)] public Belongings       Belongings  { get; private set; } = new Belongings();

        /// <summary>
        /// The custody token of the stay that these belongings in custody are part of.
        /// It is the token of the check-in that brought the belongings here.
        /// The player takes a check-out only if its token is of the player's current stay (<c>PlayerCustodyRules.DecideCheckOut</c>).
        /// </summary>
        [MetaMember(3)] public CustodyToken     Token       { get; set; }

        public BelongingsInCustody() { }

        /// <summary>Puts <paramref name="belongings"/> in custody, taking them as they are rather than copying them.</summary>
        public BelongingsInCustody(Belongings belongings)
        {
            Belongings = belongings;
        }

        public override string ToString() => Belongings.ToString();
    }

    /// <summary>
    /// The player's side of custody (<see cref="PlayerModel.Custody"/> describes it): which world, if any, has the player's
    /// belongings in custody and under which custody token, the check-in until the world has answered it, and the mirror.
    /// The custody token comes from the world, with the place that it gives the player for the join (<see cref="WorldCustody.NewToken"/>).
    /// <para>
    /// It changes only in synchronized server actions, when they run.
    /// The player's actor knows a little sooner when a stay has ended: from the moment it queues the action that brings the belongings
    /// home (<c>PlayerCustodyRules.TryGetCustodianWorld</c>).
    /// </para>
    /// <para>
    /// <b>The mirror</b> (<see cref="BelongingsMirror"/>, as of <see cref="MirrorAsOf"/>) is the player's copy of the belongings that the world has
    /// in custody.
    /// It is set at the check-in to the belongings that went, updated after each world save that changed them, and cleared when the
    /// belongings come home.
    /// Because it is updated only after a save, it never shows a change that a crash of the world could undo.
    /// Besides display and targeting, it is what an operator's release gives back when the world is gone
    /// (<see cref="PlayerReleaseFromCustody"/>).
    /// Game rules never use it, because the world's own copy is the real one.
    /// </para>
    /// </summary>
    [MetaSerializable]
    public sealed class PlayerCustody
    {
        /// <summary>
        /// The custody token of the current stay (<see cref="BelongingsInCustody.Token"/>), or null when the belongings are at home.
        /// </summary>
        [MetaMember(4)] public CustodyToken Token      { get; private set; }

        /// <summary>
        /// The custodian world's name, as the world gave it in its answer to the join, or null when the belongings are at home.
        /// The client uses it to name the clearing while the belongings are on their way back from it.
        /// <para>
        /// This is a copy, taken at the check-in.
        /// If an operator renames the world during the stay, this keeps the old name until the player's next check-in.
        /// That affects only the text shown while the belongings are on their way back, because nothing is decided by the name: the
        /// world is identified by <see cref="WorldId"/>.
        /// </para>
        /// </summary>
        [MetaMember(5)] public string       WorldName  { get; private set; }

        /// <summary>
        /// The check-in that started the current stay, until it is "settled": until the world's answer to it has been applied,
        /// or the check-out of the stay has (which proves that the world accepted it). Null otherwise.
        /// The player's actor delivers it until then.
        /// It keeps the belongings as they went, so that a refusal can give them back.
        /// </summary>
        [MetaMember(6)] public CheckIn      CheckIn    { get; set; }

        /// <summary>
        /// When the belongings were as the mirror (<see cref="BelongingsMirror"/>) shows them: the time of the check-in, or of the last world
        /// save that changed them. It is the epoch while the belongings are home, as there is no mirror then.
        /// </summary>
        [MetaMember(7)] public MetaTime     MirrorAsOf          { get; private set; } = MetaTime.Epoch;

        /// <summary>
        /// The mirror: a copy of the belongings that the world had in custody as of <see cref="MirrorAsOf"/>.
        /// Null when the belongings are at home.
        /// </summary>
        [MetaMember(8)] public Belongings   BelongingsMirror    { get; private set; }

        public PlayerCustody() { }

        /// <summary>
        /// Whether all of the player's belongings are at home: no world has them in custody, and none of them are on their way back.
        /// <para>
        /// The custody names a world from the moment the action that checks the belongings in runs (<see cref="PlayerCheckIn"/>).
        /// Only the actions that bring the belongings home clear it: a check-out that the player took, a check-in that the world turned
        /// away, and an operator's release.
        /// So when this is true, no world has the player's current belongings in custody.
        /// </para>
        /// </summary>
        public bool IsHome => Token == null;

        /// <summary>The world that has the belongings in custody, or <see cref="EntityId.None"/> when they are at home.</summary>
        public EntityId WorldId => Token?.WorldId ?? EntityId.None;

        /// <summary>
        /// Starts a new stay with <paramref name="belongings"/>, which have already left home, under <paramref name="token"/>: the custody
        /// token that the world made for the join (<see cref="WorldCustody.NewToken"/>), which also names the world.
        /// It makes a check-in that carries the belongings, and sets the mirror to <paramref name="mirror"/>, a copy of them, as of
        /// <paramref name="now"/>.
        /// Returns the check-in.
        /// </summary>
        public CheckIn Start(CustodyToken token, string worldName, Belongings belongings, Belongings mirror, MetaTime now)
        {
            Token      = token;
            WorldName  = worldName;
            CheckIn    = new CheckIn(token, belongings);
            MirrorAsOf       = now;
            BelongingsMirror = mirror;
            return CheckIn;
        }

        /// <summary>Returns whether <paramref name="token"/> is of the current stay.</summary>
        public bool IsCurrent(CustodyToken token) => token != null && token == Token;

        /// <summary>
        /// Updates the mirror after a save of the custodian world of the current stay:
        /// it had <paramref name="belongings"/> in custody as of <paramref name="asOf"/>.
        /// </summary>
        public void RefreshMirror(MetaTime asOf, Belongings belongings)
        {
            MirrorAsOf       = asOf;
            BelongingsMirror = belongings;
        }

        /// <summary>
        /// Ends the stay, because the belongings have come home.
        /// A check-in that is still pending is settled with it, and the mirror is cleared.
        /// </summary>
        public void End()
        {
            Token      = null;
            WorldName  = null;
            CheckIn    = null;
            MirrorAsOf       = MetaTime.Epoch;
            BelongingsMirror = null;
        }

        public override string ToString() => IsHome ? "home" : $"in custody of {WorldId} under {Token}{(CheckIn != null ? ", check-in pending" : "")}";
    }

    /// <summary>
    /// The players' belongings that a world has in custody (<see cref="WorldModel.Custody"/>).
    /// <para>
    /// The server's copy has everyone's, but a client's copy has only its own player's.
    /// See <see cref="ByPlayer"/> for more info.
    /// </para>
    /// <para>
    /// On the server, this also contains the state for creating new <see cref="CustodyToken"/>s.
    /// </para>
    /// </summary>
    [MetaSerializable]
    public sealed class WorldCustody
    {
        /// <summary>
        /// The belongings that the world has in custody, by player id, as this copy of the world has them.
        /// <para>
        /// <b>Note:</b> unlike a lot of other data in <see cref="WorldModel"/>,
        /// which is either always server-only or always seen by both the server and client,
        /// this is more complicated:
        /// <list type="bullet">
        /// <item>
        /// On the server, this contains every player that the world has in custody.
        /// </item>
        /// <item>
        /// On the client, this contains only the own player's state.
        /// </item>
        /// </list>
        /// The latter is the interesting part.
        /// It is achieved by <see cref="WorldModel.Custody"/> being <c>[ServerOnly]</c>,
        /// the server sending it via <see cref="WorldMemberPrivateState"/>,
        /// and also the server using <c>ExecuteActionPerMember</c> to issue <see cref="WorldSetOwnBelongingsInCustody"/>
        /// only for the player who owns those belongings.
        /// </para>
        /// <para>
        /// This also means that world actions that use this lookup must be careful
        /// to account for the possibility that, when the action is run on the client,
        /// a player may be missing from this lookup, and that does not necessarily mean
        /// that that player is not present in the world.
        /// For example, see the <see cref="WorldDropItems"/> action:
        /// the part that removes the items from the player's inventory is run only on the server
        /// and the dropping player's own client,
        /// but the part that adds the items to the ground is run by everyone.
        /// </para>
        /// <para>
        /// Finally, this is also why there's a custom debug mechanism (<see cref="WorldCheckOwnBelongingsInCustody"/>)
        /// guarding against accidental nondeterministic mutation of the player's own belongings.
        /// Normally, for parts shared by the server and the client, such guarding is done automatically by the SDK.
        /// But because <see cref="WorldModel.Custody"/> is <c>[ServerOnly]</c>, it is omitted
        /// from the SDK's checks.
        /// </para>
        /// </summary>
        [MetaMember(1)] public MetaDictionary<EntityId, BelongingsInCustody> ByPlayer { get; private set; } = new MetaDictionary<EntityId, BelongingsInCustody>();

        /// <summary>
        /// The epoch that new custody tokens are made in (<see cref="CustodyToken"/>).
        /// The world's actor starts a new one each time it takes up the model (<see cref="StartNewEpoch"/>).
        /// </summary>
        [MetaMember(3)] public long                                          Epoch    { get; private set; }

        /// <summary>The sequence number that the next custody token gets. It starts from 1 in each epoch.</summary>
        [MetaMember(4)] public long                                          NextSeq  { get; private set; } = 1;

        /// <summary>
        /// Starts a new epoch, larger than every earlier one: the current time in milliseconds, or the last epoch plus one if that is
        /// larger.
        /// The sequence number starts from 1 again.
        /// The world's actor calls this when it takes up the model.
        /// </summary>
        /// <remarks>
        /// Strictly speaking, this relies on the current time's milliseconds being larger than on the last call.
        /// Otherwise, the world actor could crash and restart before persisting its old epoch
        /// and get the same milliseconds-based epoch (which we don't want).
        /// It is technically possible for this to be violated, but very unlikely in practice.
        /// </remarks>
        public void StartNewEpoch(MetaTime now)
        {
            Epoch   = Math.Max(now.MillisecondsSinceEpoch, Epoch + 1);
            NextSeq = 1;
        }

        /// <summary>
        /// Makes a new custody token for a place that the world <paramref name="worldId"/> gives <paramref name="playerId"/> for a join.
        /// Each call makes a token that is newer than every one made before it for the same player (<see cref="CustodyToken.IsNewerThan"/>).
        /// <para>
        /// Only the server's copy makes tokens: the world's actor, for each place that it gives.
        /// The world doesn't save for a new token: the sequence number is saved with the world's next save.
        /// If the world crashes before that, its next start begins a new epoch, so no token is made twice (<see cref="CustodyToken"/>).
        /// </para>
        /// </summary>
        public CustodyToken NewToken(EntityId playerId, EntityId worldId) => new CustodyToken(playerId, worldId, Epoch, NextSeq++);
    }

    /// <summary>
    /// The part of a world that only one member's client sees: that player's belongings in custody (<see cref="WorldCustody"/>).
    /// The world sends it to a member as the member subscribes, if it has the member's belongings in custody then
    /// (<see cref="WorldModel.GetMemberPrivateState"/>).
    /// </summary>
    [MetaSerializableDerived(1)]
    public sealed class WorldMemberPrivateState : MultiplayerMemberPrivateStateBase
    {
        [MetaMember(1)] public BelongingsInCustody InCustody { get; private set; }

        WorldMemberPrivateState() { }

        public WorldMemberPrivateState(EntityId memberId, BelongingsInCustody inCustody) : base(memberId)
        {
            InCustody = inCustody;
        }

        public override void ApplyToModel(IModel model)
        {
            WorldModel world = (WorldModel)model;
            if (InCustody != null)
                world.Custody.ByPlayer[MemberId] = MetaSerialization.CloneTagged(InCustody, MetaSerializationFlags.IncludeAll, model.LogicVersion, model.GetDataResolver());
            else
                world.Custody.ByPlayer.Remove(MemberId);
        }
    }
}
