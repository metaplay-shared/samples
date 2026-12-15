namespace WebClient.Services;

/// <summary>The screen the client shows the player (<see cref="GameScreenChooser"/>).</summary>
public enum GameScreen
{
    /// <summary>
    /// The home view: the clearing list, and everything else shown outside a clearing.
    /// It shows only once "custody" has ended, meaning that all of the player's belongings are home from the clearing that had them in
    /// custody.
    /// So it always shows the player's belongings at home, never the "mirror", the player's copy of their belongings in a clearing's custody.
    /// </summary>
    Home,

    /// <summary>
    /// The player is on their way into a clearing that they chose, or created, from the home view.
    /// This is a loading screen.
    /// It shows from the request, through the clearing loading, until the player's character is in the clearing, which is once the
    /// clearing has accepted their check-in, however long that takes.
    /// If the request fails, the home view comes back and says so.
    /// </summary>
    Entering,

    /// <summary>The clearing the player is in.</summary>
    World,

    /// <summary>
    /// The player is out of a clearing, while their belongings are on their way home from it.
    /// This normally lasts only a moment.
    /// If the belongings don't come, it stays for as long as that takes, while the server keeps asking the clearing for them.
    /// A clearing that no longer exists never gives them back, so this stays until an operator's release brings them home.
    /// </summary>
    Leaving,

    /// <summary>
    /// The session is taking the player back into the clearing that their last session ended in.
    /// This screen shows through the wait for their belongings, the join and the clearing loading, in place of <see cref="Leaving"/>
    /// and <see cref="Home"/>.
    /// It ends in the clearing, or at the home view if the join fails.
    /// </summary>
    Rejoining,
}

/// <summary>Where the client's world slot is: no world, a world loading, or a world the client is in.</summary>
public enum WorldSlotPhase
{
    /// <summary>The client is in no world.</summary>
    None,

    /// <summary>
    /// The client is entering a world: its model is loading, or it has loaded without the player's own character in it yet.
    /// The character arrives once the world has accepted the player's check-in, and the client waits for that with no time limit.
    /// </summary>
    Loading,

    /// <summary>The client is in a world, with the player's own character in it.</summary>
    Active,
}

/// <summary>
/// Chooses the screen that the client shows (<see cref="GameScreen"/>).
/// <para>
/// The home view shows only once custody has ended.
/// Until then, when the player is out of a clearing, the client shows the player as leaving, for as long as the belongings take to come
/// home.
/// The client never asks for the belongings, because the server keeps asking the clearing for them while the player waits.
/// </para>
/// <para>
/// While the session is taking the player back into a clearing, the rejoin screen shows in place of the leaving screen and the home
/// view, through the clearing loading.
/// Otherwise a clearing loads only when the player has chosen it from the home view, and the entering screen shows from the choice
/// until the player's character is in the clearing.
/// </para>
/// <para>
/// It is pure logic, so that it can be unit-tested.
/// </para>
/// </summary>
public static class GameScreenChooser
{
    /// <summary>
    /// Chooses the screen for the client's state.
    /// <list type="bullet">
    /// <item><paramref name="world"/> is where the client's world slot is.</item>
    /// <item><paramref name="allHome"/> is whether custody has ended in the client's own player model.</item>
    /// <item><paramref name="rejoining"/> is whether the session is taking the player back into a clearing.</item>
    /// <item><paramref name="entering"/> is whether the player has asked, from the home view, to go into a clearing, and the request
    /// is still waiting for its outcome.</item>
    /// </list>
    /// </summary>
    public static GameScreen Choose(WorldSlotPhase world, bool allHome, bool rejoining = false, bool entering = false)
    {
        switch (world)
        {
            case WorldSlotPhase.Active:
                return GameScreen.World;

            case WorldSlotPhase.Loading:
                return rejoining ? GameScreen.Rejoining : GameScreen.Entering;

            default:
                if (allHome)
                    return rejoining ? GameScreen.Rejoining : entering ? GameScreen.Entering : GameScreen.Home;
                return rejoining ? GameScreen.Rejoining : GameScreen.Leaving;
        }
    }
}
