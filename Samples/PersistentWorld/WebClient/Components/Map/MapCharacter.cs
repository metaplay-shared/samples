namespace WebClient.Components.Map;

/// <summary>Which way a character on the map faces, in the art pack's direction order.</summary>
public enum MapFacing
{
    South = 0,
    West  = 1,
    East  = 2,
    North = 3,
}

/// <summary>
/// The clothes a character on the map wears, as an outfit key (<c>OutfitKeys</c>): each slot where a garment is worn, with the
/// garment's art, such as <c>head=straw-hat|bottom=blue-overalls</c>.
/// A slot that isn't in it shows the base character's own art there, such as the plain gown and shoes.
/// </summary>
public sealed record MapOutfit(string Key);

/// <summary>
/// One character for <see cref="WorldMapView"/> to draw: what the map needs to know about the character at this moment,
/// independent of where that comes from.
/// </summary>
/// <param name="Id">
/// The character's id, which stays the same across updates, so that the map can keep what it knows of the character from one
/// list to the next.
/// </param>
/// <param name="Name">The name shown on the name tag above the character's head.</param>
/// <param name="X">
/// Where the character's feet are, in tiles, with x growing to the east. It is fractional while the character walks.
/// A character standing on tile (tx, ty) is at (tx + 0.5, ty + 0.5), the centre of the tile.
/// </param>
/// <param name="Y">As <paramref name="X"/>, with y growing to the south.</param>
/// <param name="Facing">Which way the character faces.</param>
/// <param name="IsLocal">Whether this is the player's own character, which is marked on the map and followed by the view.</param>
/// <param name="IsAway">
/// Whether the character is "away": its player's connection is lost, or the player's app is paused.
/// An away character is drawn faded.
/// </param>
/// <param name="IsMoving">
/// Whether the character is walking. A walking character is drawn with a bob, because the art has no walk cycle.
/// </param>
/// <param name="Outfit">What the character wears, or null for the plain base character.</param>
public sealed record MapCharacter(
    string     Id,
    string     Name,
    double     X,
    double     Y,
    MapFacing  Facing,
    bool       IsLocal  = false,
    bool       IsAway   = false,
    bool       IsMoving = false,
    MapOutfit? Outfit   = null);
