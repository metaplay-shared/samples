using Game.Logic;
using Metaplay.Core.Math;

namespace WebClient.Components;

/// <summary>
/// The "destination marker", which shows on the map where the player last told their character to walk.
/// The client sends a move to the world at once for every tap on the map.
/// <para>
/// The marker shows the latest tap from the moment it is made.
/// It is cleared when:
/// <list type="bullet">
/// <item>the player's character stands on it;</item>
/// <item>the server refuses the move to it.</item>
/// </list>
/// </para>
/// </summary>
public sealed class DestinationMarker
{
    /// <summary>Where the player last told their character to walk, for the map to mark, or null if there is no marker.</summary>
    public IntVector2? Destination { get; private set; }

    /// <summary>
    /// Call this when the player taps <paramref name="tile"/>, as the client sends the move there.
    /// The tap replaces any earlier one.
    /// </summary>
    public void Tap(IntVector2 tile)
    {
        Destination = tile;
    }

    /// <summary>
    /// Call this when the server refuses the move to <paramref name="destination"/>.
    /// If the player's latest tap is on that tile, this clears the marker and returns true, so that the client can tell the player.
    /// Otherwise the refusal is of an older tap, and this ignores it and returns false.
    /// </summary>
    public bool OnMoveRefused(IntVector2 destination)
    {
        if (Destination != destination)
            return false;
        Destination = null;
        return true;
    }

    /// <summary>
    /// Call this with the pose of the player's character as the client draws it.
    /// This clears the marker once the character stands still on it.
    /// </summary>
    public void OnCharacterAt(CharacterPose pose)
    {
        if (Destination is IntVector2 tile && !pose.IsMoving && pose.Tile == tile)
            Destination = null;
    }
}
