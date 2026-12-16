using WebClient.Components.Pages;

namespace WebClient.Tests;

/// <summary>Which screen the game's page shows (<c>Components/Pages/ScreenChoice.cs</c>).</summary>
[TestFixture]
public class ScreenChoiceTests
{
    [Test]
    public void ABattleThatAttachesOverTheDeckScreen_ReturnsThePlayerToTheHomeScreen()
    {
        // A battle can attach while the deck screen is open, as when a reconnect puts the player back in one.
        (GameScreen during, bool deckRequested) = ScreenChoice.Choose(battleAttached: true, deckRequested: true);
        Assert.That(during, Is.EqualTo(GameScreen.Battle));
        Assert.That(ScreenChoice.Choose(battleAttached: false, deckRequested).Screen, Is.EqualTo(GameScreen.Home),
            "the battle dropped the request for the deck screen");
    }
}
