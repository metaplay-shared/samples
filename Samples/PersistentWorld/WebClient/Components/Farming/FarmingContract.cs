using Metaplay.Core;
using Metaplay.Core.Math;
using WebClient.Components.Items;

namespace WebClient.Components.Farming;

/// <summary>
/// A crop on the player's own allotments within reach, as the world view offers it.
/// The crop is either ripe, so that the player can harvest it, or still growing, with how long it has left.
/// </summary>
/// <param name="Tile">The tile the crop grows on.</param>
/// <param name="Name">The name of the crop's produce, such as "Carrot".</param>
/// <param name="Icon">The icon of the crop's produce.</param>
/// <param name="Count">How many items of produce harvesting the crop gives.</param>
/// <param name="RipeIn">
/// How long until the crop is ripe, as text for the player (<see cref="CropTimes.Until"/>), or null once it is ripe.
/// </param>
public sealed record HudCrop(IntVector2 Tile, string Name, ItemIconRef Icon, int Count, string? RipeIn);

/// <summary>Formats the time that a crop has left, for the player.</summary>
public static class CropTimes
{
    /// <summary>
    /// Returns <paramref name="left"/>, rounded up, as "12 s" under a minute, "4 min" under an hour, and "2 h 5 min" beyond.
    /// The text is coarse enough that it changes at most once a second, and once a crop has minutes to go, not every second.
    /// </summary>
    public static string Until(MetaDuration left)
    {
        long seconds = Math.Max(1, (left.Milliseconds + 999) / 1000);
        if (seconds < 60)
            return $"{seconds} s";
        long minutes = (seconds + 59) / 60;
        if (minutes < 60)
            return $"{minutes} min";
        long hours = minutes / 60;
        long rest  = minutes % 60;
        return rest == 0 ? $"{hours} h" : $"{hours} h {rest} min";
    }
}
