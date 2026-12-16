namespace WebClient.Components.Pages;

/// <summary>The screens of the game's one page (<c>Home.razor</c>).</summary>
public enum GameScreen
{
    Home,
    Deck,
    Battle,
}

/// <summary>
/// Which screen the page shows. It needs no browser, so the browser-free tests in WebClient.Tests run it
/// (ScreenChoiceTests).
/// </summary>
public static class ScreenChoice
{
    /// <summary>
    /// The screen to show, and whether the deck screen is still asked for afterwards. A battle attached to the session
    /// takes the screen and drops a request for the deck screen, so the player comes back from the battle to the home
    /// screen. Otherwise the deck screen shows while it is asked for, and the home screen when not.
    /// </summary>
    public static (GameScreen Screen, bool DeckRequested) Choose(bool battleAttached, bool deckRequested)
        => battleAttached ? (GameScreen.Battle, false) : (deckRequested ? GameScreen.Deck : GameScreen.Home, deckRequested);
}
