using Metaplay.Core;
using Metaplay.Core.Serialization;
using NUnit.Framework;
using System.Threading.Tasks;

namespace Game.Logic.Tests
{
    /// <summary>
    /// Tests of the player's "belongings" (<see cref="Belongings"/>) on their own: the copy, the count, and the merge that runs when
    /// the belongings that a world had in custody come home, which keeps what reached home meanwhile.
    /// How the belongings move between home and a world is tested in <see cref="CustodyTests"/>.
    /// </summary>
    [TestFixture]
    public class BelongingsTests
    {
        static ItemTypeId Seeds   => TestModels.Seed;
        static ItemTypeId Produce => TestModels.Produce;
        static ItemTypeId Hat     => TestModels.GarmentFor(TestModels.HeadSlot);
        static ItemTypeId Boots   => TestModels.GarmentFor(TestModels.FeetSlot);

        static readonly OwnedAllotment Here      = new OwnedAllotment(EntityId.Create(EntityKindGame.World, 1), AllotmentId.FromString("A1"));
        static readonly OwnedAllotment Elsewhere = new OwnedAllotment(EntityId.Create(EntityKindGame.World, 2), AllotmentId.FromString("A1"));

        [OneTimeSetUp]
        public async Task SetUp() => await TestModels.LoadConfigAsync();

        [Test]
        public void TheMerge_AddsTheItems_UpToTheMost_AndCountsTheRestAsLost()
        {
            Belongings home = new Belongings();
            home.Inventory.Add(Seeds, Inventory.MaxCount - 2);
            home.Inventory.Add(Produce, 1);
            Belongings incoming = new Belongings();
            incoming.Inventory.Add(Seeds, 5);
            incoming.Inventory.Add(Produce, 3);

            int numLost = home.MergeIn(incoming);

            Assert.That(home.Inventory.Items.GetValueOrDefault(Seeds), Is.EqualTo(Inventory.MaxCount));
            Assert.That(home.Inventory.Items.GetValueOrDefault(Produce), Is.EqualTo(4));
            Assert.That(numLost, Is.EqualTo(3));
        }

        [Test]
        public void TheMerge_WearsAGarmentWhereTheSlotIsFree_AndPutsItInTheItemsWhereTheSlotIsTaken()
        {
            ItemTypeId otherHat = TestModels.GarmentFor(TestModels.HeadSlot, 1);
            Belongings home     = new Belongings();
            home.Outfit.Worn[TestModels.HeadSlot] = otherHat;
            Belongings incoming = new Belongings();
            incoming.Outfit.Worn[TestModels.HeadSlot] = Hat;
            incoming.Outfit.Worn[TestModels.FeetSlot] = Boots;

            Assert.That(home.MergeIn(incoming), Is.EqualTo(0));

            Assert.That(home.Outfit.Worn.GetValueOrDefault(TestModels.HeadSlot), Is.EqualTo(otherHat), "the one worn at home stays on");
            Assert.That(home.Outfit.Worn.GetValueOrDefault(TestModels.FeetSlot), Is.EqualTo(Boots));
            Assert.That(home.Inventory.Items.GetValueOrDefault(Hat), Is.EqualTo(1));
        }

        [Test]
        public void TheMerge_KeepsTheLaterOfEachTime()
        {
            MetaTime   t0       = TestModels.T0;
            Belongings home     = new Belongings { HandoutClaimedAt = t0, LastDigAt = t0 + MetaDuration.FromMinutes(5) };
            Belongings incoming = new Belongings { HandoutClaimedAt = t0 + MetaDuration.FromHours(1), LastDigAt = t0 };

            home.MergeIn(incoming);

            Assert.That(home.HandoutClaimedAt, Is.EqualTo(t0 + MetaDuration.FromHours(1)));
            Assert.That(home.LastDigAt, Is.EqualTo(t0 + MetaDuration.FromMinutes(5)));

            home.MergeIn(new Belongings());
            Assert.That(home.HandoutClaimedAt, Is.EqualTo(t0 + MetaDuration.FromHours(1)), "no claim isn't later than one");
        }

        [Test]
        public void TheMerge_AddsAllotmentsThatArentAlreadyThere()
        {
            Belongings home = new Belongings();
            home.Allotments.Add(Here);
            Belongings incoming = new Belongings();
            incoming.Allotments.Add(Here);
            incoming.Allotments.Add(Elsewhere);

            home.MergeIn(incoming);

            Assert.That(home.Allotments, Is.EqualTo(new[] { Here, Elsewhere }));
        }

        [Test]
        public void ACopy_SharesNothing_AndCountsTheSame()
        {
            Belongings original = new Belongings { HandoutClaimedAt = TestModels.T0, LastDigAt = TestModels.T0 };
            original.Inventory.Add(Seeds, 2);
            original.Inventory.Add(Hat, 1);
            original.Outfit.Worn[TestModels.HeadSlot] = Hat;
            original.Allotments.Add(Here);

            Belongings copy = MetaSerialization.CloneTagged(original, MetaSerializationFlags.IncludeAll, TestModels.LatestLogicVersion, TestModels.Config);
            Assert.That(copy.CountOf(Hat), Is.EqualTo(2), "one in the inventory and one worn");
            Assert.That((copy.HandoutClaimedAt, copy.LastDigAt), Is.EqualTo((original.HandoutClaimedAt, original.LastDigAt)));
            Assert.That(copy.Allotments, Is.EqualTo(original.Allotments));

            copy.Inventory.Add(Seeds, 1);
            copy.Outfit.Worn.Remove(TestModels.HeadSlot);
            copy.Allotments.Clear();
            Assert.That(original.Inventory.Items.GetValueOrDefault(Seeds), Is.EqualTo(2));
            Assert.That(original.Outfit.Worn.GetValueOrDefault(TestModels.HeadSlot), Is.EqualTo(Hat));
            Assert.That(original.Allotments, Is.EqualTo(new[] { Here }));
        }
    }
}
