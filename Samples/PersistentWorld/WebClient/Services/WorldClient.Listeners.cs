using Game.Logic;
using Metaplay.Core;
using Metaplay.Core.Math;
using Metaplay.Core.Model;
using Metaplay.Core.MultiplayerEntity;
using Metaplay.Unity;
using WebClient.Testing;

namespace WebClient.Services;

/// <summary>
/// The world client's side of <see cref="IWorldModelClientListener"/>, through which it listens to certain signals that aren't
/// detectable from the <see cref="WorldModel"/> alone.
/// These are things such as the player's own move, drop or pick-up being refused, or their drop landing.
/// When those happen, this invokes the <c>event</c>s like <see cref="MoveRefused"/> that other code can hook into.
/// </summary>
public partial class WorldClient : IWorldModelClientListener
{
    // These events are invoked from the IWorldModelClientListener methods implemented by this WorldClient.
    // Other code can subscribe to these events to react accordingly.
    //
    // Each of these events is invoked on the SDK thread, synchronously from within the WorldModel action or tick that caused it.

    /// <summary>The player's own move to the given tile was refused.</summary>
    public event Action<IntVector2, MetaActionResult>? MoveRefused;

    /// <summary>The player's own pick-up of the given ground stack was refused.</summary>
    public event Action<int, MetaActionResult>? PickUpRefused;

    /// <summary>The player bought the given allotment.</summary>
    public event Action<AllotmentId>? AllotmentBought;

    /// <summary>The player's own purchase of the given allotment was refused.</summary>
    public event Action<AllotmentId, MetaActionResult>? BuyRefused;

    /// <summary>The player sold the given allotment, for so many coins.</summary>
    public event Action<AllotmentId, int>? AllotmentSold;

    /// <summary>The player's own sale of the given allotment was refused.</summary>
    public event Action<AllotmentId, MetaActionResult>? SaleRefused;

    /// <summary>The player planted the given crop.</summary>
    public event Action<Crop>? Planted;

    /// <summary>The player's own planting of the given seed on the given tile was refused.</summary>
    public event Action<ItemTypeId, IntVector2, MetaActionResult>? PlantRefused;

    /// <summary>The player harvested the given crop, whose produce is in their inventory in custody.</summary>
    public event Action<Crop>? Harvested;

    /// <summary>The player's own harvest of the crop on the given tile was refused.</summary>
    public event Action<IntVector2, MetaActionResult>? HarvestRefused;

    /// <summary>
    /// The player's own sale of so many items of an item type to the merchant ran, or was refused with the given result.
    /// It comes with the sale's total in coins (<see cref="IWorldModelClientListener.OnSellToMerchant"/>).
    /// </summary>
    public event Action<ItemTypeId, int, int, MetaActionResult>? SellToMerchantDone;

    /// <summary>
    /// The player's own purchase of so many items of an item type, which the merchant always sells, ran, or was refused with the given
    /// result.
    /// It comes with the purchase's total in coins (<see cref="IWorldModelClientListener.OnBuyFromMerchant"/>).
    /// </summary>
    public event Action<ItemTypeId, int, int, MetaActionResult>? BuyFromMerchantDone;

    /// <summary>
    /// The player's own second-hand purchase of so many items of an item type, from the merchant's stock, ran, or was refused with the
    /// given result.
    /// It comes with the purchase's total in coins (<see cref="IWorldModelClientListener.OnBuySecondHandFromMerchant"/>).
    /// </summary>
    public event Action<ItemTypeId, int, int, MetaActionResult>? BuySecondHandFromMerchantDone;

    /// <summary>The player's own claim of the merchant's handout paid so many coins, or was refused with the given result.</summary>
    public event Action<int, MetaActionResult>? HandoutClaimDone;

    /// <summary>The player's own change of clothes in the given slot ran, or was refused with the given result.</summary>
    public event Action<ClothingSlotId, MetaActionResult>? ClothesChanged;

    /// <summary>The player's own dig was refused.</summary>
    public event Action<MetaActionResult>? DigRefused;

    /// <summary>The world refused the player's own chat message with the given text.</summary>
    public event Action<string, ChatRefusal>? ChatRefused;

    /// <summary>The player's own trade action was refused.</summary>
    public event Action<WorldTradeAction, MetaActionResult>? TradeActionRefused;

    /// <summary>A trade the player was in ended, with why and whom it was down to.</summary>
    public event Action<Trade, TradeEndReason, EntityId>? TradeEnded;

    /// <summary>
    /// The player's own dig of the given tile turned up the given result, and on a find what the treasure held, now in the inventory in
    /// custody.
    /// </summary>
    public event Action<IntVector2, DigResult, ItemBundle?>? Dug;

    /// <summary>The player's own drop landed, as the given stack, out of their inventory in custody.</summary>
    public event Action<GroundItem>? Dropped;

    /// <summary>The player's own drop of so many of an item type was refused.</summary>
    public event Action<ItemTypeId, int, MetaActionResult>? DropRefused;

    void IWorldModelClientListener.OnMoveRefused(EntityId playerId, IntVector2 destination, MetaActionResult result)
    {
        if (playerId == _playerId)
            MoveRefused?.Invoke(destination, result);
    }

    void IWorldModelClientListener.OnPickUpRefused(EntityId playerId, int groundItemId, MetaActionResult result)
    {
        if (playerId == _playerId)
            PickUpRefused?.Invoke(groundItemId, result);
    }

    void IWorldModelClientListener.OnSaleRefused(EntityId playerId, AllotmentId allotment, MetaActionResult result)
    {
        if (playerId == _playerId)
            SaleRefused?.Invoke(allotment, result);
    }

    void IWorldModelClientListener.OnHarvestRefused(EntityId playerId, IntVector2 tile, MetaActionResult result)
    {
        if (playerId == _playerId)
            HarvestRefused?.Invoke(tile, result);
    }

    void IWorldModelClientListener.OnAllotmentBought(EntityId playerId, AllotmentId allotment)
    {
        if (playerId == _playerId)
            AllotmentBought?.Invoke(allotment);
    }

    void IWorldModelClientListener.OnBuyRefused(EntityId playerId, AllotmentId allotment, MetaActionResult result)
    {
        if (playerId == _playerId)
            BuyRefused?.Invoke(allotment, result);
    }

    void IWorldModelClientListener.OnAllotmentSold(EntityId playerId, AllotmentId allotment, int coins)
    {
        if (playerId == _playerId)
            AllotmentSold?.Invoke(allotment, coins);
    }

    void IWorldModelClientListener.OnPlanted(EntityId playerId, Crop crop)
    {
        if (playerId == _playerId)
            Planted?.Invoke(crop);
    }

    void IWorldModelClientListener.OnPlantRefused(EntityId playerId, ItemTypeId seed, IntVector2 tile, MetaActionResult result)
    {
        if (playerId == _playerId)
            PlantRefused?.Invoke(seed, tile, result);
    }

    void IWorldModelClientListener.OnHarvested(EntityId playerId, Crop crop)
    {
        if (playerId == _playerId)
            Harvested?.Invoke(crop);
    }

    void IWorldModelClientListener.OnSellToMerchant(EntityId playerId, ItemTypeId item, int count, int coins, MetaActionResult result)
    {
        if (playerId == _playerId)
            SellToMerchantDone?.Invoke(item, count, coins, result);
    }

    void IWorldModelClientListener.OnBuyFromMerchant(EntityId playerId, ItemTypeId item, int count, int coins, MetaActionResult result)
    {
        if (playerId == _playerId)
            BuyFromMerchantDone?.Invoke(item, count, coins, result);
    }

    void IWorldModelClientListener.OnBuySecondHandFromMerchant(EntityId playerId, ItemTypeId item, int count, int coins, MetaActionResult result)
    {
        if (playerId == _playerId)
            BuySecondHandFromMerchantDone?.Invoke(item, count, coins, result);
    }

    void IWorldModelClientListener.OnHandoutClaim(EntityId playerId, int coins, MetaActionResult result)
    {
        if (playerId == _playerId)
            HandoutClaimDone?.Invoke(coins, result);
    }

    void IWorldModelClientListener.OnClothesChanged(EntityId playerId, ClothingSlotId slot, MetaActionResult result)
    {
        if (playerId == _playerId)
            ClothesChanged?.Invoke(slot, result);
    }

    void IWorldModelClientListener.OnDigRefused(EntityId playerId, MetaActionResult result)
    {
        if (playerId == _playerId)
            DigRefused?.Invoke(result);
    }

    void IWorldModelClientListener.OnChatRefused(EntityId playerId, string text, ChatRefusal refusal)
    {
        if (playerId == _playerId)
            ChatRefused?.Invoke(text, refusal);
    }

    void IWorldModelClientListener.OnTradeActionRefused(EntityId playerId, WorldTradeAction action, MetaActionResult result)
    {
        if (playerId == _playerId)
            TradeActionRefused?.Invoke(action, result);
    }

    void IWorldModelClientListener.OnDug(EntityId playerId, IntVector2 tile, DigResult result, ItemBundle contents)
    {
        if (playerId == _playerId)
            Dug?.Invoke(tile, result, contents);
    }

    void IWorldModelClientListener.OnTradeEnded(Trade trade, TradeEndReason reason, EntityId causedBy)
    {
        if (trade.Involves(_playerId))
            TradeEnded?.Invoke(trade, reason, causedBy);
    }

    void IWorldModelClientListener.OnDropped(EntityId playerId, GroundItem stack)
    {
        if (playerId == _playerId)
            Dropped?.Invoke(stack);
    }

    void IWorldModelClientListener.OnDropRefused(EntityId playerId, ItemTypeId type, int count, MetaActionResult result)
    {
        if (playerId == _playerId)
            DropRefused?.Invoke(type, count, result);
    }

    /// <summary>
    /// How many times the debug check of the player's private copy of their belongings in custody found it differing from the world's copy
    /// (<see cref="WorldCheckOwnBelongingsInCustody"/>).
    /// Each one is also logged to the console, and ends the session with an error.
    /// It is always 0, unless something changed the world's copy without changing the player's, which is a bug.
    /// </summary>
    public int CustodyDrifts { get; private set; }

    void IWorldModelClientListener.OnCustodyDrift(EntityId playerId, uint own, uint expected)
    {
        CustodyDrifts++;
        Console.WriteLine($"{TestState.CustodyDriftLog}: player {playerId}, checksum {own:x8} where the world has {expected:x8}; ending the session");
        // A drift is a bug, so the session ends with an error, the same way as the SDK ends it when the world's timeline is out of sync:
        // OnTimelineUpdateFailed closes the connection with TerminalError.Unknown.
        // Ending the session takes the world's model down, so it happens just after the action that found the drift rather than inside it.
        MetaplaySDK.RunOnMainThreadAsync(() =>
        {
            if (Phase == MultiplayerEntityClientPhase.EntityActive)
                OnTimelineUpdateFailed();
        });
    }
}
