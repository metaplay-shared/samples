namespace WebClient.Components.Allotments;

/// <summary>Whose the allotment in front of the player is, and so what the player can do with it.</summary>
public enum AllotmentStanding
{
    /// <summary>Nobody owns the allotment, so the player can buy it.</summary>
    Vacant,

    /// <summary>The player is buying the allotment: the purchase has been sent to the world, which hasn't run it yet.</summary>
    Buying,

    /// <summary>The allotment is the player's own, so they can sell it.</summary>
    Mine,

    /// <summary>The player is selling the allotment: the sale has been sent to the world, which hasn't run it yet.</summary>
    Selling,

    /// <summary>Someone else owns the allotment.</summary>
    Others,
}

/// <summary>
/// The allotment that the player's character is on or next to, as <see cref="AllotmentPanel"/> shows it.
/// An "allotment" is a plot of land in the world that a player can buy and grow crops on.
/// This record holds what the models say about the allotment, independent of how the models store it.
/// </summary>
/// <param name="Label">The allotment's label, which is its name in the world, such as "27".</param>
/// <param name="NumTiles">How many tiles the allotment has.</param>
/// <param name="Standing">Whether the allotment is vacant, being bought, the player's own, being sold or someone else's.</param>
/// <param name="OwnerName">The owner's name, or null while nobody owns the allotment.</param>
/// <param name="Price">What the allotment costs, in coins.</param>
/// <param name="SalePrice">What selling the allotment pays, in coins.</param>
/// <param name="CannotBuyReason">
/// Why the player can't buy the allotment now, such as not having enough coins, or null if they can.
/// It is only set while the allotment is vacant.
/// </param>
/// <param name="NumCrops">How many crops grow on the allotment.</param>
/// <param name="NumRipe">How many of those crops are ripe.</param>
/// <param name="NextRipeIn">
/// How long until the next growing crop is ripe, as text for the player, or null if no crop is growing.
/// </param>
public sealed record HudAllotment(
    string            Label,
    int               NumTiles,
    AllotmentStanding Standing,
    string?           OwnerName,
    int               Price,
    int               SalePrice,
    string?           CannotBuyReason,
    int               NumCrops   = 0,
    int               NumRipe    = 0,
    string?           NextRipeIn = null);
