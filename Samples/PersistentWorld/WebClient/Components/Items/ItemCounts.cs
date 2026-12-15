using System.Globalization;

namespace WebClient.Components.Items;

/// <summary>
/// Formats item counts.
/// Where there is room, a count is written in full with thousands separators: in the top bar, in the details of a stack, and
/// in labels for screen readers.
/// On the small badge of an inventory slot, a count is shortened.
/// Coins are the counts that get big.
/// </summary>
public static class ItemCounts
{
    /// <summary>Returns the count in full, such as "12,345".</summary>
    public static string Full(long count) => count.ToString("N0", CultureInfo.InvariantCulture);

    /// <summary>
    /// Returns a count of coins in words, such as "1 coin" or "1,234 coins", with the number written as <see cref="Full"/>
    /// writes it.
    /// It is used in labels for screen readers, and in text such as the notes over the map.
    /// </summary>
    public static string CoinsLabel(long count) => count == 1 ? "1 coin" : $"{Full(count)} coins";

    /// <summary>
    /// Returns the count in at most four characters, for a slot's badge.
    /// Below 1,000 the count is written in full ("999"), and from there in thousands, millions and billions ("1.2k", "45k",
    /// "999k", "1.2M", "45M", "1B").
    /// The count is rounded down, so that a badge never shows more than is held.
    /// </summary>
    public static string Compact(long count)
    {
        if (count < 1_000)
            return count.ToString(CultureInfo.InvariantCulture);
        if (count < 1_000_000)
            return Shorten(count, 1_000, "k");
        if (count < 1_000_000_000)
            return Shorten(count, 1_000_000, "M");
        return Shorten(count, 1_000_000_000, "B");
    }

    /// <summary>
    /// Returns the count in units of <paramref name="unit"/>, with one decimal below ten units (left out when it is zero), and
    /// none from ten units up.
    /// </summary>
    static string Shorten(long count, long unit, string suffix)
    {
        long whole = count / unit;
        if (whole >= 10)
            return whole.ToString(CultureInfo.InvariantCulture) + suffix;
        long tenth = count % unit * 10 / unit;
        return tenth == 0
            ? whole.ToString(CultureInfo.InvariantCulture) + suffix
            : string.Create(CultureInfo.InvariantCulture, $"{whole}.{tenth}{suffix}");
    }
}
