using Game.Server.World;
using Metaplay.Core;
using NUnit.Framework;
using System;
using System.Linq;
using System.Threading.Tasks;

namespace Game.Logic.Tests
{
    /// <summary>
    /// Tests of <see cref="ChatFilterQueue"/>, which keeps the chat messages that wait for the chat filter, so that the world posts each
    /// sender's messages in the order they were sent, whatever order the filter answers in.
    /// </summary>
    [TestFixture]
    public class ChatFilterQueueTests
    {
        static readonly EntityId Alice = EntityId.Create(EntityKindCore.Player, 1);
        static readonly EntityId Bob   = EntityId.Create(EntityKindCore.Player, 2);

        [Test]
        public void ASendersMessages_ComeBackInTheOrderTheyWereSent_WhateverOrderTheFilterAnswersIn()
        {
            ChatFilterQueue queue = new ChatFilterQueue();
            TaskCompletionSource<string> first  = new TaskCompletionSource<string>();
            TaskCompletionSource<string> second = new TaskCompletionSource<string>();
            TaskCompletionSource<string> third  = new TaskCompletionSource<string>();
            queue.Add(Alice, "one", first.Task);
            queue.Add(Alice, "two", second.Task);
            queue.Add(Alice, "three", third.Task);

            second.SetResult("two");
            Assert.That(queue.TakeReady(Alice), Is.Empty, "the first message holds back the second");

            first.SetResult("one");
            Assert.That(queue.TakeReady(Alice).Select(message => message.Filtered), Is.EqualTo(new[] { "one", "two" }));

            third.SetResult("three");
            Assert.That(queue.TakeReady(Alice).Select(message => message.Filtered), Is.EqualTo(new[] { "three" }));
            Assert.That(queue.Count, Is.Zero);
        }

        [Test]
        public void OneSendersWaitingMessage_DoesntHoldBackAnotherSenders()
        {
            ChatFilterQueue queue = new ChatFilterQueue();
            queue.Add(Alice, "slow", new TaskCompletionSource<string>().Task);
            queue.Add(Bob, "quick", Task.FromResult("quick"));

            Assert.That(queue.TakeReady(Bob).Single().Filtered, Is.EqualTo("quick"));
            Assert.That(queue.TakeReady(Alice), Is.Empty);
            Assert.That(queue.Count, Is.EqualTo(1));
        }

        [Test]
        public void ARefusedOrFailedMessage_ComesBackWithNoTextToPost_InItsPlace()
        {
            ChatFilterQueue queue = new ChatFilterQueue();
            queue.Add(Alice, "rude", Task.FromResult<string>(null));
            queue.Add(Alice, "broken", Task.FromException<string>(new InvalidOperationException("filter down")));
            queue.Add(Alice, "fine", Task.FromResult("fine"));

            FilteredChat[] ready = queue.TakeReady(Alice).ToArray();

            Assert.That(ready.Select(message => (message.Text, message.Filtered)), Is.EqualTo(new[] { ("rude", (string)null), ("broken", null), ("fine", "fine") }));
            Assert.That(ready[0].Error, Is.Null, "a refusal is an answer");
            Assert.That(ready[1].Error?.Message, Is.EqualTo("filter down"));
        }
    }
}
