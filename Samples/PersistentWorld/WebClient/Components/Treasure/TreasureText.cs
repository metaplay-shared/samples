using Game.Logic;
using Metaplay.Core.Model;
using System.Globalization;

namespace WebClient.Components.Treasure;

/// <summary>What the world view says about treasure: the hint, the Dig button's states, and what a dig turned up.</summary>
public static class TreasureText
{
    /// <summary>Returns the name of a part of the world, as the hint writes it.</summary>
    public static string RegionName(TreasureRegion region) => region switch
    {
        TreasureRegion.NorthWest => "north-west",
        TreasureRegion.North     => "north",
        TreasureRegion.NorthEast => "north-east",
        TreasureRegion.West      => "west",
        TreasureRegion.Center    => "center",
        TreasureRegion.East      => "east",
        TreasureRegion.SouthWest => "south-west",
        TreasureRegion.South     => "south",
        TreasureRegion.SouthEast => "south-east",
        _                        => "middle",
    };

    /// <summary>Returns the hint for the treasure buried in <paramref name="world"/>, or null while none is.</summary>
    public static string? TryGetHint(WorldModel world)
    {
        if (world.Treasure.Buried is not BuriedTreasure buried)
            return null;
        string near = world.SharedConfig.TreasureHints.GetValueOrDefault(buried.HintLabel)?.Text ?? "somewhere";
        return $"They say there's a treasure buried {near} in the {RegionName(buried.Region)} part of the clearing…";
    }

    /// <summary>Returns the note for the result of the player's own dig, as the world decided it.</summary>
    public static string DugNote(DigResult result) => result switch
    {
        DigResult.Found => "You found the treasure!",
        _               => "Nothing here.",
    };

    /// <summary>
    /// Returns the note for a refused dig, whether the player's copy of the world refused it at once, or the world refused it later.
    /// The world can refuse a dig for the tile although the Dig button offered it, for example when the character was still
    /// stepping off an allotment at the world's time.
    /// </summary>
    public static string RefusedNote(MetaActionResult result) =>
        result == ActionResults.NoShovel            ? NoShovelReason
        : result == ActionResults.DigTooSoon        ? "Catch your breath first"
        : result == ActionResults.CantDigHere       ? "You can't dig on an allotment"
        : "You can't dig now";

    /// <summary>The Dig button's second line when the player has no shovel.</summary>
    public const string NoShovelReason = "You need a shovel";

    /// <summary>
    /// The Dig button's second line when the character's tile can't be dug.
    /// A character only ever stands on a tile that can be walked on, so the tile is an allotment's.
    /// </summary>
    public const string CantDigHereReason = "Not on an allotment";

    /// <summary>Returns the Dig button's second line while the cooldown runs, with the whole seconds left, rounded up.</summary>
    public static string CooldownReason(int secondsLeft) => string.Create(CultureInfo.InvariantCulture, $"in {secondsLeft} s");
}
