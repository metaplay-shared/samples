using Game.Server.World;
using Metaplay.Core;
using NUnit.Framework;
using System.Collections.Generic;
using System.Linq;

namespace Game.Logic.Tests
{
    /// <summary>
    /// Tests of the world list (<see cref="WorldList"/>): what a world's entry in the list shows, given the world's database row, and
    /// the order of the list.
    /// </summary>
    [TestFixture]
    public class WorldListTests
    {
        static readonly MetaTime Now = MetaTime.FromDateTime(new System.DateTime(2026, 9, 28, 12, 0, 0, System.DateTimeKind.Utc));

        static EntityId World(int n) => EntityId.Create(EntityKindGame.World, (ulong)n);

        static WorldSummary Summary(int n, string name = "Fernhollow", int allotments = 30, int vacant = 30, int online = 0, int visitors = -1, int limitOverride = 0, MetaDuration? age = null, bool final = false)
            => new WorldSummary(World(n), name, LayoutId: null, IsFinal: final, allotments, vacant, online, visitors < 0 ? online : visitors, limitOverride, Now - (age ?? MetaDuration.FromSeconds(10)));

        static WorldListEntry Entry(WorldSummary summary, bool ownsAllotment = false, int defaultLimit = 50) => WorldList.CreateEntry(summary, defaultLimit, ownsAllotment, Now);

        static WorldListEntry Entry(int n, string name, int vacant, bool ownsAllotment = false, bool full = false)
            => Entry(Summary(n, name, vacant: vacant, online: full ? 50 : 0), ownsAllotment);

        [Test]
        public void Entry_ShowsTheRowsCounts_AndTheConfiguredLimit()
        {
            WorldListEntry entry = Entry(Summary(1, "Mossvale", allotments: 30, vacant: 11, online: 12));

            Assert.That(entry.WorldId, Is.EqualTo(World(1)));
            Assert.That(entry.Name, Is.EqualTo("Mossvale"));
            Assert.That(entry.PlayersOnline, Is.EqualTo(12));
            Assert.That(entry.PlayerLimit, Is.EqualTo(50));
            Assert.That(entry.VacantAllotments, Is.EqualTo(11));
            Assert.That(entry.AllotmentCount, Is.EqualTo(30));
            Assert.That(entry.IsFull, Is.False);
            Assert.That(entry.OwnsAllotment, Is.False);
        }

        [Test]
        public void Entry_UsesTheWorldsOwnLimit_WhenItHasOne()
        {
            Assert.That(Entry(Summary(1, limitOverride: 2)).PlayerLimit, Is.EqualTo(2));
        }

        [Test]
        public void AStaleRow_ShowsNobodyOnline_AndIsNotFull()
        {
            WorldListEntry entry = Entry(Summary(1, online: 50, age: WorldList.StaleAfter + MetaDuration.FromSeconds(1)));

            Assert.That(entry.PlayersOnline, Is.EqualTo(0));
            Assert.That(entry.IsFull, Is.False);
        }

        [Test]
        public void IsRunning_WhenTheRowIsFreshAndNotFinal()
        {
            Assert.That(WorldList.IsRunning(Summary(1), Now), Is.True);
            Assert.That(WorldList.IsRunning(Summary(1, age: WorldList.StaleAfter + MetaDuration.FromSeconds(1)), Now), Is.False);
        }

        [Test]
        public void AFinalRow_IsNotRunning_HoweverFresh()
        {
            WorldSummary summary = Summary(1, online: 5, age: MetaDuration.FromSeconds(1), final: true);

            Assert.That(WorldList.IsRunning(summary, Now), Is.False);
            Assert.That(WorldList.GetPlayersOnline(summary, Now), Is.EqualTo(0));
        }

        [Test]
        public void ARowJustWithinTheStaleLimit_StillCounts()
        {
            Assert.That(Entry(Summary(1, online: 5, age: WorldList.StaleAfter)).PlayersOnline, Is.EqualTo(5));
        }

        [Test]
        public void Full_IsWhenVisitorsFillTheVisitorRoom()
        {
            // The world has 30 allotments, 10 of them owned, so the default limit of 50 leaves 40 places for visitors.
            Assert.That(Entry(Summary(1, vacant: 20, online: 45, visitors: 39)).IsFull, Is.False);
            Assert.That(Entry(Summary(1, vacant: 20, online: 45, visitors: 40)).IsFull, Is.True);
        }

        [Test]
        public void Full_IsNeverSoForAnOwner()
        {
            Assert.That(Entry(Summary(1, online: 50), ownsAllotment: true).IsFull, Is.False);
        }

        [Test]
        public void List_PinsOwnedAllotments_ThenJoinable_ByMostVacant_ThenName_WithFullLast()
        {
            List<WorldListEntry> entries = new List<WorldListEntry>
            {
                Entry(1, "Stonebrook",  vacant: 0),
                Entry(2, "Pinecradle",  vacant: 20, full: true),
                Entry(3, "Mossvale",    vacant: 11),
                Entry(4, "Fernhollow",  vacant: 3,  ownsAllotment: true),
                Entry(5, "alderglen",   vacant: 11),
                Entry(6, "Birchdale",   vacant: 25),
            };

            entries.Sort(WorldList.Compare);

            Assert.That(entries.Select(entry => entry.Name), Is.EqualTo(new[] { "Fernhollow", "Birchdale", "alderglen", "Mossvale", "Stonebrook", "Pinecradle" }));
        }

        [Test]
        public void List_BreaksTiesByWorldId_SoTheOrderIsStable()
        {
            List<WorldListEntry> entries = new List<WorldListEntry>
            {
                Entry(9, "Fernhollow", vacant: 30),
                Entry(2, "Fernhollow", vacant: 30),
                Entry(5, "Fernhollow", vacant: 30),
            };

            entries.Sort(WorldList.Compare);

            Assert.That(entries.Select(entry => entry.WorldId), Is.EqualTo(new[] { World(2), World(5), World(9) }));
        }
    }
}
