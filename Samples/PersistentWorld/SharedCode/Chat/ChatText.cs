using Metaplay.Core.Model;

namespace Game.Logic
{
    /// <summary>
    /// Why a chat message is refused, or <see cref="None"/> if it may be sent.
    /// The client checks <see cref="Empty"/> and <see cref="TooLong"/> itself, before sending.
    /// The world tells the sender of <see cref="TooFast"/> and <see cref="NotAllowed"/> (<see cref="WorldChatRefused"/>).
    /// </summary>
    [MetaSerializable]
    public enum ChatRefusal
    {
        None,

        /// <summary>There is nothing to send once the text is trimmed.</summary>
        Empty,

        /// <summary>The text is longer than <see cref="GlobalConfig.ChatMaxMessageLength"/> characters once it is trimmed.</summary>
        TooLong,

        /// <summary>The sender is over their chat rate limit (<see cref="ChatRateLimit"/>).</summary>
        TooFast,

        /// <summary>The server's chat filter didn't allow the message.</summary>
        NotAllowed,
    }

    /// <summary>
    /// The rules for a chat message's text: with the whitespace at either end trimmed, it has at least one character and at most
    /// <see cref="GlobalConfig.ChatMaxMessageLength"/>, as .NET counts them (<c>string.Length</c>).
    /// <para>
    /// The client trims what the player typed and checks it, so that it can say why a message can't be sent.
    /// The world checks the text again as the message arrives (<see cref="WorldSendChat"/>), and posts it trimmed.
    /// It drops a message that breaks the rules without telling the sender, because only a modified client sends one.
    /// </para>
    /// </summary>
    public static class ChatText
    {
        /// <summary>
        /// Checks whether <paramref name="text"/>, with the whitespace at either end trimmed, may be sent as a chat message.
        /// Returns <see cref="ChatRefusal.None"/> if it may, and otherwise why not.
        /// </summary>
        public static ChatRefusal Check(string text, int maxLength)
        {
            // A real game would also check which characters the text has, and normalize its Unicode form.
            // The server's chat filter is the place to filter out profanity (IChatFilter).
            int length = text?.Trim().Length ?? 0;
            if (length == 0)
                return ChatRefusal.Empty;
            if (length > maxLength)
                return ChatRefusal.TooLong;
            return ChatRefusal.None;
        }
    }
}
