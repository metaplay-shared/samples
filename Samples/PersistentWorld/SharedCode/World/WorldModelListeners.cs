using Metaplay.Core;
using Metaplay.Core.Math;
using Metaplay.Core.Model;
using Metaplay.Core.MultiplayerEntity;

namespace Game.Logic
{
    /// <summary>
    /// Hooks that a client implements to hear what the world's actions did, where the model alone doesn't show it.
    /// Actions call these on every copy of the world; the server's copy, and a client that sets no listener of its own, have the
    /// empty listener (<see cref="EmptyWorldModelClientListener"/>).
    /// <list type="bullet">
    /// <item>A hook for an action that ran is heard on every client that ran the action, at the same point on the world's timeline:
    /// every client in the world, except for a per-member action, which only that member's client runs
    /// (<see cref="OnCustodyDrift"/>, <see cref="OnChatRefused"/>).</item>
    /// <item>A hook for a refused action is heard only on the client that sent the action, so on a client it is always about the
    /// player's own action.
    /// That is because the server sends a refused client action back only to its sender, and every other client gets a no-op in its
    /// place.</item>
    /// <item>A client action refused because its sender's character isn't in the world calls no hook (<see cref="WorldClientAction"/>).
    /// That is fine, because the client shows the world only while its own character is in it.</item>
    /// </list>
    /// </summary>
    public interface IWorldModelClientListener
    {
        /// <summary>
        /// A move by <paramref name="playerId"/> to <paramref name="destination"/> was refused, with the reason in
        /// <paramref name="result"/>.
        /// </summary>
        void OnMoveRefused(EntityId playerId, IntVector2 destination, MetaActionResult result);

        /// <summary>
        /// A pick-up of the ground stack <paramref name="groundItemId"/> by <paramref name="playerId"/> was refused, with the reason
        /// in <paramref name="result"/>.
        /// A pick-up that succeeds is heard as <see cref="OnPickedUp"/>.
        /// </summary>
        void OnPickUpRefused(EntityId playerId, int groundItemId, MetaActionResult result) { }

        /// <summary>
        /// <paramref name="playerId"/> picked up <paramref name="stack"/> (<see cref="WorldPickUpItem"/>), which has left the ground
        /// and is in their inventory in custody.
        /// </summary>
        void OnPickedUp(EntityId playerId, GroundItem stack) { }

        /// <summary>
        /// <paramref name="playerId"/> dropped <paramref name="stack"/> (<see cref="WorldDropItems"/>), which has left their inventory in
        /// custody and lies on the ground now.
        /// </summary>
        void OnDropped(EntityId playerId, GroundItem stack) { }

        /// <summary>
        /// A drop of <paramref name="count"/> items of <paramref name="type"/> by <paramref name="playerId"/> was refused, with the
        /// reason in <paramref name="result"/>.
        /// </summary>
        void OnDropRefused(EntityId playerId, ItemTypeId type, int count, MetaActionResult result) { }

        /// <summary>
        /// The debug check of the owner's private copy of its belongings in custody (<see cref="WorldCheckOwnBelongingsInCustody"/>) found
        /// that the copy has "drifted": its checksum is <paramref name="own"/>, while the server's copy has <paramref name="expected"/>.
        /// It means that a change to the belongings in custody reached the server's copy but not the owner's, which is a bug.
        /// Only the owner's client hears it, and the client then ends its session with an error.
        /// </summary>
        void OnCustodyDrift(EntityId playerId, uint own, uint expected) { }

        /// <summary><paramref name="playerId"/> bought <paramref name="allotment"/> (<see cref="WorldBuyAllotment"/>).</summary>
        void OnAllotmentBought(EntityId playerId, AllotmentId allotment) { }

        /// <summary>
        /// A purchase of <paramref name="allotment"/> by <paramref name="playerId"/> was refused, with the reason in
        /// <paramref name="result"/>.
        /// </summary>
        void OnBuyRefused(EntityId playerId, AllotmentId allotment, MetaActionResult result) { }

        /// <summary>
        /// <paramref name="playerId"/> sold <paramref name="allotment"/> back to the world for <paramref name="coins"/>
        /// (<see cref="WorldSellAllotment"/>).
        /// </summary>
        void OnAllotmentSold(EntityId playerId, AllotmentId allotment, int coins) { }

        /// <summary>
        /// A sale of the allotment <paramref name="allotment"/> by <paramref name="playerId"/> was refused, with the reason in
        /// <paramref name="result"/>.
        /// </summary>
        void OnSaleRefused(EntityId playerId, AllotmentId allotment, MetaActionResult result) { }

        /// <summary>
        /// <paramref name="playerId"/> planted <paramref name="crop"/> (<see cref="WorldPlantSeed"/>), which is now in
        /// <see cref="WorldModel.Crops"/>.
        /// </summary>
        void OnPlanted(EntityId playerId, Crop crop) { }

        /// <summary>
        /// A planting of <paramref name="seed"/> on <paramref name="tile"/> by <paramref name="playerId"/> was refused, with the
        /// reason in <paramref name="result"/>. The seed stays in the inventory.
        /// </summary>
        void OnPlantRefused(EntityId playerId, ItemTypeId seed, IntVector2 tile, MetaActionResult result) { }

        /// <summary>
        /// <paramref name="playerId"/> harvested <paramref name="crop"/> (<see cref="WorldHarvestCrop"/>), whose produce is now in
        /// their inventory in custody.
        /// </summary>
        void OnHarvested(EntityId playerId, Crop crop) { }

        /// <summary>
        /// A harvest of the crop on <paramref name="tile"/> by <paramref name="playerId"/> was refused, with the reason in
        /// <paramref name="result"/>.
        /// </summary>
        void OnHarvestRefused(EntityId playerId, IntVector2 tile, MetaActionResult result) { }

        /// <summary>
        /// <paramref name="playerId"/>'s sale of <paramref name="count"/> items of <paramref name="item"/> to the merchant
        /// (<see cref="WorldSellToMerchant"/>) ran, or was refused, with the reason in <paramref name="result"/>.
        /// <paramref name="coins"/> is the sale's total at the world's prices, which the merchant pays the player.
        /// <para>
        /// A refused order to the merchant carries its total too, so that the client can say how many coins a purchase needs.
        /// The total is 0 only when the world refused the order before working it out: for example, for an item that the merchant doesn't
        /// trade in that way, or a count below 1.
        /// </para>
        /// </summary>
        void OnSellToMerchant(EntityId playerId, ItemTypeId item, int count, int coins, MetaActionResult result) { }

        /// <summary>
        /// <paramref name="playerId"/>'s purchase of <paramref name="count"/> items of <paramref name="item"/>, which the merchant always
        /// sells (<see cref="WorldBuyFromMerchant"/>), ran, or was refused, with the reason in <paramref name="result"/>.
        /// <paramref name="coins"/> is the purchase's total at the world's prices, which the player pays.
        /// A refused purchase carries its total too, as <see cref="OnSellToMerchant"/> describes.
        /// </summary>
        void OnBuyFromMerchant(EntityId playerId, ItemTypeId item, int count, int coins, MetaActionResult result) { }

        /// <summary>
        /// <paramref name="playerId"/>'s second-hand purchase of <paramref name="count"/> items of <paramref name="item"/>, from the
        /// merchant's stock (<see cref="WorldBuySecondHandFromMerchant"/>), ran, or was refused, with the reason in
        /// <paramref name="result"/>.
        /// <paramref name="coins"/> is the purchase's total at the world's prices, which the player pays.
        /// A refused purchase carries its total too, as <see cref="OnSellToMerchant"/> describes.
        /// </summary>
        void OnBuySecondHandFromMerchant(EntityId playerId, ItemTypeId item, int count, int coins, MetaActionResult result) { }

        /// <summary>
        /// <paramref name="playerId"/>'s claim of the merchant's handout (<see cref="WorldClaimHandoutFromMerchant"/>) paid
        /// <paramref name="coins"/>, or was refused, with the reason in <paramref name="result"/>.
        /// </summary>
        void OnHandoutClaim(EntityId playerId, int coins, MetaActionResult result) { }

        /// <summary>
        /// <paramref name="playerId"/>'s change of clothes in <paramref name="slot"/> (<see cref="WorldWearItem"/>,
        /// <see cref="WorldTakeOffItem"/>) ran, or was refused, with the reason in <paramref name="result"/>.
        /// </summary>
        void OnClothesChanged(EntityId playerId, ClothingSlotId slot, MetaActionResult result) { }

        /// <summary>
        /// The world refused a chat message <paramref name="text"/> from <paramref name="playerId"/>, for <paramref name="refusal"/>
        /// (<see cref="WorldChatRefused"/>). Only the sender's client hears of it.
        /// A message that goes through is seen in the model, in <see cref="WorldModel.Chat"/>.
        /// </summary>
        void OnChatRefused(EntityId playerId, string text, ChatRefusal refusal) { }

        /// <summary>
        /// A trade action (<see cref="WorldTradeAction"/>) by <paramref name="playerId"/> was refused, with the reason in
        /// <paramref name="result"/>.
        /// </summary>
        void OnTradeActionRefused(EntityId playerId, WorldTradeAction action, MetaActionResult result) { }

        /// <summary>
        /// <paramref name="trade"/> ended, for <paramref name="reason"/>, and has left <see cref="WorldModel.Trades"/>.
        /// <paramref name="causedBy"/> is the trader who caused the end, if one did, and otherwise <see cref="EntityId.None"/>.
        /// A trader causes the end by declining, cancelling, walking away, leaving or losing their connection, or when their side
        /// fails.
        /// </summary>
        void OnTradeEnded(Trade trade, TradeEndReason reason, EntityId causedBy) { }

        /// <summary>
        /// <paramref name="playerId"/> dug <paramref name="tile"/>, and <paramref name="result"/> is what the dig turned up
        /// (<see cref="WorldDig"/>).
        /// On a find, <paramref name="contents"/> is what the treasure held, which is now in the finder's inventory in custody; otherwise
        /// it is null.
        /// A find is also seen in the model, as the treasure leaving <see cref="WorldModel.Treasure"/>, and as a line in the chat.
        /// </summary>
        void OnDug(EntityId playerId, IntVector2 tile, DigResult result, ItemBundle contents) { }

        /// <summary>A dig by <paramref name="playerId"/> was refused, with the reason in <paramref name="result"/>.</summary>
        void OnDigRefused(EntityId playerId, MetaActionResult result) { }
    }

    /// <summary>
    /// Hooks that the world's actor on the server implements to react to world actions.
    /// Actions call these only when committing.
    /// Only the server's copy of the world has the actor as its listener; every other copy has the empty listener
    /// (<see cref="EmptyWorldModelServerListener"/>).
    /// </summary>
    public interface IWorldModelServerListener
    {
        /// <summary><paramref name="playerId"/> found the treasure (<see cref="WorldDig"/>).</summary>
        void OnTreasureFound(EntityId playerId);
    }

    /// <summary>
    /// A no-op server listener, used on the client.
    /// It is used rather than a null listener only so that listener calls don't need to guard against null.
    /// </summary>
    public class EmptyWorldModelServerListener : IWorldModelServerListener
    {
        public static readonly EmptyWorldModelServerListener Instance = new EmptyWorldModelServerListener();

        public void OnTreasureFound(EntityId playerId) { }
    }

    /// <summary>
    /// What the SDK carries over from one copy of a <see cref="WorldModel"/> to a new copy that it makes, such as the staged model
    /// after a rollback: the base class's runtime data, and the game's client listener, so that the new copy still calls the client's
    /// hooks.
    /// </summary>
    public class WorldModelRuntimeData : MultiplayerModelRuntimeDataBase<WorldModel>
    {
        readonly IWorldModelClientListener _clientListener;

        public WorldModelRuntimeData(WorldModel instance) : base(instance)
        {
            _clientListener = instance.ClientListener;
        }

        public override void CopySideEffectListenersTo(WorldModel instance)
        {
            base.CopySideEffectListenersTo(instance);
            instance.ClientListener = _clientListener;
        }
    }

    /// <summary>
    /// The listener of a copy of the world that nobody listens to: the server's copy, and a client's copy until the client sets its
    /// own listener.
    /// </summary>
    public class EmptyWorldModelClientListener : IWorldModelClientListener
    {
        public static readonly EmptyWorldModelClientListener Instance = new EmptyWorldModelClientListener();

        public void OnMoveRefused(EntityId playerId, IntVector2 destination, MetaActionResult result) { }
    }
}
