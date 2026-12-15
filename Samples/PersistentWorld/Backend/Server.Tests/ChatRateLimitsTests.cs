using Game.Server.World;
using Metaplay.Core;
using Metaplay.Core.Model;
using NUnit.Framework;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Game.Logic.Tests
{
    /// <summary>
    /// Tests of the world actor's chat rate limiters (<see cref="ChatRateLimits"/>), one for each player who has chatted lately.
    /// The token bucket itself is tested in <c>TokenBucketTests</c>.
    /// </summary>
    [TestFixture]
    public class ChatRateLimitsTests
    {
        static readonly EntityId Alice = EntityId.Create(EntityKindCore.Player, 1);
        static readonly EntityId Bob   = EntityId.Create(EntityKindCore.Player, 2);

        [OneTimeSetUp]
        public async Task SetUp() => await TestModels.LoadConfigAsync();

        static SharedGameConfig Config => TestModels.Config;
        static GlobalConfig     Global => Config.Global;

        [Test]
        public void TheLimits_ArePerPlayer()
        {
            ChatRateLimits limits = new ChatRateLimits();
            MetaTime       now    = TestModels.T0;

            for (int i = 0; i < Global.ChatBurst; i++)
                Assert.That(limits.TryTake(Alice, now, Config), Is.True);
            Assert.That(limits.TryTake(Alice, now, Config), Is.False);
            Assert.That(limits.TryTake(Bob, now, Config), Is.True, "Alice's messages don't use up Bob's");
        }

        /// <summary>How long a limiter that has been used up takes to fill again, with the shipped config.</summary>
        static MetaDuration TimeToFill => MetaDuration.FromMilliseconds(Global.ChatBurst * 60_000L / Global.ChatMessagesPerMinute);

        [Test]
        public void ALimit_IsDroppedOnlyOnceFullAgain()
        {
            ChatRateLimits limits = new ChatRateLimits();
            MetaTime       now    = TestModels.T0;
            for (int i = 0; i < Global.ChatBurst; i++)
                Assert.That(limits.TryTake(Alice, now, Config), Is.True);

            // A second later, Alice's limiter is still used up.
            Assert.That(limits.TryTake(Alice, now + MetaDuration.FromSeconds(1), Config), Is.False);

            // Just short of full, the limiter is kept.
            // Once it is full, the next message by anyone drops it.
            limits.Prune(now + TimeToFill - MetaDuration.FromMilliseconds(1));
            Assert.That(limits.Count, Is.EqualTo(1));
            Assert.That(limits.TryTake(Bob, now + TimeToFill, Config), Is.True);
            Assert.That(limits.Count, Is.EqualTo(1), "only Bob's is left");

            // A dropped limiter comes back full, as it would have been anyway.
            for (int i = 0; i < Global.ChatBurst; i++)
                Assert.That(limits.TryTake(Alice, now + TimeToFill, Config), Is.True);
            Assert.That(limits.TryTake(Alice, now + TimeToFill, Config), Is.False);
        }
    }
}
