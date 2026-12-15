using Metaplay.Core;
using Metaplay.Core.Model;
using System;

namespace Game.Logic
{
    /// <summary>
    /// A "custody token": uniquely identifies one stay of a player's belongings in a world (<see cref="CustodyRules"/>).
    /// The world makes it when it gives the player a place for a join (<see cref="WorldCustody.NewToken"/>).
    /// The token identifies the custody in the check-in (<see cref="PlayerCheckIn"/>), in the world's custody state (<see cref="BelongingsInCustody.Token"/>),
    /// and in the check-out (<see cref="PlayerAcceptCheckOut"/>).
    /// <para>
    /// A token is made of:
    /// <list type="bullet">
    /// <item>the player whose belongings they are;</item>
    /// <item>the world that made it, which is the world that the stay is in;</item>
    /// <item>the world's "epoch" when it made the token;</item>
    /// <item>a sequence number, which grows with each new token, within an epoch.</item>
    /// </list>
    /// So two tokens are equal only if they are of the same stay of the same player in the same world.
    /// </para>
    /// <para>
    /// The epoch+seq combination guards against token reuse in case the world crashes and restarts.
    /// A new epoch (<see cref="WorldCustody.StartNewEpoch"/>) is generated every time the world actor starts.
    /// </para>
    /// </summary>
    [MetaSerializable]
    public sealed class CustodyToken : IEquatable<CustodyToken>
    {
        [MetaMember(1)] public EntityId PlayerId { get; private set; }
        [MetaMember(2)] public EntityId WorldId  { get; private set; }
        [MetaMember(3)] public long     Seq      { get; private set; }
        [MetaMember(4)] public long     Epoch    { get; private set; }

        CustodyToken() { }

        public CustodyToken(EntityId playerId, EntityId worldId, long epoch, long seq)
        {
            PlayerId = playerId;
            WorldId  = worldId;
            Epoch    = epoch;
            Seq      = seq;
        }

        /// <summary>
        /// Returns whether this token is of a stay that the same player started in the same world after the stay of
        /// <paramref name="other"/>: the world made this token in a later epoch, or later in the same epoch.
        /// Tokens of different players or different worlds are never newer than each other.
        /// </summary>
        public bool IsNewerThan(CustodyToken other)
            => other is not null && PlayerId == other.PlayerId && WorldId == other.WorldId && (Epoch > other.Epoch || (Epoch == other.Epoch && Seq > other.Seq));

        public bool Equals(CustodyToken other) => other is not null && PlayerId == other.PlayerId && WorldId == other.WorldId && Epoch == other.Epoch && Seq == other.Seq;
        public override bool Equals(object obj) => obj is CustodyToken other && Equals(other);
        public override int GetHashCode() => HashCode.Combine(PlayerId, WorldId, Epoch, Seq);
        public override string ToString() => FormattableString.Invariant($"{PlayerId}@{WorldId}#{Epoch}.{Seq}");

        public static bool operator ==(CustodyToken a, CustodyToken b) => a is null ? b is null : a.Equals(b);
        public static bool operator !=(CustodyToken a, CustodyToken b) => !(a == b);
    }

    /// <summary>
    /// A "check-in": carries the player's belongings from home into a world (<see cref="PlayerCheckIn"/>), under the stay's custody token.
    /// The player keeps the check-in, and delivers it, until the world's answer has been applied, or the check-out of the same stay has
    /// (<see cref="PlayerCustody.CheckIn"/>).
    /// If the world turns the check-in away, for example because its config doesn't have an item type that the belongings hold, the player
    /// gets back the belongings it carries.
    /// </summary>
    [MetaSerializable]
    public sealed class CheckIn
    {
        [MetaMember(1)] public CustodyToken Token      { get; private set; }
        [MetaMember(2)] public Belongings   Belongings { get; private set; }

        public EntityId PlayerId => Token.PlayerId;
        public EntityId WorldId  => Token.WorldId;

        CheckIn() { }

        public CheckIn(CustodyToken token, Belongings belongings)
        {
            Token      = token;
            Belongings = belongings;
        }

        public override string ToString() => FormattableString.Invariant($"check-in {Token} to {WorldId}: {Belongings}");
    }

    /// <summary>
    /// A "check-out": carries a player's belongings from a world back home (<see cref="WorldCheckOut"/>), under the custody token of
    /// the stay that it ends.
    /// The belongings are a copy of those that the world had in custody.
    /// The world keeps the check-out until the player answers (<see cref="WorldModel.CheckOuts"/>).
    /// The player either accepts or rejects the check-out depending on its custody record.
    /// </summary>
    [MetaSerializable]
    public sealed class CheckOut
    {
        [MetaMember(1)] public CustodyToken Token      { get; private set; }
        [MetaMember(2)] public Belongings   Belongings { get; private set; }

        public EntityId PlayerId => Token.PlayerId;
        public EntityId WorldId  => Token.WorldId;

        CheckOut() { }

        public CheckOut(CustodyToken token, Belongings belongings)
        {
            Token      = token;
            Belongings = belongings;
        }

        public override string ToString() => FormattableString.Invariant($"check-out {Token} from {WorldId}: {Belongings}");
    }

    /// <summary>How a world answered a check-in, or, when the world doesn't exist, how the player settled the check-in.</summary>
    [MetaSerializable]
    public enum CheckInOutcome
    {
        /// <summary>
        /// The world has the belongings in custody: it accepted the check-in now, or this was a copy of a check-in that it accepted before.
        /// </summary>
        Accepted       = 0,

        /// <summary>
        /// The player has neither a place reserved in the world nor a session there from the join that the check-in's custody token was made
        /// for, so the belongings come home.
        /// </summary>
        NoPlaceInWorld = 1,

        /// <summary>
        /// A late copy of an old check-in: the world knows a newer stay of the player's, one that it has in custody or is giving back,
        /// so the player moved on from this check-in long ago (<see cref="CustodyRules.DecideCheckIn"/>).
        /// The world doesn't accept it.
        /// <para>
        /// If the player still has this check-in pending, the player's saved state must have gone back in time.
        /// The player then drops the check-in without taking the belongings back, because the world may well have had them in custody.
        /// </para>
        /// </summary>
        Stale          = 2,

        /// <summary>
        /// The world doesn't exist (no database row, or never set up), so it can't have had anything in custody.
        /// The player decides this outcome itself, and the belongings come home.
        /// </summary>
        NoSuchWorld    = 3,

        /// <summary>
        /// The belongings hold something that the world's config can't represent, such as an item of a type that the config doesn't have
        /// (<see cref="Belongings.TryFindUnknownItemType"/>), so the belongings come home.
        /// <para>
        /// This happens when the world runs an older config than the player's, until the world restarts onto the new one.
        /// </para>
        /// </summary>
        UnknownItems   = 4,
    }

    public static class CheckInOutcomeExtensions
    {
        /// <summary>
        /// Returns whether the player takes back the belongings that its check-in carried, when it settles the check-in with this outcome.
        /// This is true for every refusal except <see cref="CheckInOutcome.Stale"/>.
        /// </summary>
        public static bool GivesBack(this CheckInOutcome outcome)
            => outcome == CheckInOutcome.NoPlaceInWorld || outcome == CheckInOutcome.NoSuchWorld || outcome == CheckInOutcome.UnknownItems;
    }
}
