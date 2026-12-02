// TEST CODE. Not part of the game: see ClientTesting/README.md.

// The test project that plays the web client compiles this file too, with nullable annotations on.
#nullable disable

using System;

namespace Game.ClientTesting
{
    /// <summary>
    /// Test code: the lines an autoplay run writes, which are all a test process knows of a client it started. Every
    /// line starts with <see cref="Prefix"/>. A run ends with one verdict line. A milestone line tells the test
    /// process that the scenario has reached a point where the test acts, and a fact line gives it a named value.
    /// </summary>
    public static class AutoplayLog
    {
        public const string Prefix = "[Autoplay] ";

        /// <summary>The reconnect scenario is on the menu, and the test may stop the game server.</summary>
        public const string ServerMayStopMilestone = "server-may-stop";

        /// <summary>The reconnect scenario has seen the connection lost, and the test may start the game server again.</summary>
        public const string ServerMayStartMilestone = "server-may-start";

        /// <summary>The id of the match the scenario played.</summary>
        public const string MatchFact = "match";

        /// <summary>The match scenario is on the menu, and waits for the test's signal to press Play.</summary>
        public const string OnMenuMilestone = "on-menu";

        /// <summary>The match scenario is in the queue, and waits for the test's signal to press Start now.</summary>
        public const string QueuedMilestone = "queued";

        /// <summary>The player has a seat in a match, so the player is out of the matchmaker's queue.</summary>
        public const string SeatedMilestone = "seated";

        public static string FormatStep(string text) => Prefix + text;

        public static string FormatMilestone(string name) => $"{Prefix}milestone {name}";

        public static string FormatFact(string name, string value) => $"{Prefix}fact {name}={value}";

        public static string FormatVerdict(bool passed, string detail) => $"{Prefix}{(passed ? "PASSED" : "FAILED")}: {detail}";

        /// <summary>Whether <paramref name="line"/>, which may have an engine's own text before the prefix, is a run's verdict.</summary>
        public static bool TryParseVerdict(string line, out bool passed, out string detail)
        {
            passed = false;
            detail = null;
            if (!TryGetText(line, out string text))
                return false;
            if (text.StartsWith("PASSED: ", StringComparison.Ordinal))
                passed = true;
            else if (!text.StartsWith("FAILED: ", StringComparison.Ordinal))
                return false;
            detail = text.Substring("PASSED: ".Length);
            return true;
        }

        public static bool TryParseMilestone(string line, out string name)
        {
            name = null;
            if (!TryGetText(line, out string text) || !text.StartsWith("milestone ", StringComparison.Ordinal))
                return false;
            name = text.Substring("milestone ".Length).Trim();
            return true;
        }

        public static bool TryParseFact(string line, out string name, out string value)
        {
            name  = null;
            value = null;
            if (!TryGetText(line, out string text) || !text.StartsWith("fact ", StringComparison.Ordinal))
                return false;
            int separator = text.IndexOf('=');
            if (separator < 0)
                return false;
            name  = text.Substring("fact ".Length, separator - "fact ".Length);
            value = text.Substring(separator + 1).Trim();
            return true;
        }

        /// <summary>The text of an autoplay line after the prefix, wherever on the line the prefix is.</summary>
        static bool TryGetText(string line, out string text)
        {
            int start = line == null ? -1 : line.IndexOf(Prefix, StringComparison.Ordinal);
            text = start < 0 ? null : line.Substring(start + Prefix.Length);
            return start >= 0;
        }
    }
}
