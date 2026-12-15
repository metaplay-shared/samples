using Game.Logic;

namespace WebClient.Components.Chat;

/// <summary>How the chat sheet shows senders, and what it says when a message can't be sent.</summary>
public static class ChatStyle
{
    /// <summary>
    /// How many colours there are for senders' names: the classes <c>chat-name-0</c> to <c>chat-name-7</c> in <c>css/chat.css</c>.
    /// </summary>
    public const int NumNameColors = 8;

    /// <summary>
    /// Returns the index of the colour that a sender's name is drawn in.
    /// The colour is picked by a hash of the name itself (FNV-1a over its characters), so that a name has the same colour on
    /// every client and in every message.
    /// </summary>
    public static int NameColorIndex(string name)
    {
        uint hash = 2166136261;
        foreach (char ch in name ?? string.Empty)
        {
            hash ^= ch;
            hash *= 16777619;
        }
        return (int)(hash % NumNameColors);
    }

    /// <summary>Returns the CSS class of the colour that <paramref name="name"/> is drawn in.</summary>
    public static string NameClass(string name) => $"chat-name-{NameColorIndex(name)}";

    /// <summary>Returns why a message can't be sent, as one line for the player.</summary>
    public static string RefusalText(ChatRefusal refusal, int maxLength) => refusal switch
    {
        ChatRefusal.Empty      => "Write something first.",
        ChatRefusal.TooLong    => $"That's too long: a message can be at most {maxLength} characters.",
        ChatRefusal.TooFast    => "You're sending messages quickly. Wait a moment.",
        ChatRefusal.NotAllowed => "That message isn't allowed.",
        _                      => "That message couldn't be sent.",
    };
}
