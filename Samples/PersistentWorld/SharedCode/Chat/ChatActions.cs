using Metaplay.Core;
using Metaplay.Core.Model;

namespace Game.Logic
{
    /// <summary>
    /// Adds a player's message to the world's chat (<see cref="WorldModel.Chat"/>), under the name of the sender's character and the
    /// world's current time.
    /// The chat drops its oldest message if it is full.
    /// <para>
    /// The world's actor issues this for a message that a player has sent (<see cref="WorldSendChat"/>), once the message has passed the
    /// world's checks and the server's chat filter, with the text that the filter returned.
    /// It is refused if the sender has left the world while the filter worked.
    /// </para>
    /// </summary>
    [ModelAction(ActionCodes.WorldPostChatMessage)]
    public class WorldPostChatMessage : WorldServerAction
    {
        public EntityId Sender { get; private set; }
        public string   Text   { get; private set; }

        WorldPostChatMessage() { }

        public WorldPostChatMessage(EntityId sender, string text)
        {
            Sender = sender;
            Text   = text;
        }

        public override MetaActionResult InvokeExecute(WorldModel model, bool commit)
        {
            WorldCharacter character = model.Characters.GetValueOrDefault(Sender);
            if (character == null)
                return ActionResults.PlayerNotInWorld;

            if (commit)
                model.Chat.Add(Sender, character.DisplayName, Text, model.CurrentTime, keep: model.SharedConfig.Global.ChatRecentMessages);
            return MetaActionResult.Success;
        }
    }

    /// <summary>
    /// Tells the sender of a chat message why the world refused it, so that it isn't posted (<see cref="WorldSendChat"/>):
    /// the sender is over their chat rate limit, or the server's chat filter didn't allow the message.
    /// The world's actor issues this as a per-member action, which only the sender's client runs, so no one else learns of the message.
    /// </summary>
    [ModelAction(ActionCodes.WorldChatRefused)]
    public class WorldChatRefused : WorldServerAction
    {
        public EntityId    Sender  { get; private set; }
        public string      Text    { get; private set; }
        public ChatRefusal Refusal { get; private set; }

        WorldChatRefused() { }

        public WorldChatRefused(EntityId sender, string text, ChatRefusal refusal)
        {
            Sender  = sender;
            Text    = text;
            Refusal = refusal;
        }

        public override MetaActionResult InvokeExecute(WorldModel model, bool commit)
        {
            if (commit)
                model.ClientListener.OnChatRefused(Sender, Text, Refusal);
            return MetaActionResult.Success;
        }
    }
}
