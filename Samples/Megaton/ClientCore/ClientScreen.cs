namespace Game.ClientCore
{
    /// <summary>
    /// The screen a client shows, as <see cref="MatchmakingFlow.ComputeScreen()"/> decides it. The globe shows behind
    /// every screen, and the connection overlay shows over it.
    /// </summary>
    public enum ClientScreen
    {
        /// <summary>The main menu, with Play.</summary>
        Menu,
        /// <summary>The match-finding dialog over the main menu, while the player is queued.</summary>
        FindingMatch,
        /// <summary>The nations of the match and the countdown to the round's start.</summary>
        Briefing,
        /// <summary>The round, with the player's arsenal.</summary>
        Match,
        /// <summary>The round goes on without the player's nation, or the player has no nation in it.</summary>
        Eliminated,
        /// <summary>The round's result.</summary>
        RoundOver,
    }

    public static class ClientScreenExtensions
    {
        /// <summary>Whether <paramref name="screen"/> shows a match rather than the menu.</summary>
        public static bool ShowsMatch(this ClientScreen screen) =>
            screen != ClientScreen.Menu && screen != ClientScreen.FindingMatch;

        /// <summary>
        /// Whether <paramref name="screen"/> shows the running round: its clock and controls, with the globe framed
        /// above them.
        /// </summary>
        public static bool ShowsRound(this ClientScreen screen) =>
            screen == ClientScreen.Match || screen == ClientScreen.Eliminated;
    }
}
