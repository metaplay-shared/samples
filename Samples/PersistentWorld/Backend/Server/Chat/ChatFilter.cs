using Game.Logic;
using Metaplay.Core;
using System.Threading.Tasks;

namespace Game.Server.World
{
    /// <summary>
    /// The game's chat filter: the place to check what players write in a world's chat, for example for offensive words, before it is
    /// posted.
    /// The world's actor asks it about each message that a player sends (<see cref="WorldSendChat"/>) and that has passed the chat's own
    /// checks (<see cref="WorldActor.HandleWorldSendChat"/>).
    /// <para>
    /// It is asynchronous, so that it can ask an external moderation service.
    /// </para>
    /// <para>
    /// This sample game only has the dummy implementation <see cref="PassThroughChatFilter"/>.
    /// </para>
    /// </summary>
    public interface IChatFilter
    {
        /// <summary>
        /// Returns the text to post for <paramref name="text"/> from <paramref name="sender"/>, or null to refuse the message.
        /// The text may differ from what the player wrote, for example with offensive words masked, but it must still pass the chat's own
        /// checks (<see cref="ChatText.Check"/>).
        /// </summary>
        Task<string> FilterAsync(EntityId sender, string text);
    }

    /// <summary>A stub chat filter that allows every message as it is. A game replaces it with its own.</summary>
    public sealed class PassThroughChatFilter : IChatFilter
    {
        public Task<string> FilterAsync(EntityId sender, string text) => Task.FromResult(text);
    }
}
