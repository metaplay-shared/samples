using Metaplay.Core.Config;
using static System.FormattableString;

namespace Game.Logic
{
    /// <summary>
    /// The config build's checks of the chat's values in <c>Global.csv</c>: each must be in its allowed range.
    /// </summary>
    public static class ChatConfigValidation
    {
        /// <summary>The highest value allowed for <see cref="GlobalConfig.ChatMaxMessageLength"/>, as a guard against typos.</summary>
        public const int MaxMessageLength = 500;

        /// <summary>
        /// The highest value allowed for <see cref="GlobalConfig.ChatRecentMessages"/>.
        /// It is bounded because every client in the world holds all of the recent messages.
        /// </summary>
        public const int MaxRecentMessages = 200;

        /// <summary>The highest value allowed for <see cref="GlobalConfig.ChatMessagesPerMinute"/>: one message per second.</summary>
        public const int MaxMessagesPerMinute = 60;

        /// <summary>The highest value allowed for <see cref="GlobalConfig.ChatBurst"/>.</summary>
        public const int MaxBurst = 20;

        /// <summary>Reports each chat value that is out of its range as an error against the <c>Global</c> sheet.</summary>
        public static void Validate(SharedGameConfig config, GameConfigValidationResult result)
        {
            GlobalConfig global = config.Global;
            RequireInRange(result, nameof(GlobalConfig.ChatMaxMessageLength), global.ChatMaxMessageLength, 1, MaxMessageLength);
            RequireInRange(result, nameof(GlobalConfig.ChatRecentMessages), global.ChatRecentMessages, 1, MaxRecentMessages);
            RequireInRange(result, nameof(GlobalConfig.ChatMessagesPerMinute), global.ChatMessagesPerMinute, 1, MaxMessagesPerMinute);
            RequireInRange(result, nameof(GlobalConfig.ChatBurst), global.ChatBurst, 1, MaxBurst);
        }

        static void RequireInRange(GameConfigValidationResult result, string member, int value, int min, int max)
        {
            if (value < min || value > max)
                result.Error("Global", member, Invariant($"{member} is {value}; it must be from {min} to {max}."), columnHint: "Value");
        }
    }
}
