using Metaplay.Core;
using Metaplay.Core.Math;
using Metaplay.Core.Model;
using System.Collections.Generic;

namespace Game.Logic
{
    /// <summary>
    /// A player digs for treasure on the tile their character is on.
    /// Digging has some preconditions, see <see cref="TreasureRules.CheckDigger"/> and <see cref="MapLayoutInfo.IsDiggable"/>.
    /// <para>
    /// What the dig turns up is for the server to decide, because only the server knows the treasure's exact location.
    /// The server decides it as the action reaches it (<see cref="AugmentOnServer"/>).
    /// The action carries the result to every client, but only for a dig that passes the checks, so a refused dig reveals nothing.
    /// </para>
    /// <para>
    /// On the client, <see cref="IWorldModelClientListener.OnDug"/> is called if the dig is accepted.
    /// If the dig is refused, <see cref="IWorldModelClientListener.OnDigRefused"/> is called but only on the digging player's client.
    /// </para>
    /// </summary>
    [ModelAction(ActionCodes.WorldDig)]
    public class WorldDig : WorldClientAction, IBelongingsInCustodyAction
    {
        /// <summary>What the dig turned up. The server fills this in.</summary>
        public DigResult  Result   { get; private set; }

        /// <summary>On a find, what the treasure held, and otherwise null. The server fills this in.</summary>
        public ItemBundle Contents { get; private set; }

        IEnumerable<EntityId> IBelongingsInCustodyAction.GetOwnersOfBelongingsInCustody() { yield return PlayerId; }

        public WorldDig() { }

        /// <summary>
        /// Decides the dig's result, for a dig that passes the checks.
        /// This runs on the server just before the action executes, against the same model state.
        /// </summary>
        protected override void AugmentOnServer(WorldModel model, WorldCharacter character)
        {
            Result   = DigResult.Nothing;
            Contents = null;
            if (!TreasureRules.CheckDigger(model, PlayerId, model.CurrentTime, out IntVector2 tile).IsSuccess)
                return; // The execution refuses the dig, with the reason from CheckDigger.

            if (model.Treasure.Buried != null && model.TreasureSecrets.Tile == tile)
            {
                Result   = DigResult.Found;
                Contents = model.TreasureSecrets.Contents;
            }
        }

        protected override MetaActionResult Execute(WorldModel model, WorldCharacter character, bool commit)
        {
            MetaActionResult result = Dig(model, character, commit);
            if (commit && !result.IsSuccess)
                model.ClientListener.OnDigRefused(PlayerId, result);
            return result;
        }

        MetaActionResult Dig(WorldModel model, WorldCharacter character, bool commit)
        {
            MetaActionResult check = TreasureRules.CheckDigger(model, PlayerId, model.CurrentTime, out IntVector2 tile);
            if (!check.IsSuccess)
                return check;

            if (commit)
            {
                MetaTime            now   = model.CurrentTime;
                // On another player's client, the custody is null, and only the visible part changes:
                // on a find, the treasure is gone, and the chat says who found it.
                BelongingsInCustody custody = model.Custody.ByPlayer.GetValueOrDefault(PlayerId);
                if (custody != null)
                    custody.Belongings.LastDigAt = now;
                if (Result == DigResult.Found)
                {
                    model.Treasure.Buried = null;
                    model.Chat.AddSystemLine($"{character.DisplayName} found the treasure!", now, model.SharedConfig.Global.ChatRecentMessages);
                    if (custody != null)
                    {
                        foreach ((ItemTypeId type, int count) in Contents.Items)
                            custody.Belongings.Inventory.AddUpToMax(type, count);
                    }
                    // The treasure's secrets are server-only state, so only the server's copy records that the treasure is gone.
                    if (model.IsServerCopy)
                        model.TreasureSecrets.OnGone();
                    // The world's actor then schedules the next treasure.
                    model.ServerListener.OnTreasureFound(PlayerId);
                }
                model.ClientListener.OnDug(PlayerId, tile, Result, Contents);
            }

            return MetaActionResult.Success;
        }
    }

    /// <summary>
    /// Buries a treasure in the world.
    /// The world's actor has chosen where it is and what it holds (<see cref="TreasureRules.TryChooseBurial"/>).
    /// <para>
    /// Every client gets the public part: the hint's label and the region.
    /// The tile and the contents are <c>[ServerOnly]</c> members, which the SDK leaves out of the action when it sends it to clients,
    /// so only the server's copy records them (<see cref="WorldModel.TreasureSecrets"/>).
    /// </para>
    /// <para>
    /// The action is refused while a treasure is waiting to be found, because a world has at most one at a time.
    /// </para>
    /// </summary>
    [ModelAction(ActionCodes.WorldBuryTreasure)]
    public class WorldBuryTreasure : WorldServerAction
    {
        public TreasureHintId HintLabel { get; private set; }
        public TreasureRegion Region    { get; private set; }

        [ServerOnly] public IntVector2? Tile     { get; private set; }
        [ServerOnly] public ItemBundle  Contents { get; private set; }

        WorldBuryTreasure() { }

        public WorldBuryTreasure(TreasureBurial burial)
        {
            HintLabel = burial.Label;
            Region    = burial.Region;
            Tile      = burial.Tile;
            Contents  = burial.Contents;
        }

        public override MetaActionResult InvokeExecute(WorldModel model, bool commit)
        {
            if (HintLabel == null)
                return ActionResults.InvalidTreasure;
            if (model.Treasure.Buried != null)
                return ActionResults.TreasureAlreadyBuried;

            if (commit)
            {
                model.Treasure.Bury(HintLabel, Region, model.CurrentTime);
                // The tile and the contents go into server-only state, which only the server's copy records.
                if (model.IsServerCopy)
                    model.TreasureSecrets.OnBuried(Tile, Contents);
            }

            return MetaActionResult.Success;
        }
    }

    /// <summary>
    /// An operator removes the treasure that is waiting to be found, from the LiveOps Dashboard.
    /// It goes without a trace, and the world's actor then schedules the next one, as after a find.
    /// </summary>
    [ModelAction(ActionCodes.WorldRemoveTreasure)]
    public class WorldRemoveTreasure : WorldServerAction
    {
        public override MetaActionResult InvokeExecute(WorldModel model, bool commit)
        {
            if (model.Treasure.Buried == null)
                return ActionResults.NoTreasure;

            if (commit)
            {
                model.Treasure.Buried = null;
                if (model.IsServerCopy)
                    model.TreasureSecrets.OnGone();
            }

            return MetaActionResult.Success;
        }
    }
}
