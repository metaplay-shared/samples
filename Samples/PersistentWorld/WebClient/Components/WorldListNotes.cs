using Game.Logic;
using Metaplay.Core;

namespace WebClient.Components;

/// <summary>
/// The notes that the world list shows when a join didn't work (<see cref="WorldListView"/>), including the session's rejoin of the
/// world that the last session ended in.
/// They are player-facing text, so a world is a "clearing" and items are "things".
/// </summary>
public static class WorldListNotes
{
    /// <summary>
    /// Returns why the session couldn't take the player back into the world that their last session ended in.
    /// </summary>
    public static string RejoinFailureText(string? worldName, WorldJoinFailure reason)
    {
        string name = worldName ?? "your clearing";
        return reason switch
        {
            WorldJoinFailure.Full          => $"You couldn't go back to {name}: it's full.",
            WorldJoinFailure.NotFound      => $"You couldn't go back to {name}: it no longer exists.",
            WorldJoinFailure.Unavailable   => $"You couldn't go back to {name}: it couldn't be reached.",
            WorldJoinFailure.WorldUpdating => $"You couldn't go back to {name}: it's updating. Try again in a moment.",
            _                              => $"You couldn't go back to {name}.",
        };
    }

    /// <summary>Returns why the last create or join didn't happen, or null if it didn't fail.</summary>
    public static string? JoinFailureText(WorldJoinFailed? failure) => failure?.Reason switch
    {
        null                            => null,
        WorldJoinFailure.Full           => "This clearing is full.",
        WorldJoinFailure.NotFound       => "That clearing no longer exists.",
        WorldJoinFailure.Unavailable    => failure.WorldId == EntityId.None
                                               ? "The clearing couldn't be created. Try again."
                                               : "The clearing couldn't be reached. Try again.",
        WorldJoinFailure.BelongingsAway => "Your things are still on their way. Try again in a moment.",
        WorldJoinFailure.WorldUpdating  => "This clearing is updating. Try again in a moment.",
        _                               => "You couldn't get into that clearing.",
    };
}
