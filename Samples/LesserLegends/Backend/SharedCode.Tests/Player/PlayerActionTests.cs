using System.Linq;
using Metaplay.Core;
using Metaplay.Core.Model;
using Metaplay.Core.Player;
using NUnit.Framework;
using System.Collections.Generic;
using System.Threading.Tasks;
using static Game.Logic.Tests.BattleTestHelper;

namespace Game.Logic.Tests
{
    /// <summary>The player account: heroes, decks, Deeds, upgrades, test drives and recording battle results.</summary>
    [TestFixture]
    public class PlayerActionTests
    {
        SharedGameConfig _config;

        [OneTimeSetUp]
        public async Task SetUp()
        {
            _config = await TestGameConfig.LoadSharedAsync();
        }

        PlayerModel NewPlayer() => PlayerTestHelper.Create(_config);

        static CardId Card(string id) => CardId.FromString(id);
        static DeedId Deed(string id) => DeedId.FromString(id);

        static MetaActionResult Run(PlayerModel player, PlayerActionBase action) => PlayerTestHelper.Execute(player, action);

        /// <summary>Give a hero Renown as if earned, which also raises its level and grants its upgrade points.</summary>
        static void Earn(PlayerModel player, HeroId hero, int renown) => player.AddRenown(hero, renown);

        int RenownForLevel(int level) => _config.Levels[level].TotalRenown;

        static BattleResult Result(BattleOutcome outcome, int renown, int score = 100, int gold = 0)
        {
            return new BattleResult { Outcome = outcome, Renown = renown, FinalScore = score, Tier = LegendTier.Footnote, Rounds = 9, Island = IslandId.FromString("agora"), Gold = gold };
        }

        static PlayerApplyBattleResult Apply(EntityId battle, BattleResult result, HeroId hero = null, CardId testDrive = null)
            => new PlayerApplyBattleResult(battle, hero ?? Thessa, result, "Partner", withSidekick: false, testDrive, otherHeroes: null);

        static EntityId BattleId(ulong value) => EntityId.Create(EntityKindGame.Battle, value);

        #region New player

        [Test]
        public void NewPlayer_HasAValidStartingDeckForEveryHero()
        {
            PlayerModel player = NewPlayer();

            Assert.That(player.Heroes.Count, Is.EqualTo(_config.Heroes.Count));
            foreach ((HeroId heroId, HeroProgress progress) in player.Heroes)
            {
                Assert.That(progress.Deck, Has.Count.EqualTo(_config.Global.DeckSize), $"{heroId}");
                Assert.That(progress.Deck, Is.Unique, $"{heroId}");
                foreach (CardId cardId in progress.Deck)
                {
                    CardInfo card = _config.Cards[cardId];
                    Assert.That(card.Hero, Is.EqualTo(heroId), $"{cardId}");
                    Assert.That(card.IsUpgrade, Is.False, $"{cardId}");
                    Assert.That(card.UnlockLevel, Is.LessThanOrEqualTo(1), $"{cardId}");
                }
                Assert.That((progress.UpgradePoints, progress.Gold), Is.EqualTo((0, 0)));
                Assert.That(progress.Versions, Is.Empty);
                Assert.That(player.LevelOf(heroId), Is.EqualTo(1));
            }
            Assert.That(player.SelectedHero, Is.EqualTo(Thessa), "the first hero of the sheet");
            Assert.That(player.PlayerLevel, Is.EqualTo(1));
            Assert.That(player.TestDrive, Is.Null);
            Assert.That(player.IsInBattle, Is.False);
        }

        #endregion

        #region Hero

        [Test]
        public void SelectHero_ChangesTheHeroAndClearsTheTestDrive()
        {
            PlayerModel player = NewPlayer();
            player.TestDrive = Card("ic1a");

            Assert.That(Run(player, new PlayerSelectHero(Evadne)), Is.EqualTo(MetaActionResult.Success));
            Assert.That(player.SelectedHero, Is.EqualTo(Evadne));
            Assert.That(player.TestDrive, Is.Null);
        }

        [Test]
        public void SelectHero_RefusesAnUnknownHero()
        {
            PlayerModel player = NewPlayer();
            Assert.That(Run(player, new PlayerSelectHero(HeroId.FromString("heracles"))), Is.EqualTo(ActionResults.NoSuchHero));
            Assert.That(Run(player, new PlayerSelectHero(null)), Is.EqualTo(ActionResults.NoSuchHero));
            Assert.That(player.SelectedHero, Is.EqualTo(Thessa));
        }

        #endregion

        #region Island

        [Test]
        public void ABattleAsksForTheIslandNamed_AsTheHerosLevelOpensIt()
        {
            PlayerModel player = NewPlayer();
            HeroId      hero   = player.SelectedHero;
            IslandInfo  locked = _config.Islands.Values.First(island => !island.IsOpenAt(1));
            IslandId    open   = _config.Islands.Values.First(island => island.IsOpenAt(1)).Id;

            Assert.That(player.IslandToAskFor(hero, null), Is.Null, "none named: any island");
            Assert.That(player.IslandToAskFor(hero, open), Is.EqualTo(open), "the island named");
            Assert.That(player.IslandToAskFor(hero, locked.Id), Is.Null, "a locked island named counts as any");
            Assert.That(player.IslandToAskFor(hero, IslandId.FromString("atlantis")), Is.Null, "an unknown island named counts as any");
            Earn(player, hero, RenownForLevel(locked.RequiredLevel));
            Assert.That(player.IslandToAskFor(hero, locked.Id), Is.EqualTo(locked.Id), "the island once the hero's level opens it");
        }

        #endregion

        #region Deeds

        /// <summary>The first level that opens more Deed slots than the level before it.</summary>
        int FirstLevelOpeningASlot()
        {
            for (int level = 2; level <= _config.MaxLevel; level++)
            {
                if (_config.DeedSlotsAt(level) > _config.DeedSlotsAt(level - 1))
                    return level;
            }
            Assert.Fail("test setup: no level opens a Deed slot");
            return 0;
        }

        /// <summary>A Deed of <paramref name="hero"/> that unlocks above level 1.</summary>
        DeedInfo LockedDeed(HeroId hero) => _config.DeedsOf(hero).Find(deed => deed.UnlockLevel > 1);

        [Test]
        public void NewPlayer_EquipsTheDeedsOfLevelOne()
        {
            PlayerModel player = NewPlayer();
            foreach ((HeroId hero, HeroProgress progress) in player.Heroes)
            {
                Assert.That(progress.Deeds, Has.Count.EqualTo(_config.DeedSlotsAt(1)), $"{hero}");
                Assert.That(player.CanEquip(hero, progress.Deeds), Is.True, $"{hero}");
            }
        }

        [Test]
        public void LevelUp_FillsTheSlotItOpens()
        {
            PlayerModel player = NewPlayer();
            int level = FirstLevelOpeningASlot();
            List<DeedId> before = new List<DeedId>(player.Heroes[Thessa].Deeds);

            Earn(player, Thessa, RenownForLevel(level));

            List<DeedId> after = player.Heroes[Thessa].Deeds;
            Assert.That(after, Has.Count.EqualTo(_config.DeedSlotsAt(level)));
            Assert.That(after.GetRange(0, before.Count), Is.EqualTo(before), "the Deeds already equipped stay");
            Assert.That(after, Is.EqualTo(_config.DefaultDeeds(Thessa, level)), "the same Deeds a hero seated at that level holds");
        }

        [Test]
        public void LevelUp_KeepsTheChosenDeedsWhenNoSlotIsFree()
        {
            PlayerModel player = NewPlayer();
            Earn(player, Thessa, RenownForLevel(FirstLevelOpeningASlot()));
            List<DeedId> chosen = new List<DeedId>(player.Heroes[Thessa].Deeds);
            chosen.Reverse();
            Assert.That(Run(player, new PlayerSetDeeds(Thessa, chosen)), Is.EqualTo(MetaActionResult.Success));

            Earn(player, Thessa, RenownForLevel(_config.MaxLevel));

            Assert.That(player.Heroes[Thessa].Deeds, Is.EqualTo(chosen));
        }

        [Test]
        public void LevelUp_FillsASlotThePlayerEmptied()
        {
            PlayerModel player = NewPlayer();
            Assert.That(Run(player, new PlayerSetDeeds(Thessa, new List<DeedId>())), Is.EqualTo(MetaActionResult.Success));
            Assert.That(player.Heroes[Thessa].Deeds, Is.Empty, "an empty list frees every slot");

            Earn(player, Thessa, RenownForLevel(2));

            Assert.That(player.Heroes[Thessa].Deeds, Has.Count.EqualTo(_config.DeedSlotsAt(2)));
        }

        [Test]
        public void SetDeeds_EquipsUnlockedDeedsUpToTheSlots()
        {
            PlayerModel player = NewPlayer();
            DeedInfo locked = LockedDeed(Thessa);
            List<DeedId> withLocked = new List<DeedId> { locked.Id };
            Assert.That(Run(player, new PlayerSetDeeds(Thessa, withLocked)), Is.EqualTo(ActionResults.InvalidDeeds), "not unlocked yet");

            Earn(player, Thessa, RenownForLevel(locked.UnlockLevel));
            Assert.That(Run(player, new PlayerSetDeeds(Thessa, withLocked)), Is.EqualTo(MetaActionResult.Success));
            Assert.That(player.Heroes[Thessa].Deeds, Is.EqualTo(withLocked));
        }

        [Test]
        public void SetDeeds_RefusesTooManyDuplicatesAndOtherHerosDeeds()
        {
            PlayerModel player = NewPlayer();
            Earn(player, Thessa, RenownForLevel(_config.MaxLevel));
            List<DeedId> all = _config.DeedsOf(Thessa).ConvertAll(deed => deed.Id);
            int slots = _config.DeedSlotsAt(_config.MaxLevel);
            Assert.That(all.Count, Is.GreaterThan(slots), "test setup");

            Assert.That(Run(player, new PlayerSetDeeds(Thessa, all.GetRange(0, slots + 1))), Is.EqualTo(ActionResults.InvalidDeeds), "more than the slots");
            Assert.That(Run(player, new PlayerSetDeeds(Thessa, new List<DeedId> { all[0], all[0] })), Is.EqualTo(ActionResults.InvalidDeeds), "the same Deed twice");
            DeedInfo evadnes = _config.DeedsOf(Evadne).Find(deed => deed.Hero == Evadne);
            Assert.That(Run(player, new PlayerSetDeeds(Thessa, new List<DeedId> { evadnes.Id })), Is.EqualTo(ActionResults.InvalidDeeds), "another hero's Deed");
            Assert.That(Run(player, new PlayerSetDeeds(Thessa, new List<DeedId> { Deed("nope") })), Is.EqualTo(ActionResults.InvalidDeeds));
            Assert.That(Run(player, new PlayerSetDeeds(Thessa, new List<DeedId> { null })), Is.EqualTo(ActionResults.InvalidDeeds));
            Assert.That(Run(player, new PlayerSetDeeds(Thessa, null)), Is.EqualTo(ActionResults.InvalidDeeds));
            Assert.That(Run(player, new PlayerSetDeeds(HeroId.FromString("nobody"), new List<DeedId>())), Is.EqualTo(ActionResults.NoSuchHero));

            DeedInfo shared = _config.DeedsOf(Thessa).Find(deed => deed.Hero == null);
            Assert.That(Run(player, new PlayerSetDeeds(Thessa, new List<DeedId> { shared.Id })), Is.EqualTo(MetaActionResult.Success), "a Deed for every hero");
        }

        [Test]
        public void LevelUp_DropsADeedTheHeroMayNoLongerHold_AndFillsItsSlot()
        {
            PlayerModel player = NewPlayer();
            DeedInfo locked = LockedDeed(Thessa);
            // As after a config change that raises the unlock level of a Deed the hero holds.
            player.Heroes[Thessa].Deeds = new List<DeedId> { locked.Id };

            Earn(player, Thessa, RenownForLevel(2));

            Assert.That(player.Heroes[Thessa].Deeds, Does.Not.Contain(locked.Id));
            Assert.That(player.Heroes[Thessa].Deeds, Has.Count.EqualTo(_config.DeedSlotsAt(2)));
        }

        [Test]
        public void DeedsUnlockedBetween_ListsWhatTheLevelsGainedOpen()
        {
            foreach (DeedInfo deed in _config.DeedsOf(Thessa))
            {
                int level = deed.UnlockLevel;
                Assert.That(_config.DeedsUnlockedBetween(Thessa, level - 1, level), Does.Contain(deed), $"{deed.Id} opens at its level");
                Assert.That(_config.DeedsUnlockedBetween(Thessa, level, _config.MaxLevel), Does.Not.Contain(deed), $"{deed.Id} was open already");
            }
            Assert.That(_config.DeedsUnlockedBetween(Thessa, 0, _config.MaxLevel), Is.EqualTo(_config.DeedsOf(Thessa)));
        }

        [Test]
        public void ResolveDeeds_DropsDeedsTheHeroMayNoLongerHold()
        {
            PlayerModel player = NewPlayer();
            List<DeedId> equipped = new List<DeedId>(player.Heroes[Thessa].Deeds);
            Assert.That(player.ResolveDeeds(Thessa), Is.EqualTo(equipped));

            // As after a config change that retires a Deed or raises its unlock level.
            player.Heroes[Thessa].Deeds.Insert(0, Deed("nope"));
            player.Heroes[Thessa].Deeds.Insert(0, LockedDeed(Thessa).Id);
            Assert.That(player.ResolveDeeds(Thessa), Is.EqualTo(equipped));
        }

        #endregion

        #region Deck

        List<CardId> StartingDeck(PlayerModel player) => new List<CardId>(player.Heroes[Thessa].Deck);

        [Test]
        public void SetDeck_ReplacesTheDeck()
        {
            PlayerModel player = NewPlayer();
            List<CardId> deck = StartingDeck(player);
            deck.Reverse();

            Assert.That(Run(player, new PlayerSetDeck(Thessa, deck)), Is.EqualTo(MetaActionResult.Success));
            Assert.That(player.Heroes[Thessa].Deck, Is.EqualTo(deck));
        }

        [Test]
        public void SetDeck_RefusesTheWrongSize()
        {
            PlayerModel player = NewPlayer();
            List<CardId> deck = StartingDeck(player);
            deck.RemoveAt(0);
            Assert.That(Run(player, new PlayerSetDeck(Thessa, deck)), Is.EqualTo(ActionResults.InvalidDeck));
            Assert.That(Run(player, new PlayerSetDeck(Thessa, null)), Is.EqualTo(ActionResults.InvalidDeck));
        }

        [Test]
        public void SetDeck_RefusesDuplicates()
        {
            PlayerModel player = NewPlayer();
            List<CardId> deck = StartingDeck(player);
            deck[1] = deck[0];
            Assert.That(Run(player, new PlayerSetDeck(Thessa, deck)), Is.EqualTo(ActionResults.InvalidDeck));
        }

        [Test]
        public void SetDeck_RefusesAnotherHerosCard()
        {
            PlayerModel player = NewPlayer();
            List<CardId> deck = StartingDeck(player);
            deck[0] = Card("ew1");
            Assert.That(Run(player, new PlayerSetDeck(Thessa, deck)), Is.EqualTo(ActionResults.InvalidDeck));
        }

        [Test]
        public void SetDeck_RefusesAnUpgradeVersion()
        {
            PlayerModel player = NewPlayer();
            List<CardId> deck = StartingDeck(player);
            deck[0] = Card("ic1a");
            Assert.That(Run(player, new PlayerSetDeck(Thessa, deck)), Is.EqualTo(ActionResults.InvalidDeck), "a deck names base cards");
        }

        [Test]
        public void SetDeck_RefusesUnknownCardsAndHeroes()
        {
            PlayerModel player = NewPlayer();
            List<CardId> deck = StartingDeck(player);
            deck[0] = Card("nope");
            Assert.That(Run(player, new PlayerSetDeck(Thessa, deck)), Is.EqualTo(ActionResults.NoSuchCard));
            deck[0] = null;
            Assert.That(Run(player, new PlayerSetDeck(Thessa, deck)), Is.EqualTo(ActionResults.NoSuchCard));
            Assert.That(Run(player, new PlayerSetDeck(HeroId.FromString("heracles"), StartingDeck(player))), Is.EqualTo(ActionResults.NoSuchHero));
        }

        [Test]
        public void SetDeck_ALockedCardNeedsItsLevel()
        {
            PlayerModel player = NewPlayer();
            CardInfo locked = _config.Cards[Card("ic11")];
            Assert.That(locked.UnlockLevel, Is.GreaterThan(1), "test setup");
            List<CardId> deck = StartingDeck(player);
            deck[0] = locked.Id;

            Assert.That(Run(player, new PlayerSetDeck(Thessa, deck)), Is.EqualTo(ActionResults.LevelTooLow));

            Earn(player, Thessa, RenownForLevel(locked.UnlockLevel));
            Assert.That(Run(player, new PlayerSetDeck(Thessa, deck)), Is.EqualTo(MetaActionResult.Success));
        }

        #endregion

        #region Upgrades

        [Test]
        public void Upgrade_CommitsOneBranchOfAFork()
        {
            PlayerModel player = NewPlayer();
            Earn(player, Thessa, 100);
            player.Heroes[Thessa].Gold = 100;
            int points = player.Heroes[Thessa].UpgradePoints;
            CardInfo a = _config.Cards[Card("ic1a")];
            CardInfo b = _config.Cards[Card("ic1b")];
            Assert.That(b.Requires, Is.EqualTo(a.Requires), "test setup: a fork");

            Assert.That(Run(player, new PlayerUpgradeCard(a.Id)), Is.EqualTo(MetaActionResult.Success));

            HeroProgress progress = player.Heroes[Thessa];
            Assert.That(progress.VersionOf(Card("ic1")), Is.EqualTo(a.Id));
            Assert.That(progress.UpgradePoints, Is.EqualTo(points - a.PointCost));
            Assert.That(progress.Gold, Is.EqualTo(100 - a.GoldCost));
            Assert.That(progress.TotalRenown, Is.EqualTo(100), "spending does not lower the level");
            Assert.That(player.IsUpgradeAvailable(b), Is.False);
            Assert.That(Run(player, new PlayerUpgradeCard(b.Id)), Is.EqualTo(ActionResults.UpgradeNotAvailable));
            Assert.That(Run(player, new PlayerUpgradeCard(a.Id)), Is.EqualTo(ActionResults.UpgradeNotAvailable), "already owned");
        }

        [Test]
        public void Upgrade_NeedsTheVersionItReplaces()
        {
            PlayerModel player = NewPlayer();
            Earn(player, Thessa, RenownForLevel(9));
            player.Heroes[Thessa].Gold = 1000;
            CardInfo second = _config.Cards[Card("ic3a2")];
            Assert.That(second.Requires, Is.EqualTo(Card("ic3a")), "test setup");

            Assert.That(Run(player, new PlayerUpgradeCard(second.Id)), Is.EqualTo(ActionResults.UpgradeNotAvailable));
            Assert.That(Run(player, new PlayerUpgradeCard(Card("ic3a"))), Is.EqualTo(MetaActionResult.Success));
            Assert.That(Run(player, new PlayerUpgradeCard(second.Id)), Is.EqualTo(MetaActionResult.Success));
            Assert.That(player.Heroes[Thessa].VersionOf(Card("ic3")), Is.EqualTo(second.Id));
            Assert.That(Run(player, new PlayerUpgradeCard(Card("ic3b2"))), Is.EqualTo(ActionResults.UpgradeNotAvailable), "the other branch");
        }

        [Test]
        public void Upgrade_NeedsItsLevel()
        {
            PlayerModel player = NewPlayer();
            CardInfo second = _config.Cards[Card("ic3a2")];
            player.Heroes[Thessa].Versions[Card("ic3")] = Card("ic3a");
            player.Heroes[Thessa].UpgradePoints = 10;
            player.Heroes[Thessa].Gold = 1000;

            Assert.That(Run(player, new PlayerUpgradeCard(second.Id)), Is.EqualTo(ActionResults.UpgradeNotAvailable), "level 1");
            Earn(player, Thessa, RenownForLevel(second.RequiredLevel));
            Assert.That(Run(player, new PlayerUpgradeCard(second.Id)), Is.EqualTo(MetaActionResult.Success));
        }

        [Test]
        public void Upgrade_CostsUpgradePointsAndGold()
        {
            PlayerModel player = NewPlayer();
            CardInfo upgrade = _config.Cards[Card("ic4a")];
            player.Heroes[Thessa].Gold = upgrade.GoldCost - 1;

            Assert.That(Run(player, new PlayerUpgradeCard(upgrade.Id)), Is.EqualTo(ActionResults.NotEnoughPoints), "level 1 has no points");
            player.Heroes[Thessa].UpgradePoints = upgrade.PointCost;
            Assert.That(player.CanAfford(upgrade), Is.False);
            Assert.That(Run(player, new PlayerUpgradeCard(upgrade.Id)), Is.EqualTo(ActionResults.NotEnoughGold));
            player.Heroes[Thessa].Gold++;
            Assert.That(player.CanAfford(upgrade), Is.True);
            Assert.That(Run(player, new PlayerUpgradeCard(upgrade.Id)), Is.EqualTo(MetaActionResult.Success));
            Assert.That((player.Heroes[Thessa].UpgradePoints, player.Heroes[Thessa].Gold), Is.EqualTo((0, 0)));
        }

        [Test]
        public void Upgrade_ATestDrivenUpgradeIsDiscounted()
        {
            PlayerModel player = NewPlayer();
            CardInfo upgrade = _config.Cards[Card("ic4a")];
            int discounted = upgrade.GoldCost * (100 - _config.Global.TestDriveDiscountPercent) / 100;
            Assert.That(discounted, Is.LessThan(upgrade.GoldCost), "test setup");
            Assert.That(player.GoldCost(upgrade), Is.EqualTo(upgrade.GoldCost));

            player.Heroes[Thessa].TestDriven.Add(upgrade.Id);
            player.TestDrive = upgrade.Id;
            player.Heroes[Thessa].UpgradePoints = upgrade.PointCost;
            player.Heroes[Thessa].Gold = discounted;

            Assert.That(player.GoldCost(upgrade), Is.EqualTo(discounted));
            Assert.That(Run(player, new PlayerUpgradeCard(upgrade.Id)), Is.EqualTo(MetaActionResult.Success));
            Assert.That(player.Heroes[Thessa].Gold, Is.EqualTo(0));
            Assert.That(player.TestDrive, Is.Null, "a bought upgrade needs no test drive");
        }

        [Test]
        public void Upgrade_RefusesABaseCardOrAnUnknownCard()
        {
            PlayerModel player = NewPlayer();
            Earn(player, Thessa, 100);
            Assert.That(Run(player, new PlayerUpgradeCard(Card("ic1"))), Is.EqualTo(ActionResults.NoSuchCard));
            Assert.That(Run(player, new PlayerUpgradeCard(Card("nope"))), Is.EqualTo(ActionResults.NoSuchCard));
            Assert.That(Run(player, new PlayerUpgradeCard(null)), Is.EqualTo(ActionResults.NoSuchCard));
        }

        [Test]
        public void Upgrade_UsesTheUpgradedHerosPoints()
        {
            PlayerModel player = NewPlayer();
            Earn(player, Thessa, 100);
            player.Heroes[Thessa].Gold = 100;
            Assert.That(Run(player, new PlayerUpgradeCard(Card("ew1a"))), Is.EqualTo(ActionResults.NotEnoughPoints), "Evadne has no points");
            player.Heroes[Evadne].UpgradePoints = 10;
            Assert.That(Run(player, new PlayerUpgradeCard(Card("ew1a"))), Is.EqualTo(ActionResults.NotEnoughGold), "nor gold: Thessa's is her own");
        }

        #endregion

        #region Test drive

        [Test]
        public void TestDrive_PicksAnAvailableUpgradeOfTheSelectedHero()
        {
            PlayerModel player = NewPlayer();
            Assert.That(Run(player, new PlayerSetTestDrive(Card("ic1a"))), Is.EqualTo(MetaActionResult.Success));
            Assert.That(player.TestDrive, Is.EqualTo(Card("ic1a")));

            Assert.That(Run(player, new PlayerSetTestDrive(null)), Is.EqualTo(MetaActionResult.Success));
            Assert.That(player.TestDrive, Is.Null);
        }

        [Test]
        public void TestDrive_RefusesWhatCannotBeBoughtNext()
        {
            PlayerModel player = NewPlayer();
            Assert.That(Run(player, new PlayerSetTestDrive(Card("ew1a"))), Is.EqualTo(ActionResults.UpgradeNotAvailable), "another hero's card");
            Assert.That(Run(player, new PlayerSetTestDrive(Card("ic3a2"))), Is.EqualTo(ActionResults.UpgradeNotAvailable), "not the next version");
            Assert.That(Run(player, new PlayerSetTestDrive(Card("ic1"))), Is.EqualTo(ActionResults.UpgradeNotAvailable), "a base card");
            Assert.That(Run(player, new PlayerSetTestDrive(Card("nope"))), Is.EqualTo(ActionResults.NoSuchCard));
            Assert.That(player.TestDrive, Is.Null);
        }

        [Test]
        public void ResolveDeck_UsesOwnedVersions()
        {
            PlayerModel player = NewPlayer();
            player.Heroes[Thessa].Versions[Card("ic3")] = Card("ic3b");

            List<CardId> cards = player.ResolveDeck(Thessa, null);

            List<CardId> expected = new List<CardId>(player.Heroes[Thessa].Deck);
            expected[expected.IndexOf(Card("ic3"))] = Card("ic3b");
            Assert.That(cards, Is.EqualTo(expected));
        }

        [Test]
        public void ResolveDeck_SwapsInTheTestDrive()
        {
            PlayerModel player = NewPlayer();
            List<CardId> cards = player.ResolveDeck(Thessa, Card("ic1a"));

            Assert.That(cards, Does.Contain(Card("ic1a")));
            Assert.That(cards, Does.Not.Contain(Card("ic1")));
            Assert.That(cards, Has.Count.EqualTo(_config.Global.DeckSize));
        }

        [Test]
        public void ResolveDeck_IgnoresATestDriveThatDoesNotApply()
        {
            PlayerModel player = NewPlayer();
            List<CardId> plain = player.ResolveDeck(Thessa, null);

            Assert.That(player.ResolveDeck(Thessa, Card("ic3a2")), Is.EqualTo(plain), "not the next version");
            Assert.That(player.ResolveDeck(Thessa, Card("ew1a")), Is.EqualTo(plain), "another hero's card");
            Assert.That(player.ResolveDeck(Thessa, Card("nope")), Is.EqualTo(plain));

            List<CardId> deck = new List<CardId>(player.Heroes[Thessa].Deck);
            deck.Remove(Card("ic1"));
            deck.Add(Card("ic11"));
            Earn(player, Thessa, RenownForLevel(2));
            Assert.That(Run(player, new PlayerSetDeck(Thessa, deck)), Is.EqualTo(MetaActionResult.Success));
            Assert.That(player.ResolveDeck(Thessa, Card("ic1a")), Is.EqualTo(deck), "the card is not in the deck");
        }

        #endregion

        #region Battle results

        [Test]
        public void ApplyResult_PaysRenownAndGoldAndRecordsTheBattle()
        {
            PlayerModel player = NewPlayer();
            BattleResult result = Result(BattleOutcome.Completed, renown: 20, score: 140, gold: 13);

            Assert.That(Run(player, Apply(BattleId(1), result)), Is.EqualTo(MetaActionResult.Success));

            HeroProgress progress = player.Heroes[Thessa];
            Assert.That(progress.TotalRenown, Is.EqualTo(20));
            Assert.That(progress.Battles, Is.EqualTo(1));
            Assert.That(progress.BestScore, Is.EqualTo(140));
            Assert.That(progress.Gold, Is.EqualTo(13));
            Assert.That((player.Heroes[Evadne].TotalRenown, player.Heroes[Evadne].Gold), Is.EqualTo((0, 0)), "only the hero that fought");

            BattleRecord record = player.History[0];
            Assert.That(record.BattleId, Is.EqualTo(BattleId(1)));
            Assert.That(record.Hero, Is.EqualTo(Thessa));
            Assert.That(record.Result.FinalScore, Is.EqualTo(140));
            Assert.That(record.PartnerName, Is.EqualTo("Partner"));
            Assert.That(record.LevelBefore, Is.EqualTo(1));
            Assert.That(record.LevelAfter, Is.EqualTo(1));
        }

        [Test]
        public void ApplyResult_LevelsUp()
        {
            PlayerModel player = NewPlayer();
            int level2 = RenownForLevel(2);

            Run(player, Apply(BattleId(1), Result(BattleOutcome.Retreated, renown: level2)));

            Assert.That(player.LevelOf(Thessa), Is.EqualTo(2));
            Assert.That(player.PlayerLevel, Is.EqualTo(2));
            Assert.That(player.History[0].LevelBefore, Is.EqualTo(1));
            Assert.That(player.History[0].LevelAfter, Is.EqualTo(2));
            Assert.That(player.Heroes[Thessa].UpgradePoints, Is.EqualTo(_config.Global.PointsPerLevel), "a level-up grants its points");
        }

        [Test]
        public void ApplyResult_KeepsTheBestScore()
        {
            PlayerModel player = NewPlayer();
            Run(player, Apply(BattleId(1), Result(BattleOutcome.Completed, 10, score: 200)));
            Run(player, Apply(BattleId(2), Result(BattleOutcome.Completed, 10, score: 50)));
            Assert.That(player.Heroes[Thessa].BestScore, Is.EqualTo(200));
        }

        [Test]
        public void ApplyResult_IsIdempotentPerBattle()
        {
            PlayerModel player = NewPlayer();
            Run(player, Apply(BattleId(1), Result(BattleOutcome.Completed, renown: 20, gold: 5)));
            Assert.That(Run(player, Apply(BattleId(1), Result(BattleOutcome.Completed, renown: 20, gold: 5))), Is.EqualTo(MetaActionResult.Success));

            Assert.That(player.Heroes[Thessa].TotalRenown, Is.EqualTo(20));
            Assert.That(player.Heroes[Thessa].Gold, Is.EqualTo(5));
            Assert.That(player.Heroes[Thessa].Battles, Is.EqualTo(1));
            Assert.That(player.History, Has.Count.EqualTo(1));
        }

        [Test]
        public void ApplyResult_OfASoloBattle_PaysBothHeroesAndRecordsOnce()
        {
            PlayerModel player = NewPlayer();
            PlayerApplyBattleResult solo = new PlayerApplyBattleResult(BattleId(1), Thessa, Result(BattleOutcome.Completed, renown: RenownForLevel(2), gold: 9),
                                                                       partnerName: null, withSidekick: false, testDrive: null, otherHeroes: new List<HeroId> { Evadne });
            Assert.That(Run(player, solo), Is.EqualTo(MetaActionResult.Success));
            Run(player, solo);

            Assert.That(player.Heroes[Thessa].TotalRenown, Is.EqualTo(RenownForLevel(2)));
            Assert.That(player.Heroes[Evadne].TotalRenown, Is.EqualTo(RenownForLevel(2)));
            Assert.That(player.Heroes[Evadne].UpgradePoints, Is.EqualTo(_config.Global.PointsPerLevel), "each hero gets its own points");
            Assert.That((player.Heroes[Thessa].Gold, player.Heroes[Evadne].Gold), Is.EqualTo((9, 9)), "each hero takes the party's loot, as it takes the Renown");
            Assert.That(player.Heroes[Evadne].Battles, Is.EqualTo(1));
            Assert.That(player.History, Has.Count.EqualTo(1), "one record per battle, even when it arrives twice");
            BattleRecord record = player.History[0];
            Assert.That(record.OtherHeroes, Has.Count.EqualTo(1));
            Assert.That(record.OtherHeroes[0].Hero, Is.EqualTo(Evadne));
            Assert.That((record.OtherHeroes[0].LevelBefore, record.OtherHeroes[0].LevelAfter), Is.EqualTo((1, 2)));
        }

        [Test]
        public void ApplyResult_RefusesTheSameHeroTwice()
        {
            PlayerModel player = NewPlayer();
            PlayerApplyBattleResult twice = new PlayerApplyBattleResult(BattleId(1), Thessa, Result(BattleOutcome.Completed, renown: 20),
                                                                        partnerName: null, withSidekick: false, testDrive: null, otherHeroes: new List<HeroId> { Thessa });
            Assert.That(Run(player, twice), Is.EqualTo(ActionResults.NoSuchHero));
        }

        [Test]
        public void ApplyResult_AbandonedPaysNothingButIsRecorded()
        {
            PlayerModel player = NewPlayer();
            player.TestDrive = Card("ic1a");
            Run(player, Apply(BattleId(1), Result(BattleOutcome.Abandoned, renown: 20, gold: 5), testDrive: Card("ic1a")));

            HeroProgress progress = player.Heroes[Thessa];
            Assert.That((progress.TotalRenown, progress.Gold), Is.EqualTo((0, 0)));
            Assert.That(progress.Battles, Is.EqualTo(0));
            Assert.That(progress.TestDriven, Is.Empty, "an abandoned battle was no test drive");
            Assert.That(player.TestDrive, Is.EqualTo(Card("ic1a")), "the test drive is kept for the next battle");
            Assert.That(player.History, Has.Count.EqualTo(1));
        }

        [Test]
        public void ApplyResult_RecordsTheTestDriveAndClearsIt()
        {
            PlayerModel player = NewPlayer();
            Run(player, new PlayerSetTestDrive(Card("ic1a")));

            Run(player, Apply(BattleId(1), Result(BattleOutcome.Completed, renown: 0), testDrive: Card("ic1a")));

            Assert.That(player.Heroes[Thessa].TestDriven, Does.Contain(Card("ic1a")));
            Assert.That(player.TestDrive, Is.Null);
            Assert.That(player.GoldCost(_config.Cards[Card("ic1a")]), Is.LessThan(_config.Cards[Card("ic1a")].GoldCost));
        }

        [Test]
        public void ApplyResult_KeepsAChangedTestDrive()
        {
            PlayerModel player = NewPlayer();
            Run(player, new PlayerSetTestDrive(Card("ic4a")));

            Run(player, Apply(BattleId(1), Result(BattleOutcome.Completed, renown: 0), testDrive: Card("ic1a")));

            Assert.That(player.TestDrive, Is.EqualTo(Card("ic4a")), "picked after the battle began");
        }

        [Test]
        public void ApplyResult_HistoryIsNewestFirstAndBounded()
        {
            PlayerModel player = NewPlayer();
            int keep = _config.Global.HistoryLength;
            for (ulong battle = 1; battle <= (ulong)keep + 5; battle++)
                Run(player, Apply(BattleId(battle), Result(BattleOutcome.Completed, renown: 1)));

            Assert.That(player.History, Has.Count.EqualTo(keep));
            Assert.That(player.History[0].BattleId, Is.EqualTo(BattleId((ulong)keep + 5)));
            Assert.That(player.History[^1].BattleId, Is.EqualTo(BattleId(6)));
            Assert.That(player.Heroes[Thessa].TotalRenown, Is.EqualTo(keep + 5));
        }

        [Test]
        public void ApplyResult_RefusesAnUnknownHeroOrNoResult()
        {
            PlayerModel player = NewPlayer();
            Assert.That(Run(player, Apply(BattleId(1), Result(BattleOutcome.Completed, 10), HeroId.FromString("heracles"))), Is.EqualTo(ActionResults.NoSuchHero));
            Assert.That(Run(player, new PlayerApplyBattleResult(BattleId(1), Thessa, null, "x", false, null, null)), Is.EqualTo(ActionResults.NoSuchHero));
            Assert.That(player.History, Is.Empty);
        }

        #endregion
    }
}
