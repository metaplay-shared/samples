using Metaplay.Core;
using NUnit.Framework;

namespace Game.Logic.Tests
{
    /// <summary>Tests of <see cref="TokenBucket"/>.</summary>
    [TestFixture]
    public class TokenBucketTests
    {
        static readonly MetaTime Start = MetaTime.FromMillisecondsSinceEpoch(1_000_000);

        static MetaTime At(long ms) => Start + MetaDuration.FromMilliseconds(ms);

        /// <summary>A bucket of 5 tokens per second, in bursts of up to 10.</summary>
        static TokenBucket FivePerSecond(MetaTime now, int burst = 10) => new TokenBucket(now, 5, MetaDuration.FromSeconds(1), burst);

        static int TakeAll(TokenBucket bucket, MetaTime now, int attempts)
        {
            int taken = 0;
            for (int ndx = 0; ndx < attempts; ndx++)
            {
                if (bucket.TryTake(now))
                    taken++;
            }
            return taken;
        }

        [Test]
        public void ABurst_IsAllowedUpToItsSize_AndTheRestIsRefused()
        {
            Assert.That(TakeAll(FivePerSecond(Start), Start, 1001), Is.EqualTo(10));
        }

        [Test]
        public void TheAllowance_RefillsAtTheRate()
        {
            TokenBucket bucket = FivePerSecond(Start);
            TakeAll(bucket, Start, 10);

            Assert.That(bucket.TryTake(At(199)), Is.False);
            Assert.That(bucket.TryTake(At(200)), Is.True);
            Assert.That(bucket.TryTake(At(200)), Is.False);
            Assert.That(TakeAll(bucket, At(1200), 100), Is.EqualTo(5));
        }

        /// <summary>A period of a minute: 15 tokens a minute is one every 4 seconds.</summary>
        [Test]
        public void ARatePerMinute_RefillsOneTokenEachPart()
        {
            TokenBucket bucket = new TokenBucket(Start, 15, MetaDuration.FromMinutes(1), burst: 5);
            TakeAll(bucket, Start, 5);

            Assert.That(bucket.TryTake(At(3999)), Is.False);
            Assert.That(bucket.TryTake(At(4000)), Is.True);
            Assert.That(bucket.TryTake(At(4000)), Is.False);
        }

        [Test]
        public void ALongPause_RefillsOnlyUpToTheBurst()
        {
            TokenBucket bucket = FivePerSecond(Start);
            TakeAll(bucket, Start, 10);

            Assert.That(TakeAll(bucket, At(60_000), 100), Is.EqualTo(10));
        }

        [Test]
        public void CanTake_LooksWithoutTaking()
        {
            TokenBucket bucket = FivePerSecond(Start, burst: 1);

            Assert.That(bucket.CanTake(Start), Is.True);
            Assert.That(bucket.CanTake(Start), Is.True);
            Assert.That(bucket.TryTake(Start), Is.True);
            Assert.That(bucket.CanTake(Start), Is.False);
        }

        [Test]
        public void ABucket_IsFull_OnlyOnceItHasRefilledWhatWasTaken()
        {
            TokenBucket bucket = FivePerSecond(Start);
            Assert.That(bucket.IsFull(Start), Is.True);

            bucket.TryTake(Start);
            Assert.That(bucket.IsFull(At(199)), Is.False);
            Assert.That(bucket.IsFull(At(200)), Is.True);
        }

        [Test]
        public void TheClockGoingBack_AddsNothing()
        {
            TokenBucket bucket = FivePerSecond(At(1000), burst: 1);
            Assert.That(bucket.TryTake(At(1000)), Is.True);

            Assert.That(bucket.TryTake(At(0)), Is.False);
            Assert.That(bucket.TryTake(At(1199)), Is.False);
            Assert.That(bucket.TryTake(At(1200)), Is.True);
        }

        [Test]
        public void TakingSteadilyAtTheRate_IsNeverRefused()
        {
            TokenBucket bucket = FivePerSecond(Start);
            for (int ndx = 0; ndx < 100; ndx++)
                Assert.That(bucket.TryTake(At(ndx * 200)), Is.True, $"action {ndx}");
        }
    }
}
