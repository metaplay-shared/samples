using Game.Logic;
using Metaplay.Core;
using Metaplay.Core.Math;
using WebClient.Services;

namespace WebClient.Components.Map;

/// <summary>
/// One character as a client draws it at one moment: where its feet are, which way it faces, and how it is shown.
/// The position is in tiles from the map's top-left corner, so the centre of tile (x, y) is at (x + 0.5, y + 0.5).
/// It is floating point and only for drawing; rules that depend on position use <see cref="CharacterPose"/>.
/// </summary>
public readonly record struct CharacterOnMap(
    EntityId   PlayerId,
    string     Name,
    double     X,
    double     Y,
    Facing     Facing,
    IntVector2 Tile,
    bool       IsLocal,
    bool       IsAway,
    bool       IsMoving);

/// <summary>
/// What a client draws of a world: the characters, as they are at the moment drawn (<see cref="WorldDrawingTime"/>).
/// It is kept apart from the renderer so that it can be unit-tested without a browser.
/// </summary>
public static class WorldPresentation
{
    /// <summary>Returns one character as it is drawn, given its <paramref name="pose"/> at the moment drawn.</summary>
    public static CharacterOnMap CharacterAt(WorldCharacter character, CharacterPose pose, EntityId localPlayerId) => new CharacterOnMap(
        PlayerId: character.PlayerId,
        Name:     character.DisplayName,
        X:        pose.Position.X.Double + 0.5,
        Y:        pose.Position.Y.Double + 0.5,
        Facing:   pose.Facing,
        Tile:     pose.Tile,
        IsLocal:  character.PlayerId == localPlayerId,
        IsAway:   character.IsAway,
        IsMoving: pose.IsMoving);
}
