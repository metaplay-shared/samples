using Game.Logic;
using Metaplay.Core;
using WebClient.Components.Chat;

namespace WebClient.Tests
{
    /// <summary>
    /// Tests the count of unread chat messages on the Chat button (<see cref="ChatReadMarker"/>), without a browser.
    /// The chat is the tests' own.
    /// </summary>
    [TestFixture]
    public class ChatReadMarkerTests
    {
        static readonly MetaTime T0    = MetaTime.FromMillisecondsSinceEpoch(1_700_000_000_000);
        static readonly EntityId Alice = EntityId.Create(EntityKindCore.Player, 1);
        static readonly EntityId Bob   = EntityId.Create(EntityKindCore.Player, 2);

        /// <summary>How many messages the tests' chat keeps: more than any test sends.</summary>
        const int Keep = 50;

        static void Say(WorldChat chat, EntityId sender, string text) => chat.Add(sender, sender == Alice ? "Alice" : "Bob", text, T0, Keep);

        [Test]
        public void Unread_CountsOthersMessagesSinceTheChatWasLastSeen()
        {
            WorldChat      chat   = new WorldChat();
            ChatReadMarker marker = new ChatReadMarker();
            Say(chat, Alice, "Before Bob looked");

            // The messages that were there when Bob arrived count as seen.
            marker.OnEntered(chat);
            Assert.That(marker.CountUnread(chat, Bob), Is.EqualTo(0));

            Say(chat, Alice, "One");
            Say(chat, Bob, "Mine");
            Say(chat, Alice, "Two");
            Assert.That(marker.CountUnread(chat, Bob), Is.EqualTo(2), "his own message doesn't count");

            marker.MarkAllSeen(chat);
            Assert.That(marker.CountUnread(chat, Bob), Is.EqualTo(0));
        }
    }
}
