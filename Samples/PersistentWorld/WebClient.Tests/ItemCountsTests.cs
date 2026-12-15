using WebClient.Components.Items;

namespace WebClient.Tests
{
    /// <summary>
    /// Tests how the web client writes item counts (<see cref="ItemCounts"/>).
    /// Counts are written in full in the top bar and in labels, and shortened and rounded down on an inventory slot's badge.
    /// </summary>
    [TestFixture]
    public class ItemCountsTests
    {
        [TestCase(0, "0")]
        [TestCase(999, "999")]
        [TestCase(1_000, "1k")]
        [TestCase(1_050, "1k")]
        [TestCase(1_250, "1.2k")]
        [TestCase(9_999, "9.9k")]
        [TestCase(45_678, "45k")]
        [TestCase(999_999, "999k")]
        [TestCase(1_000_000, "1M")]
        [TestCase(1_050_000, "1M")]
        [TestCase(1_999_999, "1.9M")]
        [TestCase(45_000_000, "45M")]
        [TestCase(999_999_999, "999M")]
        [TestCase(1_000_000_000, "1B")]
        public void Compact_ShortensBigCounts_RoundingDown(long count, string expected)
        {
            Assert.That(ItemCounts.Compact(count), Is.EqualTo(expected));
        }

        [TestCase(1, "1")]
        [TestCase(1_234, "1,234")]
        [TestCase(1_000_000_000, "1,000,000,000")]
        public void Full_WritesTheWholeCount_WithSeparators(long count, string expected)
        {
            Assert.That(ItemCounts.Full(count), Is.EqualTo(expected));
        }

        [TestCase(1, "1 coin")]
        [TestCase(0, "0 coins")]
        [TestCase(20, "20 coins")]
        [TestCase(1_234, "1,234 coins")]
        public void CoinsLabel_IsSingularForOne_AndMatchesTheVisibleCount(long count, string expected)
        {
            Assert.That(ItemCounts.CoinsLabel(count), Is.EqualTo(expected));
        }
    }
}
