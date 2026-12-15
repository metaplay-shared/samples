using Metaplay.Core;
using Metaplay.Core.Model;
using Metaplay.Core.Serialization;
using System.Collections.Generic;

namespace Game.Logic
{
    /// <summary>
    /// A world action that may change players' belongings in custody (<see cref="CustodyRules"/>), on the server's copy and on each
    /// owner's copy alike.
    /// Used for a debug check:
    /// After such an action succeeds, the world's actor checks that the owners' copies still match the server's, where that debug
    /// check is on (<see cref="WorldCheckOwnBelongingsInCustody"/>).
    /// </summary>
    public interface IBelongingsInCustodyAction
    {
        /// <summary>Returns the players whose belongings in custody the action may change.</summary>
        IEnumerable<EntityId> GetOwnersOfBelongingsInCustody();
    }

    // ---- The player's side ----

    /// <summary>
    /// Checks the player's belongings in to the world that made <see cref="Token"/>: all of them leave home, in a check-in
    /// (<see cref="CustodyRules"/> explains how custody works).
    /// The player's actor issues this as the player's session goes into the world, after the world has given the player a place.
    /// Once the action has run, the actor delivers the check-in to the world.
    /// <para>
    /// The action starts a new stay in the player's custody (<see cref="PlayerCustody.Start"/>), which records:
    /// <list type="bullet">
    /// <item>the custody token that the world made for the join, and the world's name;</item>
    /// <item>the check-in, until the world has answered it;</item>
    /// <item>a copy of the belongings that went, as the mirror.</item>
    /// </list>
    /// </para>
    /// </summary>
    [ModelAction(ActionCodes.PlayerCheckIn)]
    public class PlayerCheckIn : PlayerSynchronizedServerAction
    {
        /// <summary>
        /// The world's name, as the world gave it in its join response.
        /// The player keeps copies of it (<see cref="PlayerCustody.WorldName"/>, <see cref="WorldToRejoin.WorldName"/>).
        /// </summary>
        public string       WorldName { get; private set; }

        public CustodyToken Token     { get; private set; }

        PlayerCheckIn() { }

        public PlayerCheckIn(string worldName, CustodyToken token)
        {
            WorldName = worldName;
            Token     = token;
        }

        public override MetaActionResult Execute(PlayerModel player, bool commit)
        {
            if (Token == null || Token.PlayerId != player.PlayerId)
                return ActionResults.InvalidCustodyToken;
            if (!Token.WorldId.IsOfKind(EntityKindGame.World))
                return ActionResults.InvalidWorldId;
            if (!player.Custody.IsHome)
                return ActionResults.BelongingsAway;

            if (commit)
            {
                Belongings belongings = player.TakeBelongings();
                Belongings mirror     = MetaSerialization.CloneTagged(belongings, MetaSerializationFlags.IncludeAll, player.LogicVersion, player.GameConfig);
                player.Custody.Start(Token, WorldName, belongings, mirror, player.CurrentTime);
                player.WorldToRejoin = new WorldToRejoin(Token.WorldId, WorldName);
            }
            return MetaActionResult.Success;
        }
    }

    /// <summary>
    /// Acts on the world's answer to the player's check-in: the check-in is cleared from the player's custody, and if the world turned
    /// it away, the belongings it carried come home (<see cref="CustodyRules.OnCheckInAnswered"/>).
    /// The player's actor issues this when the answer arrives (<c>PlayerActor.ResolveCheckIn</c>).
    /// <para>
    /// It changes nothing if the check-in has already been settled, by an earlier copy of the same answer or by the check-out of the
    /// same stay.
    /// </para>
    /// </summary>
    [ModelAction(ActionCodes.PlayerResolveCheckIn)]
    public class PlayerResolveCheckIn : PlayerSynchronizedServerAction
    {
        public CustodyToken   Token   { get; private set; }
        public CheckInOutcome Outcome { get; private set; }

        PlayerResolveCheckIn() { }

        public PlayerResolveCheckIn(CustodyToken token, CheckInOutcome outcome)
        {
            Token   = token;
            Outcome = outcome;
        }

        public override MetaActionResult Execute(PlayerModel player, bool commit)
        {
            CheckIn checkIn = player.Custody.CheckIn;
            if (checkIn == null || checkIn.Token != Token)
                return ActionResults.CheckInNotPending;

            if (commit)
            {
                int numLost = CustodyRules.OnCheckInAnswered(player, checkIn, Outcome);
                if (numLost > 0)
                    player.Log.Error("Giving back {CheckIn} lost {NumLost}: the inventory is full", checkIn, numLost);
            }
            return MetaActionResult.Success;
        }
    }

    /// <summary>
    /// Brings the player's belongings home from a check-out that the player took (<see cref="CustodyRules.AcceptCheckOut"/>).
    /// This also settles the player's check-in of the same stay, if it is still unanswered.
    /// <para>
    /// The player's actor decides whether to take a check-out as soon as it arrives, by its custody token
    /// (<c>PlayerActor.HandleInternalCheckOutRequest</c>),
    /// and issues this action only for one that it took.
    /// The action runs on the server's model only after the actor has answered the world, and a round trip after that while the player
    /// has a session.
    /// So the actor counts the stay as ended from the moment it takes the check-out, and refuses any further copy of it.
    /// </para>
    /// <para>
    /// The action is refused, and changes nothing, unless the player's custody is still the stay that the check-out ends.
    /// So if it runs twice, it still brings the belongings home only once.
    /// Items that don't fit (<see cref="Inventory.MaxCount"/>) are lost, and logged.
    /// </para>
    /// </summary>
    [ModelAction(ActionCodes.PlayerAcceptCheckOut)]
    public class PlayerAcceptCheckOut : PlayerSynchronizedServerAction
    {
        public CheckOut CheckOut { get; private set; }

        PlayerAcceptCheckOut() { }

        public PlayerAcceptCheckOut(CheckOut checkOut)
        {
            CheckOut = checkOut;
        }

        public override MetaActionResult Execute(PlayerModel player, bool commit)
        {
            if (!player.Custody.IsCurrent(CheckOut.Token))
                return ActionResults.CustodyNotCurrent;
            if (commit)
            {
                int numLost = CustodyRules.AcceptCheckOut(player, CheckOut);
                if (numLost > 0)
                    player.Log.Error("Checking out {CheckOut} lost {NumLost}: the inventory is full", CheckOut, numLost);
            }
            return MetaActionResult.Success;
        }
    }

    /// <summary>
    /// Updates the player's mirror (<see cref="PlayerCustody.BelongingsMirror"/>) after the custodian world has saved:
    /// from now on, the mirror shows <see cref="Belongings"/>, as of <see cref="AsOf"/>.
    /// The player's actor issues this when the world tells it what the save had in custody, for the stay that the actor knows the world
    /// has in custody.
    /// </summary>
    [ModelAction(ActionCodes.PlayerSetCustodyMirror)]
    public class PlayerSetCustodyMirror : PlayerSynchronizedServerAction
    {
        public CustodyToken Token      { get; private set; }
        public MetaTime     AsOf       { get; private set; }
        public Belongings   Belongings { get; private set; }

        PlayerSetCustodyMirror() { }

        public PlayerSetCustodyMirror(CustodyToken token, MetaTime asOf, Belongings belongings)
        {
            Token      = token;
            AsOf       = asOf;
            Belongings = belongings;
        }

        public override MetaActionResult Execute(PlayerModel player, bool commit)
        {
            if (player.Custody.Token != Token)
                return ActionResults.CustodyNotCurrent;
            if (commit)
                player.Custody.RefreshMirror(AsOf, MetaSerialization.CloneTagged(Belongings, MetaSerializationFlags.IncludeAll, player.LogicVersion, player.GameConfig));
            return MetaActionResult.Success;
        }
    }

    /// <summary>
    /// An operator's "release": brings home the belongings that a world had in custody, when that world no longer exists and so can never
    /// check them out.
    /// What comes home is the mirror, merged with whatever is at home (<see cref="Belongings.MergeIn"/>), and the custody ends.
    /// The mirror is as of the world's last save, which is all that is left of the belongings.
    /// <para>
    /// The player's actor issues this once it has checked that the world is gone, and counts the stay as ended from then on
    /// (<c>PlayerCustodyRules.TryGetCustodianWorld</c>).
    /// The action is refused unless the player's custody is still the stay of <see cref="Token"/>,
    /// so if it runs twice, it still gives the belongings back only once.
    /// </para>
    /// </summary>
    [ModelAction(ActionCodes.PlayerReleaseFromCustody)]
    public class PlayerReleaseFromCustody : PlayerSynchronizedServerAction
    {
        public CustodyToken Token { get; private set; }

        PlayerReleaseFromCustody() { }

        public PlayerReleaseFromCustody(CustodyToken token)
        {
            Token = token;
        }

        public override MetaActionResult Execute(PlayerModel player, bool commit)
        {
            PlayerCustody custody = player.Custody;
            if (custody.BelongingsMirror == null || !custody.IsCurrent(Token))
                return ActionResults.CustodyNotCurrent;
            if (commit)
            {
                int numLost = player.Belongings.MergeIn(custody.BelongingsMirror);
                custody.End();
                if (numLost > 0)
                    player.Log.Error("Releasing the belongings {WorldId} had in custody lost {NumLost}: the inventory is full", Token.WorldId, numLost);
            }
            return MetaActionResult.Success;
        }
    }

    // ---- The world's side ----

    /// <summary>
    /// Gives the belongings in custody of <see cref="PlayerId"/> back, in a check-out.
    /// <list type="bullet">
    /// <item>On the server's copy, the belongings in custody are removed, and a check-out is added to <see cref="WorldModel.CheckOuts"/>.
    /// The check-out carries a copy of the belongings, and the custody token.
    /// The world's actor saves it, and then delivers it.</item>
    /// <item>On the owner's client, the belongings in custody are removed from its private state.</item>
    /// </list>
    /// The world's actor issues this when the player no longer has a session in the world.
    /// </summary>
    [ModelAction(ActionCodes.WorldCheckOut)]
    public class WorldCheckOut : WorldServerAction
    {
        public EntityId PlayerId { get; private set; }

        WorldCheckOut() { }

        public WorldCheckOut(EntityId playerId)
        {
            PlayerId = playerId;
        }

        public override MetaActionResult InvokeExecute(WorldModel model, bool commit)
        {
            BelongingsInCustody inCustody = model.Custody.ByPlayer.GetValueOrDefault(PlayerId);
            if (inCustody == null)
                return model.IsServerCopy ? ActionResults.BelongingsNotInCustody : MetaActionResult.Success;

            if (commit)
            {
                model.Custody.ByPlayer.Remove(PlayerId);
                if (model.IsServerCopy)
                    model.CheckOuts.Add(new CheckOut(inCustody.Token, MetaSerialization.CloneTagged(inCustody.Belongings, MetaSerializationFlags.IncludeAll, model.LogicVersion, model.GameConfig)));
            }
            return MetaActionResult.Success;
        }
    }

    /// <summary>
    /// Sets the owner's private copy of its belongings in custody to <see cref="InCustody"/>, or removes it if that is null.
    /// The world's actor sends this only to the owner's client, at check-in.
    /// </summary>
    [ModelAction(ActionCodes.WorldSetOwnBelongingsInCustody)]
    public class WorldSetOwnBelongingsInCustody : WorldServerAction
    {
        public EntityId            PlayerId  { get; private set; }
        public BelongingsInCustody InCustody { get; private set; }

        WorldSetOwnBelongingsInCustody() { }

        public WorldSetOwnBelongingsInCustody(EntityId playerId, BelongingsInCustody inCustody)
        {
            PlayerId  = playerId;
            InCustody = inCustody;
        }

        public override MetaActionResult InvokeExecute(WorldModel model, bool commit)
        {
            if (commit)
            {
                if (InCustody != null)
                    model.Custody.ByPlayer[PlayerId] = MetaSerialization.CloneTagged(InCustody, MetaSerializationFlags.IncludeAll, model.LogicVersion, model.GameConfig);
                else
                    model.Custody.ByPlayer.Remove(PlayerId);
            }
            return MetaActionResult.Success;
        }
    }

    /// <summary>
    /// A debug check that the owner's private copy of its belongings in custody still matches the server's copy.
    /// <see cref="Expected"/> is the checksum of the server's copy.
    /// <para>
    /// The belongings in custody are left out of the model's SDK-checked checksums, so without this check, nothing would notice if the owner's copy
    /// "drifted", i.e. came to differ from the server's.
    /// When the owner's checksum differs, the client listener hears of it (<see cref="IWorldModelClientListener.OnCustodyDrift"/>).
    /// A drift is a bug, so the client then ends its session with an error.
    /// </para>
    /// </summary>
    [ModelAction(ActionCodes.WorldCheckOwnBelongingsInCustody)]
    public class WorldCheckOwnBelongingsInCustody : WorldServerAction
    {
        public EntityId PlayerId { get; private set; }
        public uint     Expected { get; private set; }

        WorldCheckOwnBelongingsInCustody() { }

        public WorldCheckOwnBelongingsInCustody(EntityId playerId, uint expected)
        {
            PlayerId = playerId;
            Expected = expected;
        }

        public override MetaActionResult InvokeExecute(WorldModel model, bool commit)
        {
            if (commit)
            {
                BelongingsInCustody inCustody = model.Custody.ByPlayer.GetValueOrDefault(PlayerId);
                uint                own       = ChecksumUtil.ComputeHashForMetaSerialized(inCustody, MetaSerializationFlags.ComputeChecksum, model.LogicVersion);
                if (own != Expected)
                    model.ClientListener.OnCustodyDrift(PlayerId, own, Expected);
            }
            return MetaActionResult.Success;
        }
    }
}
