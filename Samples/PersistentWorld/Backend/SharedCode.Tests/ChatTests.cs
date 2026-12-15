using Metaplay.Core;
using Metaplay.Core.Math;
using Metaplay.Core.Model;
using Metaplay.Core.Serialization;
using NUnit.Framework;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Game.Logic.Tests
{
    /// <summary>
    /// Tests of a world's chat.
    /// The tests cover:
    /// <list type="bullet">
    /// <item>posting a message, and telling only its sender when the world refuses it;</item>
    /// <item>the rules for a message's text;</item>
    /// <item>the window of recent messages that the world keeps;</item>
    /// <item>the chat being transient: it is sent to clients and checksummed, but never saved.</item>
    /// </list>
    /// The chat rate limit is tested elsewhere: the token bucket in <c>TokenBucketTests</c>, and the world actor's buckets, one for
    /// each player, in the server's <c>ChatRateLimitsTests</c>.
    /// </summary>
    [TestFixture]
    public class ChatTests
    {
        static readonly EntityId Alice = EntityId.Create(EntityKindCore.Player, 1);
        static readonly EntityId Bob   = EntityId.Create(EntityKindCore.Player, 2);

        [OneTimeSetUp]
        public async Task SetUp() => await TestModels.LoadConfigAsync();

        static GlobalConfig Global => TestModels.Config.Global;

        /// <summary>Creates a world with Alice and Bob in it, under their own names.</summary>
        static WorldModel WorldWithAliceAndBob()
        {
            WorldModel world = TestModels.CreateWorld();
            TestModels.Execute(world, new WorldPlayerArrived(Alice, "Alice", new Outfit()));
            TestModels.Execute(world, new WorldPlayerArrived(Bob, "Bob", new Outfit()));
            return world;
        }

        /// <summary>Posts a message from <paramref name="sender"/>, as the world does once the message has passed its checks and the filter.</summary>
        static MetaActionResult Say(WorldModel world, EntityId sender, string text) => TestModels.Execute(world, new WorldPostChatMessage(sender, text));

        /// <summary>Records the refusals that a client would hear of.</summary>
        sealed class RefusalListener : IWorldModelClientListener
        {
            public readonly List<(EntityId Player, string Text, ChatRefusal Refusal)> Refused = new List<(EntityId, string, ChatRefusal)>();

            public void OnMoveRefused(EntityId playerId, IntVector2 destination, MetaActionResult result) { }
            public void OnChatRefused(EntityId playerId, string text, ChatRefusal refusal) => Refused.Add((playerId, text, refusal));
        }

        // Posting, and refusing.

        [Test]
        public void AMessage_IsPostedWithItsSender_TheirNameAndTheWorldsTime()
        {
            WorldModel world = WorldWithAliceAndBob();
            TestModels.SetTime(world, TestModels.T0 + MetaDuration.FromSeconds(42));

            MetaActionResult result = Say(world, Alice, "Hello, world!");

            Assert.That(result, Is.EqualTo(MetaActionResult.Success));
            WorldChatMessage message = world.Chat.Messages.Single();
            Assert.That(message.Id, Is.EqualTo(1));
            Assert.That(message.Sender, Is.EqualTo(Alice));
            Assert.That(message.SenderName, Is.EqualTo("Alice"));
            Assert.That(message.Text, Is.EqualTo("Hello, world!"));
            Assert.That(message.SentAt, Is.EqualTo(TestModels.T0 + MetaDuration.FromSeconds(42)));
            Assert.That(world.Chat.LatestMessageId, Is.EqualTo(1));
        }

        [Test]
        public void TheSendersName_IsTheOneTheyHadWhenTheySentIt()
        {
            WorldModel world = WorldWithAliceAndBob();
            Say(world, Alice, "Before");
            TestModels.Execute(world, new WorldPlayerLeft(Alice));
            TestModels.Execute(world, new WorldPlayerArrived(Alice, "Alice Renamed", new Outfit()));
            Say(world, Alice, "After");
            TestModels.Execute(world, new WorldPlayerLeft(Alice));

            Assert.That(world.Chat.Messages.Select(m => m.SenderName), Is.EqualTo(new[] { "Alice", "Alice Renamed" }));
        }

        [Test]
        public void APostedMessage_RunsTheSameOnAClientsCopy()
        {
            WorldModel server = WorldWithAliceAndBob();
            WorldModel client = TestModels.ClientCopyOf(server);
            WorldPostChatMessage post = new WorldPostChatMessage(Alice, "Hi 👋");

            Assert.That(TestModels.Execute(server, post), Is.EqualTo(MetaActionResult.Success));
            Assert.That(TestModels.Execute(client, post), Is.EqualTo(MetaActionResult.Success));

            Assert.That(client.Chat.Messages.Single().Text, Is.EqualTo("Hi 👋"));
            Assert.That(TestModels.Checksummed(client), Is.EqualTo(TestModels.Checksummed(server)));
        }

        [Test]
        public void AMessageWhoseSenderLeftWhileTheFilterWorked_IsNotPosted()
        {
            WorldModel world = WorldWithAliceAndBob();
            TestModels.Execute(world, new WorldPlayerLeft(Alice));

            Assert.That(TestModels.Execute(world, new WorldPostChatMessage(Alice, "Too late")), Is.EqualTo(ActionResults.PlayerNotInWorld));
            Assert.That(world.Chat.Messages, Is.Empty);
        }

        /// <summary>
        /// When the world refuses a message, it tells only its sender, with a per-member action that only the sender's client runs.
        /// The message isn't posted, and the client's copy still agrees with the server's, which doesn't run the action.
        /// </summary>
        [Test]
        public void ARefusedMessage_IsNotPosted_AndOnlyItsSenderIsTold()
        {
            WorldModel      server   = WorldWithAliceAndBob();
            WorldModel      alices   = TestModels.ClientCopyOf(server);
            RefusalListener listener = new RefusalListener();
            alices.ClientListener = listener;
            WorldAction refusal = MetaSerialization.CloneTagged<WorldAction>(new WorldChatRefused(Alice, "Rude words", ChatRefusal.NotAllowed), MetaSerializationFlags.SendOverNetwork, logicVersion: null, resolver: TestModels.Config);

            Assert.That(TestModels.Execute(alices, refusal), Is.EqualTo(MetaActionResult.Success));

            Assert.That(listener.Refused.Single(), Is.EqualTo((Alice, "Rude words", ChatRefusal.NotAllowed)));
            Assert.That(alices.Chat.Messages, Is.Empty);
            Assert.That(TestModels.Checksummed(alices), Is.EqualTo(TestModels.Checksummed(server)));
        }

        // What is refused, and what isn't.

        [TestCase(null)]
        [TestCase("")]
        [TestCase("   ")]
        [TestCase(" \n\t ")]
        public void AMessageWithNothingInIt_IsRefused(string text)
        {
            Assert.That(ChatText.Check(text, Global.ChatMaxMessageLength), Is.EqualTo(ChatRefusal.Empty));
        }

        [TestCase("Hello!")]
        [TestCase("x")]
        [TestCase("  hi  ")]
        [TestCase("Crème brûlée")]
        [TestCase("I'm a 👩‍🌾 now")]
        public void AMessage_IsAccepted(string text)
        {
            Assert.That(ChatText.Check(text, Global.ChatMaxMessageLength), Is.EqualTo(ChatRefusal.None));
        }

        [Test]
        public void TheLengthLimit_CountsTheTrimmedText_UpToTheConfiguredMaximum()
        {
            int max = Global.ChatMaxMessageLength;

            Assert.That(ChatText.Check(new string('a', max), max), Is.EqualTo(ChatRefusal.None));
            Assert.That(ChatText.Check(new string('a', max + 1), max), Is.EqualTo(ChatRefusal.TooLong));
            Assert.That(ChatText.Check("  " + new string('a', max) + "  ", max), Is.EqualTo(ChatRefusal.None), "the whitespace at either end doesn't count");
            // An emoji outside the basic plane is two UTF-16 units, so it counts as two characters.
            Assert.That(ChatText.Check(string.Concat(Enumerable.Repeat("🌱", max / 2)), max), Is.EqualTo(ChatRefusal.None));
            Assert.That(ChatText.Check(string.Concat(Enumerable.Repeat("🌱", max / 2 + 1)), max), Is.EqualTo(ChatRefusal.TooLong));
        }

        // The window of recent messages.

        [Test]
        public void TheWindow_KeepsTheNewestMessages_AndDropsTheOldest()
        {
            WorldModel world = WorldWithAliceAndBob();
            int keep = Global.ChatRecentMessages;
            int sent = keep * 2 + 3;

            for (int i = 1; i <= sent; i++)
                Assert.That(Say(world, i % 2 == 0 ? Alice : Bob, $"Message {i}"), Is.EqualTo(MetaActionResult.Success));

            List<WorldChatMessage> messages = world.Chat.Messages;
            Assert.That(messages.Count, Is.EqualTo(keep));
            Assert.That(messages.Select(m => m.Id), Is.EqualTo(Enumerable.Range(sent - keep + 1, keep)));
            Assert.That(messages.First().Text, Is.EqualTo($"Message {sent - keep + 1}"));
            Assert.That(messages.Last().Text, Is.EqualTo($"Message {sent}"));
            Assert.That(world.Chat.NextMessageId, Is.EqualTo(sent + 1));
        }

        [Test]
        public void TheWindow_ShrinksToASmallerSizeOnTheNextMessage()
        {
            WorldChat chat = new WorldChat();
            for (int i = 0; i < 10; i++)
                chat.Add(Alice, "Alice", $"m{i}", TestModels.T0, keep: 10);

            chat.Add(Alice, "Alice", "last", TestModels.T0, keep: 3);

            Assert.That(chat.Messages.Select(m => m.Text), Is.EqualTo(new[] { "m8", "m9", "last" }));
        }

        // The chat is transient: it is sent to clients and checksummed, but never saved.

        [Test]
        public void ASavedWorld_HasNoChat_AndNumbersMessagesFromOneAgain()
        {
            WorldModel world = WorldWithAliceAndBob();
            Say(world, Alice, "Anyone here?");
            Say(world, Bob, "Hi!");

            WorldModel restored = TestModels.RestoreWorld(TestModels.Save(world), TestModels.T0 + MetaDuration.FromMinutes(5));

            Assert.That(restored.Chat.Messages, Is.Empty);
            Assert.That(restored.Chat.NextMessageId, Is.EqualTo(1));
            Assert.That(restored.Name, Is.EqualTo(world.Name));

            TestModels.Execute(restored, new WorldPlayerArrived(Alice, "Alice", new Outfit()));
            Assert.That(Say(restored, Alice, "Back again"), Is.EqualTo(MetaActionResult.Success));
            Assert.That(restored.Chat.Messages.Single().Id, Is.EqualTo(1));
        }

        [Test]
        public void APlayerArrivingMidConversation_GetsTheChat_AndAgreesWithTheServersChecksum()
        {
            WorldModel server = WorldWithAliceAndBob();
            Say(server, Alice, "Anyone here?");
            Say(server, Bob, "Hi!");

            // Carol arrives, and her client gets the model as the world sends it.
            EntityId carol = EntityId.Create(EntityKindCore.Player, 3);
            TestModels.Execute(server, new WorldPlayerArrived(carol, "Carol", new Outfit()));
            WorldModel joined = TestModels.ClientCopyOf(server);

            Assert.That(joined.Chat.Messages.Select(m => (m.SenderName, m.Text)), Is.EqualTo(new[] { ("Alice", "Anyone here?"), ("Bob", "Hi!") }));
            Assert.That(TestModels.Checksummed(joined), Is.EqualTo(TestModels.Checksummed(server)));

            // The conversation carries on the same on both copies.
            WorldAction next = new WorldPostChatMessage(Alice, "Welcome, Carol");
            TestModels.Execute(server, next);
            TestModels.Execute(joined, next);
            Assert.That(TestModels.Checksummed(joined), Is.EqualTo(TestModels.Checksummed(server)));
            Assert.That(joined.Chat.Messages.Last().Id, Is.EqualTo(3));
        }

        [Test]
        public void TheChat_IsPartOfTheChecksum()
        {
            WorldModel a = WorldWithAliceAndBob();
            WorldModel b = WorldWithAliceAndBob();
            Say(a, Alice, "Only in one");

            Assert.That(TestModels.Checksummed(a), Is.Not.EqualTo(TestModels.Checksummed(b)));
        }
    }
}
