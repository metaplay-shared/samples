using Game.Logic;
using Metaplay.Core;
using WebClient.Components.Chat;

namespace WebClient.Tests
{
    /// <summary>
    /// Tests the speech bubbles over the characters on the map (<see cref="ChatBubbles"/>), without a browser:
    /// <list type="bullet">
    /// <item>each sender's newest message shows for its time, and replaces the sender's older bubble;</item>
    /// <item>the messages from before the player arrived don't show;</item>
    /// <item>a message sent after the moment drawn doesn't show yet;</item>
    /// <item>a line that the world says itself has no bubble.</item>
    /// </list>
    /// The chat is the tests' own, and each message is added to it at the time the test gives.
    /// </summary>
    [TestFixture]
    public class ChatBubblesTests
    {
        static readonly MetaTime T0    = MetaTime.FromMillisecondsSinceEpoch(1_700_000_000_000);
        static readonly EntityId Alice = EntityId.Create(EntityKindCore.Player, 1);
        static readonly EntityId Bob   = EntityId.Create(EntityKindCore.Player, 2);

        /// <summary>How many messages the tests' chat keeps: more than any test sends.</summary>
        const int Keep = 50;

        static MetaTime At(double seconds) => T0 + MetaDuration.FromMilliseconds((long)(seconds * 1000));

        /// <summary>Adds a message from <paramref name="sender"/> to the chat, sent <paramref name="seconds"/> after <see cref="T0"/>.</summary>
        static void Say(WorldChat chat, double seconds, EntityId sender, string text)
            => chat.Add(sender, sender == Alice ? "Alice" : "Bob", text, At(seconds), Keep);

        [Test]
        public void ABubble_ShowsTheSendersNewestMessage_ForItsTime()
        {
            WorldChat chat = new WorldChat();
            Say(chat, 0, Alice, "First");
            Say(chat, 2, Bob, "Hi Alice");
            Say(chat, 3, Alice, "Second");

            // Alice's newer message replaces her bubble.
            // The newest bubble is last, so that it is drawn on top.
            Assert.That(ChatBubbles.At(chat, 0, At(3.5)).Select(b => (b.Sender, b.Text)),
                Is.EqualTo(new[] { (Bob, "Hi Alice"), (Alice, "Second") }));

            // Each bubble goes away once it has been shown for ShownFor, which is 6 seconds: Bob's at 2 + 6 seconds, and Alice's at
            // 3 + 6 seconds.
            double shown = ChatBubbles.ShownFor.Milliseconds / 1000.0;
            Assert.That(ChatBubbles.At(chat, 0, At(2 + shown - 0.001)).Select(b => b.Text), Is.EqualTo(new[] { "Hi Alice", "Second" }));
            Assert.That(ChatBubbles.At(chat, 0, At(2 + shown)).Select(b => b.Text), Is.EqualTo(new[] { "Second" }));
            Assert.That(ChatBubbles.At(chat, 0, At(3 + shown)), Is.Empty);
        }

        [Test]
        public void ABubble_ShownForAnotherTime_GoesAfterThatTime()
        {
            WorldChat chat = new WorldChat();
            Say(chat, 0, Alice, "Quick");
            MetaDuration shownFor = MetaDuration.FromMilliseconds(1500);

            Assert.That(ChatBubbles.At(chat, 0, At(1.499), shownFor).Single().Text, Is.EqualTo("Quick"));
            Assert.That(ChatBubbles.At(chat, 0, At(1.5), shownFor), Is.Empty);
        }

        [Test]
        public void MessagesFromBeforeThePlayerArrived_DontShowAsBubbles()
        {
            WorldChat chat = new WorldChat();
            Say(chat, 0, Alice, "Before");
            int shownAfter = chat.LatestMessageId;
            Say(chat, 1, Bob, "After");

            Assert.That(ChatBubbles.At(chat, shownAfter, At(1.5)).Select(b => b.Text), Is.EqualTo(new[] { "After" }));
            // Alice's message isn't shown, even though it is recent.
            Assert.That(ChatBubbles.At(chat, shownAfter, At(1.5)).Any(b => b.Sender == Alice), Is.False);
        }

        [Test]
        public void ABubble_ForAMessageAheadOfTheDrawingTime_WaitsForIt_AndHidesTheOlderOne()
        {
            WorldChat chat = new WorldChat();
            Say(chat, 0, Alice, "Old");
            Say(chat, 1, Alice, "New");

            // The client draws the world for a moment before the newest message was sent.
            // So the newest message's bubble isn't shown yet, and the older message's bubble doesn't show in its place either.
            Assert.That(ChatBubbles.At(chat, 0, At(0.95)), Is.Empty);
            Assert.That(ChatBubbles.At(chat, 0, At(1)).Single().Text, Is.EqualTo("New"));
        }

        /// <summary>
        /// A "system line", such as the world's line saying who found a treasure, has no sender, so there is no character to show it
        /// over.
        /// </summary>
        [Test]
        public void ALineTheWorldSays_HasNoBubble()
        {
            WorldChat chat = new WorldChat();
            chat.AddSystemLine("Alice found the treasure!", At(0), Keep);

            Assert.That(ChatBubbles.At(chat, 0, At(0)), Is.Empty);
        }
    }
}
