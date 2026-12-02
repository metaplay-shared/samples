// TEST CODE. Not part of the game: see ClientTesting/README.md.

// The test project that plays the web client compiles this file too, with nullable annotations on.
#nullable disable

using System;
using System.Collections.Generic;
using Game.ClientCore;

namespace Game.ClientTesting
{
    /// <summary>Where a client's connection to the game server is, for the autoplay scenarios.</summary>
    public enum AutoplayConnection
    {
        /// <summary>Connecting, for the first time or again on the client's own initiative.</summary>
        Connecting,
        Connected,
        /// <summary>The session failed to start or was lost, and the client waits for the player.</summary>
        Lost,
    }

    /// <summary>
    /// Test code: what an autoplay scenario reads from the client it plays, as plain values, so that a client in
    /// another process can hand it over as text. Every client fills it the same way, with
    /// <c>AutoplayStateReader</c>.
    /// </summary>
    public sealed class AutoplayState
    {
        public AutoplayConnection Connection { get; set; }

        public ClientScreen Screen { get; set; }

        /// <summary>The local player's id, or null before the first session.</summary>
        public string PlayerId { get; set; }

        /// <summary>Whether the menu's Play can be pressed.</summary>
        public bool CanPressPlay { get; set; }

        /// <summary>Whether the player is waiting in the matchmaking queue.</summary>
        public bool IsInQueue { get; set; }

        /// <summary>Whether Start now and Leave queue can be pressed.</summary>
        public bool CanActInQueue { get; set; }

        /// <summary>How many Play and Leave queue requests the server has not answered yet.</summary>
        public int UnansweredRequests { get; set; }

        /// <summary>Whether the connection overlay offers Reconnect.</summary>
        public bool CanPressReconnect { get; set; }

        /// <summary>The id of the match the player is in, or null.</summary>
        public string MatchId { get; set; }

        /// <summary>The names of the match's nations, the local player's marked with " (you)". Empty outside a match.</summary>
        public IReadOnlyList<string> Nations { get; set; } = Array.Empty<string>();

        /// <summary>The megatons of the warheads the player can arm, from the smallest up.</summary>
        public IReadOnlyList<int> ReadyWarheads { get; set; } = Array.Empty<int>();

        /// <summary>The megatons of the armed warhead, or null when none is armed.</summary>
        public int? ArmedWarhead { get; set; }

        /// <summary>The cities the globe offers as targets for the armed warhead.</summary>
        public IReadOnlyList<int> TargetableCities { get; set; } = Array.Empty<int>();

        /// <summary>The missiles the globe shows in flight, each as its id and the nation that launched it.</summary>
        public IReadOnlyList<string> MissilesInFlight { get; set; } = Array.Empty<string>();

        /// <summary>The seconds left of the round, or null outside an active round.</summary>
        public double? SecondsUntilRoundEnd { get; set; }

        /// <summary>How the round ended for the player (Won, Lost or Draw), or null before the round is over.</summary>
        public string Result { get; set; }

        /// <summary>Whether the client shows a match rather than the menu.</summary>
        public bool ShowsMatch => Screen.ShowsMatch();

        /// <summary>Whether the client is on the menu in a session, with Play ready to press.</summary>
        public bool IsOnMenuReadyToPlay => Connection == AutoplayConnection.Connected && Screen == ClientScreen.Menu && CanPressPlay;

        /// <summary>The state in one line, for a failure message.</summary>
        public string Describe() =>
            $"connection {Connection}, screen {Screen}, match {MatchId ?? "none"}, " +
            $"{(CanPressPlay ? "can" : "cannot")} press Play, {(IsInQueue ? "in" : "not in")} the queue, " +
            $"ready warheads [{string.Join(", ", ReadyWarheads)}], armed {(ArmedWarhead.HasValue ? ArmedWarhead.Value.ToString() : "none")}, " +
            $"{TargetableCities.Count} targetable cities";
    }
}
