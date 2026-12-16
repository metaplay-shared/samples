using Game.Logic;
using Game.Server.Battle;
using Metaplay.Core;
using NUnit.Framework;
using System;

namespace Game.Server.Tests
{
    /// <summary>The battle's runtime options as the timings the rules read.</summary>
    [TestFixture]
    public class BattleOptionsTests
    {
        static void Set(BattleOptions options, string property, TimeSpan value)
            => typeof(BattleOptions).GetProperty(property).SetValue(options, value);

        [Test]
        public void ToTimings_CarriesEachDuration()
        {
            BattleOptions options = new BattleOptions();
            BattleTimings timings = options.ToTimings();

            Assert.That(timings.Muster, Is.EqualTo(MetaDuration.FromTimeSpan(options.MusterDuration)));
            Assert.That(timings.Turn, Is.EqualTo(MetaDuration.FromTimeSpan(options.TurnDuration)));
            Assert.That(timings.Presentation, Is.EqualTo(MetaDuration.FromTimeSpan(options.PresentationAllowance)));
            Assert.That(timings.Muster, Is.GreaterThan(MetaDuration.Zero), "the defaults have deadlines");
        }

        [Test]
        public void ToTimings_KeepsDistinctValuesApart()
        {
            BattleOptions options = new BattleOptions();
            Set(options, nameof(BattleOptions.MusterDuration), TimeSpan.FromSeconds(11));
            Set(options, nameof(BattleOptions.TurnDuration), TimeSpan.FromSeconds(33));
            Set(options, nameof(BattleOptions.PresentationAllowance), TimeSpan.FromMilliseconds(4400));

            BattleTimings timings = options.ToTimings();

            Assert.That(timings.Muster, Is.EqualTo(MetaDuration.FromSeconds(11)));
            Assert.That(timings.Turn, Is.EqualTo(MetaDuration.FromSeconds(33)));
            Assert.That(timings.Presentation, Is.EqualTo(MetaDuration.FromMilliseconds(4400)));
        }

        [Test]
        public void ToTimings_ZeroMeansNoDeadline()
        {
            BattleOptions options = new BattleOptions();
            Set(options, nameof(BattleOptions.TurnDuration), TimeSpan.Zero);

            BattleTimings timings = options.ToTimings();

            Assert.That(timings.Turn, Is.EqualTo(MetaDuration.Zero));
        }
    }
}
