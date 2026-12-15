using Metaplay.Core;
using WebClient.Services;

namespace WebClient.Tests
{
    /// <summary>
    /// Tests of <see cref="WorldDrawingTime"/>, which tracks the moment in time that the client draws the world at, the
    /// "drawing time".
    /// The drawing time extrapolates from the newest tick received, by the real client device time elapsed since that tick arrived,
    /// up to a limit.
    /// It smooths over the jitter in the arrival times of the updates rather than showing it, and it never goes backwards.
    /// <para>
    /// The tests use the web client's settings:
    /// <list type="bullet">
    /// <item>extrapolation of at most 1250 ms: the second between the ticks that the world sends, plus 250 ms;</item>
    /// <item>a smoothing rate change of at most 10 %, and a catch-up time of one second;</item>
    /// <item>a jump straight to the target when the drawing time is off it by more than 250 ms.</item>
    /// </list>
    /// </para>
    /// </summary>
    [TestFixture]
    public class WorldDrawingTimeTests
    {
        static readonly MetaTime     T0       = MetaTime.FromMillisecondsSinceEpoch(1_700_000_000_000);
        static readonly MetaDuration Hold     = MetaDuration.FromMilliseconds(1250);
        static readonly MetaDuration CatchUp  = MetaDuration.FromMilliseconds(1000);
        static readonly MetaDuration JumpOver = MetaDuration.FromMilliseconds(250);

        /// <summary>Returns the model time <paramref name="ms"/> milliseconds after <see cref="T0"/>.</summary>
        static MetaTime Ms(long ms) => T0 + MetaDuration.FromMilliseconds(ms);

        static WorldDrawingTime NewTime(double maxRateChange = 0.1, long jumpOverMs = 250)
            => new WorldDrawingTime(Hold, maxRateChange, CatchUp, MetaDuration.FromMilliseconds(jumpOverMs));

        /// <summary>
        /// Creates a drawing time whose first update arrived at the real client device time of 5000 ms, with the tick at
        /// <see cref="T0"/>, and which has been drawn once at that moment.
        /// </summary>
        static WorldDrawingTime Started(double maxRateChange = 0.1, long jumpOverMs = 250)
        {
            WorldDrawingTime time = NewTime(maxRateChange, jumpOverMs);
            time.OnUpdateArrived(5000, T0);
            Assert.That(time.At(5000, T0), Is.EqualTo(T0));
            return time;
        }

        [Test]
        public void BeforeAnyUpdate_ItIsTheModelsTime()
        {
            WorldDrawingTime time = NewTime();
            Assert.That(time.At(clientNowMs: 5000, modelTime: T0), Is.EqualTo(T0));
            Assert.That(time.At(clientNowMs: 6000, modelTime: Ms(300)), Is.EqualTo(Ms(300)));
        }

        [Test]
        public void TheFirstUpdate_StartsItAtTheTarget_HoweverLongAgoItArrived()
        {
            WorldDrawingTime time = NewTime();
            time.OnUpdateArrived(5000, T0);
            Assert.That(time.At(5400, T0), Is.EqualTo(Ms(400)));
        }

        [Test]
        public void BetweenUpdates_ItRunsOnFromTheNewestTick_ByTheClientsClock()
        {
            WorldDrawingTime time = Started();
            Assert.That(time.At(5400, T0), Is.EqualTo(Ms(400)));
            Assert.That(time.At(6000, T0), Is.EqualTo(Ms(1000)));
        }

        [Test]
        public void TheModelsTime_DoesntMoveItOnceAnUpdateHasArrived()
        {
            WorldDrawingTime time = Started();
            Assert.That(time.At(5400, Ms(900)), Is.EqualTo(Ms(400)), "the model's time isn't a floor");
            Assert.That(time.At(5500, T0 - MetaDuration.FromSeconds(10)), Is.EqualTo(Ms(500)));
        }

        [Test]
        public void WithNoUpdateForTheHold_ItStops_AndRunsOnWithTheNextUpdate()
        {
            WorldDrawingTime time = Started();
            Assert.That(time.At(5000 + 1250, T0), Is.EqualTo(Ms(1250)));
            Assert.That(time.At(5000 + 3000, T0), Is.EqualTo(Ms(1250)));

            // The next update brings ticks up to 1100 ms, which is behind the drawing time.
            // The drawing time doesn't go back: it runs on more slowly, until it stops again at the newest tick plus the
            // extrapolation limit.
            time.OnUpdateArrived(8000, Ms(1100));
            MetaTime at = time.At(8016, Ms(1100));
            Assert.That(at, Is.InRange(Ms(1264), Ms(1266)), "at 90 % of the clock's pace");
            for (long now = 8032; now <= 12_000; now += 16)
                at = time.At(now, Ms(1100));
            Assert.That(at, Is.EqualTo(Ms(1100 + 1250)));
        }

        [Test]
        public void AnUpdateArrivingLaterThanTheOneBefore_SlowsItDown_RatherThanStoppingOrGoingBack()
        {
            WorldDrawingTime time = Started();
            Assert.That(time.At(6100, T0), Is.EqualTo(Ms(1100)));

            // The next update took 100 ms longer to arrive than the one before, so the target is now 100 ms behind the drawing time.
            // The drawing time runs slower than real time, but at no less than 90 % of the speed of real time.
            time.OnUpdateArrived(6100, Ms(1000));
            MetaTime at = time.At(6200, Ms(1000));
            Assert.That(at, Is.LessThan(Ms(1200)));
            Assert.That(at, Is.GreaterThanOrEqualTo(Ms(1190)));
        }

        [Test]
        public void AnUpdateArrivingSoonerThanTheOneBefore_SpeedsItUp_ByNoMoreThanTheLimit()
        {
            WorldDrawingTime time = Started();
            Assert.That(time.At(6000, T0), Is.EqualTo(Ms(1000)));

            // The next update took 100 ms less to arrive than the one before, so the target is 100 ms ahead of the drawing time.
            time.OnUpdateArrived(6000, Ms(1100));
            MetaTime at = time.At(6100, Ms(1100));
            Assert.That(at, Is.GreaterThan(Ms(1100)));
            Assert.That(at, Is.LessThanOrEqualTo(Ms(1110)));
        }

        [Test]
        public void NearTheTarget_ItEasesInProportionToHowFarOffItIs()
        {
            // The drawing time is 50 ms behind the target, and the catch-up time is a second.
            // So the drawing time runs 5 % faster than real time, which is half the limit.
            WorldDrawingTime time = Started();
            time.OnUpdateArrived(5000, Ms(50));
            Assert.That(time.At(5100, Ms(50)), Is.EqualTo(Ms(105)));
        }

        [Test]
        public void OverTime_ItCatchesUpWithTheTarget()
        {
            WorldDrawingTime time = Started();
            time.OnUpdateArrived(5000, Ms(100));

            // The drawing time starts 100 ms behind the target.
            // The catch-up speed is in proportion to the gap, so the gap shrinks exponentially:
            // after the catch-up time of one second, it is about 37 ms (1/e of 100 ms).
            MetaTime at = T0;
            for (long now = 5016; now <= 6008; now += 16)
                at = time.At(now, Ms(100));
            Assert.That((Ms(1108) - at).Milliseconds, Is.InRange(30, 40));
            for (long now = 6024; now <= 9000; now += 16)
                at = time.At(now, Ms(100));
            Assert.That(at, Is.EqualTo(Ms(1350)), "held at the newest tick plus the hold, having caught up on the way");
        }

        [Test]
        public void FarBehindTheTarget_ItGoesStraightToIt()
        {
            WorldDrawingTime time = Started();
            Assert.That(time.At(8000, T0), Is.EqualTo(Ms(1250)), "held, with no update for the hold");

            // The connection comes back with ticks up to 3 s, far ahead of the drawing time, which jumps straight to the target.
            time.OnUpdateArrived(8000, Ms(3000));
            Assert.That(time.At(8016, Ms(3000)), Is.EqualTo(Ms(3016)));
        }

        [Test]
        public void FarAheadOfTheTarget_ItHolds_AndNeverGoesBack()
        {
            WorldDrawingTime time = Started();
            Assert.That(time.At(6000, T0), Is.EqualTo(Ms(1000)));

            // The next update took 400 ms longer to arrive than the one before, so the target is 400 ms behind the drawing time.
            // That is more than the jump-over, and the drawing time never goes backwards, so it stands still.
            time.OnUpdateArrived(6000, Ms(600));
            Assert.That(time.At(6100, Ms(600)), Is.EqualTo(Ms(1000)));
            Assert.That(time.At(6400, Ms(600)), Is.EqualTo(Ms(1000)));
            // Once the target is within the jump-over distance again, smoothing resumes and the drawing time moves on.
            Assert.That(time.At(6500, Ms(600)), Is.GreaterThan(Ms(1000)));
        }

        [Test]
        public void WithNoEasing_ItRunsAtTheClocksPace_UntilFarOff()
        {
            WorldDrawingTime time = Started(maxRateChange: 0);
            Assert.That(time.At(6000, T0), Is.EqualTo(Ms(1000)));

            // The drawing time is 100 ms behind the target.
            // With no rate change allowed, it keeps that lag rather than catching up.
            time.OnUpdateArrived(6000, Ms(1100));
            Assert.That(time.At(6500, Ms(1100)), Is.EqualTo(Ms(1500)));
            // Once it is 300 ms behind, which is more than the jump-over, it jumps to the target.
            time.OnUpdateArrived(6500, Ms(1800));
            Assert.That(time.At(6516, Ms(1800)), Is.EqualTo(Ms(1816)));
        }

        [Test]
        public void WithNoJumpOver_ItIsTheTarget_ExceptThatItNeverGoesBack()
        {
            WorldDrawingTime time = Started(jumpOverMs: 0);
            Assert.That(time.At(6000, T0), Is.EqualTo(Ms(1000)));

            time.OnUpdateArrived(6000, Ms(1030));
            Assert.That(time.At(6016, Ms(1030)), Is.EqualTo(Ms(1046)));
            time.OnUpdateArrived(6016, Ms(1000));
            Assert.That(time.At(6032, Ms(1000)), Is.EqualTo(Ms(1046)), "held rather than back to 1016");
        }

        [Test]
        public void OverUnevenUpdates_ItNeverGoesBack_KeepsWithinTheLimits_AndStaysNearTheTarget()
        {
            // A minute of updates, one every second, each with up to 100 ms of jitter in its arrival time.
            // The frames are drawn 16 to 17 ms apart.
            Random           random    = new Random(12345);
            WorldDrawingTime time      = NewTime();
            long             sentAt    = 0;
            long             arriveAt  = 5000;
            MetaTime         newest    = T0;
            long             arrivedAt = 5000;
            long             lastNow   = 0;
            MetaTime         last      = MetaTime.Epoch;
            long             mostOff   = 0;
            for (long now = 5000; now < 65_000; now += 16 + random.Next(2))
            {
                if (now >= arriveAt)
                {
                    newest    = Ms(sentAt);
                    arrivedAt = now;
                    time.OnUpdateArrived(now, newest);
                    sentAt  += 1000;
                    arriveAt = 5000 + sentAt + random.Next(101);
                }

                MetaTime at = time.At(now, newest);
                if (lastNow != 0)
                {
                    long drawnStep = (at - last).Milliseconds;
                    long clockStep = now - lastNow;
                    // The drawing time is in whole milliseconds, so allow a millisecond either way on top of the 10 % rate change.
                    Assert.That(drawnStep, Is.InRange(clockStep * 0.9 - 1, clockStep * 1.1 + 1), "never back, and eased within the limit rather than jumping");
                }
                Assert.That(at, Is.LessThanOrEqualTo(newest + Hold));
                long target = newest.MillisecondsSinceEpoch + Math.Min(now - arrivedAt, Hold.Milliseconds);
                mostOff = Math.Max(mostOff, Math.Abs(at.MillisecondsSinceEpoch - target));
                last    = at;
                lastNow = now;
            }
            Assert.That(mostOff, Is.LessThan(JumpOver.Milliseconds), "never far enough off to jump");
        }

        [Test]
        public void ASettingOutOfRange_IsRefused()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => new WorldDrawingTime(MetaDuration.FromMilliseconds(-1), 0.1, CatchUp, JumpOver));
            Assert.Throws<ArgumentOutOfRangeException>(() => new WorldDrawingTime(Hold, -0.1, CatchUp, JumpOver));
            Assert.Throws<ArgumentOutOfRangeException>(() => new WorldDrawingTime(Hold, 1, CatchUp, JumpOver));
            Assert.Throws<ArgumentOutOfRangeException>(() => new WorldDrawingTime(Hold, double.NaN, CatchUp, JumpOver));
            Assert.Throws<ArgumentOutOfRangeException>(() => new WorldDrawingTime(Hold, 0.1, MetaDuration.Zero, JumpOver));
            Assert.Throws<ArgumentOutOfRangeException>(() => new WorldDrawingTime(Hold, 0.1, CatchUp, MetaDuration.FromMilliseconds(-1)));
        }
    }
}
