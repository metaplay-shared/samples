using System;
using Game.Logic;

namespace Game.ClientCore
{
    /// <summary>The countdowns the menu and the match show.</summary>
    public static class Countdown
    {
        /// <summary>Whole seconds, rounded up, as "m:ss" from a minute up and as plain seconds below that.</summary>
        public static string Format(double seconds)
        {
            int total = (int)Math.Ceiling(seconds);
            int minutes = total / 60;
            int secs = total % 60;
            return minutes > 0 ? $"{minutes}:{secs:D2}" : secs.ToString();
        }

        /// <summary>
        /// Seconds on the match's timeline from <paramref name="currentTickFractional"/> until <paramref name="tick"/>,
        /// and 0 once the tick has passed.
        /// </summary>
        public static double ComputeSecondsUntil(double currentTickFractional, long tick) =>
            Math.Max(0, (tick - currentTickFractional) / MatchModel.TicksPerSecondConst);
    }

    /// <summary>
    /// The text of one countdown, made again only when its whole seconds change. A client that shows it every frame
    /// can tell a new second by the string's reference, and nothing is allocated in between.
    /// </summary>
    public sealed class CountdownText
    {
        readonly Func<int, string> _format;
        int                        _wholeSeconds = -1;
        string                     _text;

        /// <param name="format">The text for a number of whole seconds, or null for <see cref="Countdown.Format"/>.</param>
        public CountdownText(Func<int, string> format = null)
        {
            _format = format ?? (wholeSeconds => Countdown.Format(wholeSeconds));
        }

        /// <summary>The text for <paramref name="seconds"/>, rounded up to whole seconds.</summary>
        public string Show(double seconds)
        {
            int wholeSeconds = (int)Math.Ceiling(seconds);
            if (wholeSeconds != _wholeSeconds)
            {
                _wholeSeconds = wholeSeconds;
                _text         = _format(wholeSeconds);
            }
            return _text;
        }
    }
}
