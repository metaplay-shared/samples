using Game.Logic;
using Metaplay.Core;
using Metaplay.Core.Model;
using WebClient.Services;

namespace WebClient.Components.Wardrobe;

/// <summary>
/// The part of a wardrobe (<see cref="WardrobePanel"/>) that knows which belongings it dresses the character from, and sends the
/// player's changes of clothes to them.
/// There are two kinds:
/// <list type="bullet">
/// <item>In a world, the wardrobe sheet changes the belongings that the world has in custody, with world actions
/// (<see cref="WorldClothesChanger"/>).
/// The world runs a change a round trip after the tap.</item>
/// <item>At home, the home screen's card changes the belongings in the player's model, with player actions
/// (<see cref="HomeClothesChanger"/>).
/// The client runs a change at once.</item>
/// </list>
/// <para>
/// The wardrobe sends one change at a time.
/// From the tap until the change has run or been refused, its slot is "pending", and a tap for another change does nothing.
/// The changer lives as long as the view that owns it, rather than the panel, so that a change stays pending while the wardrobe sheet
/// is closed and opened again.
/// </para>
/// </summary>
public abstract class ClothesChanger : IDisposable
{
    /// <summary>The belongings whose outfit and clothes the wardrobe shows and changes, or null if there are none to show.</summary>
    public abstract Belongings? Belongings { get; }

    /// <summary>The config that names and draws the garments, or null if there is none.</summary>
    public abstract SharedGameConfig? Config { get; }

    /// <summary>The slot of the change of clothes that has been sent and not yet answered, or null if there is none.</summary>
    public ClothingSlotId? PendingSlot { get; private set; }

    /// <summary>
    /// Raised when the player's change of clothes in a slot has run, or has been refused with the reason in the result.
    /// At home it is raised during the tap, and in a world when the world's action runs.
    /// </summary>
    public event Action<ClothingSlotId, MetaActionResult>? Answered;

    /// <summary>Puts on <paramref name="garment"/> in <paramref name="slot"/>, the garment's own slot, unless another change is pending.</summary>
    public void Wear(ClothingSlotId slot, ItemTypeId garment)
    {
        if (TryStart(slot))
            SendWear(slot, garment);
    }

    /// <summary>Takes off what is worn in <paramref name="slot"/>, unless another change is pending.</summary>
    public void TakeOff(ClothingSlotId slot)
    {
        if (TryStart(slot))
            SendTakeOff(slot);
    }

    /// <summary>Sends the change that puts on <paramref name="item"/> in <paramref name="slot"/>.</summary>
    protected abstract void SendWear(ClothingSlotId slot, ItemTypeId item);

    /// <summary>Sends the change that takes off what is worn in <paramref name="slot"/>.</summary>
    protected abstract void SendTakeOff(ClothingSlotId slot);

    /// <summary>Call this when the player's change of clothes in <paramref name="slot"/> has run or been refused.</summary>
    protected void OnAnswered(ClothingSlotId slot, MetaActionResult result)
    {
        if (PendingSlot == slot)
            PendingSlot = null;
        Answered?.Invoke(slot, result);
    }

    /// <summary>Call this when the change of clothes in <paramref name="slot"/> wasn't sent after all, so no answer will come.</summary>
    protected void OnNotSent(ClothingSlotId slot)
    {
        if (PendingSlot == slot)
            PendingSlot = null;
    }

    bool TryStart(ClothingSlotId slot)
    {
        if (PendingSlot != null)
            return false;
        PendingSlot = slot;
        return true;
    }

    public virtual void Dispose()
    {
    }
}

/// <summary>
/// Changes the player's clothes in the world that the player is in: the belongings that the world has in custody, with
/// <see cref="WorldWearItem"/> and <see cref="WorldTakeOffItem"/>.
/// The world's answer comes back through the world client (<see cref="WorldClient.ClothesChanged"/>).
/// </summary>
public sealed class WorldClothesChanger : ClothesChanger
{
    readonly MetaplayClientService _service;

    public WorldClothesChanger(MetaplayClientService service)
    {
        _service = service;
        _service.WorldClient.ClothesChanged += OnAnswered;
    }

    // The wardrobe shows only while the player's character is in the world, so the client's copy of the world has the player's
    // belongings in custody.
    public override Belongings? Belongings => _service.World?.Custody.ByPlayer.GetValueOrDefault(_service.PlayerId ?? EntityId.None)?.Belongings;

    public override SharedGameConfig? Config => _service.World?.SharedConfig;

    protected override void SendWear(ClothingSlotId slot, ItemTypeId item) => _service.EnqueueWorldAction(new WorldWearItem(slot, item));

    protected override void SendTakeOff(ClothingSlotId slot) => _service.EnqueueWorldAction(new WorldTakeOffItem(slot));

    public override void Dispose() => _service.WorldClient.ClothesChanged -= OnAnswered;
}

/// <summary>
/// Changes the player's clothes at "home": the belongings in the player's model (<see cref="PlayerModel.Belongings"/>), with
/// <see cref="PlayerWearItem"/> and <see cref="PlayerTakeOffItem"/>, and the names and art from the player's own config.
/// The client runs a player action at once, so the answer is known before the tap's handler returns, and no change shows as pending.
/// </summary>
public sealed class HomeClothesChanger : ClothesChanger
{
    readonly MetaplayClientService _service;

    public HomeClothesChanger(MetaplayClientService service)
    {
        _service = service;
    }

    public override Belongings? Belongings => _service.PlayerModel?.Belongings;

    public override SharedGameConfig? Config => _service.PlayerModel?.GameConfig;

    protected override void SendWear(ClothingSlotId slot, ItemTypeId item) => Run(slot, new PlayerWearItem(slot, item));

    protected override void SendTakeOff(ClothingSlotId slot) => Run(slot, new PlayerTakeOffItem(slot));

    void Run(ClothingSlotId slot, PlayerAction action)
    {
        // The result is null only when there is no session, and then the action doesn't run.
        MetaActionResult? result = _service.ExecuteAction(action);
        if (result != null)
            OnAnswered(slot, result);
        else
            OnNotSent(slot);
    }
}
