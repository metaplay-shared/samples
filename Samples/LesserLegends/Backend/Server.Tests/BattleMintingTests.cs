using Game.Logic;
using Game.Logic.Tests;
using Game.Server.Matchmaking;
using Metaplay.Core;
using NUnit.Framework;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Game.Server.Tests
{
    /// <summary>The CPU sidekick's seat, which the server builds when a player plays solo or waits too long.</summary>
    [TestFixture]
    public class BattleMintingTests
    {
        static readonly HeroId Thessa = HeroId.FromString("thessa");
        static readonly HeroId Evadne = HeroId.FromString("evadne");

        SharedGameConfig _config;

        [OneTimeSetUp]
        public async Task SetUp()
        {
            _config = await TestGameConfig.LoadSharedAsync();
        }

        static BattleSeat Player(HeroId hero, int level) => new BattleSeat
        {
            PlayerId = EntityId.Create(EntityKindCore.Player, 1),
            Name     = "Player",
            Kind     = SeatKind.Human,
            Hero     = hero,
            Level    = level,
        };

        [TestCase("thessa", "evadne")]
        [TestCase("evadne", "thessa")]
        public void SidekickSeat_PlaysTheOtherHero(string partnerHero, string sidekickHero)
        {
            BattleSeat seat = BattleMinting.SidekickSeat(_config, Player(HeroId.FromString(partnerHero), 1));

            Assert.That(seat.Hero, Is.EqualTo(HeroId.FromString(sidekickHero)));
            Assert.That(seat.Kind, Is.EqualTo(SeatKind.Sidekick));
            Assert.That(seat.PlayerId, Is.EqualTo(EntityId.None));
            Assert.That(seat.Name, Is.EqualTo(_config.Heroes[seat.Hero].Name));
            Assert.That(seat.IsBotDriven, Is.True);
        }

        [Test]
        public void TheOneWhoJoins_PlaysAtTheIslandTheWaiterWaitsAt()
        {
            IslandId stair = IslandId.FromString("stair");
            IslandId agora = IslandId.FromString("agora");

            BattleSeat waiter = Player(Thessa, 1);
            BattleSeat joiner = Player(Evadne, 1);
            waiter.IslandVote = stair;
            joiner.IslandVote = agora;
            BattleMinting.JoinAtTheWaitersIsland(_config, waiter, joiner);
            Assert.That(joiner.IslandVote, Is.EqualTo(stair), "both seats now ask for the waiter's island");

            waiter.IslandVote = null;
            joiner.IslandVote = agora;
            BattleMinting.JoinAtTheWaitersIsland(_config, waiter, joiner);
            Assert.That(joiner.IslandVote, Is.EqualTo(agora), "a waiter who asked for any island leaves the joiner's vote");

            IslandInfo locked = _config.Islands.Values.First(island => !island.IsOpenAt(1));
            waiter.IslandVote = locked.Id;
            BattleMinting.JoinAtTheWaitersIsland(_config, waiter, joiner);
            Assert.That(joiner.IslandVote, Is.EqualTo(agora), "an island the joiner's level does not open leaves the joiner's vote");
        }

        [Test]
        public void SidekickSeat_TakesThePartnersLevel()
        {
            BattleSeat seat = BattleMinting.SidekickSeat(_config, Player(Thessa, 7));
            Assert.That(seat.Level, Is.EqualTo(7));
        }

        [Test]
        public void SidekickSeat_HasTheHerosStartingDeck()
        {
            BattleSeat seat = BattleMinting.SidekickSeat(_config, Player(Thessa, 9));

            // Evadne's first seven level-1 base cards, in sheet order.
            string[] expected = { "ew1", "ew2", "ew3", "ew4", "ew5", "ew6", "ew7" };
            Assert.That(seat.Deck.Select(card => card.ToString()), Is.EqualTo(expected));
            Assert.That(seat.TestDrive, Is.Null);
        }

        [Test]
        public void SidekickSeat_HoldsTheDeedsOfItsLevel()
        {
            BattleSeat seat = BattleMinting.SidekickSeat(_config, Player(Thessa, 9));
            Assert.That(seat.Deeds, Is.EqualTo(_config.DefaultDeeds(seat.Hero, 9)));
            Assert.That(seat.Deeds, Has.Count.EqualTo(_config.DeedSlotsAt(9)));
        }

        [Test]
        public void SidekickSeat_CanFillABattle()
        {
            BattleSeat human = Player(Thessa, 1);
            List<BattleSeat> seats = new List<BattleSeat> { human, BattleMinting.SidekickSeat(_config, human) };

            BattleModel battle = new BattleModel { GameConfig = _config };
            BattleRules.Setup(battle, seats, BattleTimings.None);
            new BattleSetPresence(0, isConnected: true, seed: 1).InvokeExecute(battle, commit: true);

            Assert.That(battle.Phase, Is.EqualTo(BattlePhase.Heroes), "the battle starts when the player arrives");
            Assert.That(Sidekick.Choose(battle, 1), Is.Not.Null);
            Assert.That(Sidekick.Choose(battle, 1).Check(battle, 1), Is.EqualTo(BattleRefusal.None));
        }
    }
}
