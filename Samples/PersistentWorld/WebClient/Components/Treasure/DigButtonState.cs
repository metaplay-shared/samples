using Game.Logic;
using Metaplay.Core;
using Metaplay.Core.Math;

namespace WebClient.Components.Treasure;

/// <summary>What the Dig button (<see cref="DigButton"/>) can do now.</summary>
public enum DigButtonState
{
    Ready,

    /// <summary>
    /// The player dug a moment ago, and must wait out the dig cooldown (<see cref="GlobalConfig.TreasureDigCooldown"/>).
    /// </summary>
    CoolingDown,

    /// <summary>The player holds no shovel.</summary>
    NoShovel,

    /// <summary>
    /// The player's character is on a tile that can't be dug (<see cref="MapLayoutInfo.IsDiggable"/>), which is an allotment's.
    /// </summary>
    CantDigHere,
}

/// <summary>Works out the Dig button's state for a player (<see cref="DigButton"/>).</summary>
public static class DigButtonStates
{
    /// <summary>
    /// Returns the Dig button's state at the drawing time <paramref name="at"/>, as <see cref="WorldDig"/> would judge it then,
    /// and while the button is cooling down, the whole seconds left, rounded up.
    /// <paramref name="inCustody"/> is the player's belongings that the world has in custody, from the player's own copy of the world.
    /// <paramref name="tile"/> is the tile that the player's character is on at that time, or null if the character isn't in the world.
    /// The checks go in the same order as <see cref="TreasureRules.CheckDigger"/>, so the tile comes last.
    /// </summary>
    public static (DigButtonState State, int SecondsLeft) For(WorldModel world, Belongings inCustody, IntVector2? tile, MetaTime at)
    {
        if (!inCustody.Inventory.Has(world.SharedConfig.ShovelType.Id, 1))
            return (DigButtonState.NoShovel, 0);
        MetaDuration left = inCustody.DigAvailableAt(world.SharedConfig) - at;
        if (left > MetaDuration.Zero)
            return (DigButtonState.CoolingDown, (int)((left.Milliseconds + 999) / 1000));
        if (tile is IntVector2 standing && !world.Layout.IsDiggable(standing))
            return (DigButtonState.CantDigHere, 0);
        return (DigButtonState.Ready, 0);
    }
}
