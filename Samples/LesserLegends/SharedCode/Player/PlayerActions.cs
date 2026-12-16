using Metaplay.Core;
using Metaplay.Core.Model;
using Metaplay.Core.Player;
using System.Collections.Generic;

namespace Game.Logic
{
    /// <summary>
    /// Game-specific player action base class, which attaches all game-specific actions to <see cref="PlayerModel"/>.
    /// </summary>
    public abstract class PlayerAction : PlayerActionCore<PlayerModel>
    {
    }

    /// <summary>
    /// Game-specific <see cref="PlayerSynchronizedServerActionCore{TModel}"/>
    /// </summary>
    public abstract class PlayerSynchronizedServerAction : PlayerSynchronizedServerActionCore<PlayerModel>
    {
    }

    /// <summary>
    /// Registry for game-specific ActionCodes. Action codes must be unique within the game, across player and
    /// battle actions alike.
    /// </summary>
    public static class ActionCodes
    {
        // 5000-5099: player actions.
        public const int PlayerSelectHero        = 5001;
        public const int PlayerSetDeck           = 5003;
        public const int PlayerUpgradeCard       = 5004;
        public const int PlayerSetTestDrive      = 5005;
        public const int PlayerSetDeeds          = 5007;
        public const int PlayerApplyBattleResult = 5011;

        // 5100-5199: actions on a battle's timeline.
        public const int BattleSeatAction     = 5100;
        public const int BattleSetPresence    = 5101;
        public const int BattleSetGrace       = 5102;
        public const int BattleCoverSeat      = 5103;
        public const int BattleDeadlineLapsed = 5104;
        public const int BattleSetResultAck   = 5105;
        public const int BattleAbandon        = 5106;
        public const int BattleSeatDeclined   = 5107;

        // 5200-5299: actions on the Sea Chart's timeline.
        public const int SeaChartApplyChanges = 5200;
    }

    /// <summary>
    /// Game-specific <see cref="MetaActionResult"/> values. Descriptive names help diagnose failures in logs
    /// and the LiveOps Dashboard.
    /// </summary>
    public static class ActionResults
    {
        public static readonly MetaActionResult NoSuchHero          = new MetaActionResult(nameof(NoSuchHero));
        public static readonly MetaActionResult NoSuchCard          = new MetaActionResult(nameof(NoSuchCard));
        public static readonly MetaActionResult LevelTooLow         = new MetaActionResult(nameof(LevelTooLow));
        public static readonly MetaActionResult InvalidDeck         = new MetaActionResult(nameof(InvalidDeck));
        public static readonly MetaActionResult UpgradeNotAvailable = new MetaActionResult(nameof(UpgradeNotAvailable));
        public static readonly MetaActionResult NotEnoughGold       = new MetaActionResult(nameof(NotEnoughGold));
        public static readonly MetaActionResult NotEnoughPoints     = new MetaActionResult(nameof(NotEnoughPoints));
        public static readonly MetaActionResult InvalidDeeds        = new MetaActionResult(nameof(InvalidDeeds));
    }

    /// <summary>Choose the hero to play next. A battle already under way keeps the hero it was seated with.</summary>
    [ModelAction(ActionCodes.PlayerSelectHero)]
    public class PlayerSelectHero : PlayerAction
    {
        public HeroId Hero { get; private set; }

        PlayerSelectHero() { }

        public PlayerSelectHero(HeroId hero)
        {
            Hero = hero;
        }

        public override MetaActionResult Execute(PlayerModel player, bool commit)
        {
            if (Hero == null || !player.GameConfig.Heroes.ContainsKey(Hero))
                return ActionResults.NoSuchHero;
            if (commit)
            {
                player.EnsureHero(Hero);
                player.SelectedHero = Hero;
                // A test drive belongs to one hero's card, so it does not carry over.
                player.TestDrive = null;
                player.ServerListener.OnShipChanged();
                player.ClientListener.OnPlayerChanged();
            }

            return MetaActionResult.Success;
        }
    }

    /// <summary>
    /// Replace a hero's deck. A deck is <see cref="GlobalConfig.DeckSize"/> different base cards of that hero,
    /// each unlocked at the hero's level.
    /// </summary>
    [ModelAction(ActionCodes.PlayerSetDeck)]
    public class PlayerSetDeck : PlayerAction
    {
        public HeroId       Hero  { get; private set; }
        public List<CardId> Cards { get; private set; }

        PlayerSetDeck() { }

        public PlayerSetDeck(HeroId hero, List<CardId> cards)
        {
            Hero  = hero;
            Cards = cards;
        }

        public override MetaActionResult Execute(PlayerModel player, bool commit)
        {
            SharedGameConfig config = player.GameConfig;
            if (Hero == null || !config.Heroes.ContainsKey(Hero))
                return ActionResults.NoSuchHero;
            if (Cards == null || Cards.Count != config.Global.DeckSize)
                return ActionResults.InvalidDeck;

            int level = player.LevelOf(Hero);
            for (int ndx = 0; ndx < Cards.Count; ndx++)
            {
                if (Cards[ndx] == null || !config.Cards.TryGetValue(Cards[ndx], out CardInfo card))
                    return ActionResults.NoSuchCard;
                if (card.IsUpgrade || card.Hero != Hero || Cards.IndexOf(Cards[ndx]) != ndx)
                    return ActionResults.InvalidDeck;
                if (card.UnlockLevel > level)
                    return ActionResults.LevelTooLow;
            }

            if (commit)
            {
                player.EnsureHero(Hero).Deck = new List<CardId>(Cards);
                player.ClientListener.OnPlayerChanged();
            }

            return MetaActionResult.Success;
        }
    }

    /// <summary>
    /// Replace a hero's equipped Deeds. At most the hero's Deed slots, each a Deed the hero has unlocked, none twice.
    /// An empty list leaves every slot free.
    /// </summary>
    [ModelAction(ActionCodes.PlayerSetDeeds)]
    public class PlayerSetDeeds : PlayerAction
    {
        public HeroId       Hero  { get; private set; }
        public List<DeedId> Deeds { get; private set; }

        PlayerSetDeeds() { }

        public PlayerSetDeeds(HeroId hero, List<DeedId> deeds)
        {
            Hero  = hero;
            Deeds = deeds;
        }

        public override MetaActionResult Execute(PlayerModel player, bool commit)
        {
            if (Hero == null || !player.GameConfig.Heroes.ContainsKey(Hero))
                return ActionResults.NoSuchHero;
            if (!player.CanEquip(Hero, Deeds))
                return ActionResults.InvalidDeeds;

            if (commit)
            {
                player.EnsureHero(Hero).Deeds = new List<DeedId>(Deeds);
                player.ClientListener.OnPlayerChanged();
            }

            return MetaActionResult.Success;
        }
    }

    /// <summary>
    /// Buy an upgrade with the hero's upgrade points and gold. The upgrade replaces the version the player owns, so a forked
    /// card commits to one branch.
    /// </summary>
    [ModelAction(ActionCodes.PlayerUpgradeCard)]
    public class PlayerUpgradeCard : PlayerAction
    {
        public CardId Upgrade { get; private set; }

        PlayerUpgradeCard() { }

        public PlayerUpgradeCard(CardId upgrade)
        {
            Upgrade = upgrade;
        }

        public override MetaActionResult Execute(PlayerModel player, bool commit)
        {
            if (Upgrade == null || !player.GameConfig.Cards.TryGetValue(Upgrade, out CardInfo card) || !card.IsUpgrade)
                return ActionResults.NoSuchCard;
            if (!player.IsUpgradeAvailable(card))
                return ActionResults.UpgradeNotAvailable;

            int          gold     = player.GoldCost(card);
            HeroProgress progress = player.Heroes[card.Hero];
            if (progress.UpgradePoints < card.PointCost)
                return ActionResults.NotEnoughPoints;
            if (progress.Gold < gold)
                return ActionResults.NotEnoughGold;

            if (commit)
            {
                progress.UpgradePoints -= card.PointCost;
                progress.Gold          -= gold;
                progress.Versions[card.Base] = card.Id;
                if (player.TestDrive == card.Id)
                    player.TestDrive = null;
                player.ServerListener.OnShipChanged();
                player.ClientListener.OnPlayerChanged();
            }

            return MetaActionResult.Success;
        }
    }

    /// <summary>Pick an available upgrade of the selected hero to try in the next battle, or null to clear it.</summary>
    [ModelAction(ActionCodes.PlayerSetTestDrive)]
    public class PlayerSetTestDrive : PlayerAction
    {
        public CardId Upgrade { get; private set; }

        PlayerSetTestDrive() { }

        public PlayerSetTestDrive(CardId upgrade)
        {
            Upgrade = upgrade;
        }

        public override MetaActionResult Execute(PlayerModel player, bool commit)
        {
            if (Upgrade != null)
            {
                if (!player.GameConfig.Cards.TryGetValue(Upgrade, out CardInfo card))
                    return ActionResults.NoSuchCard;
                if (card.Hero != player.SelectedHero || !player.IsUpgradeAvailable(card))
                    return ActionResults.UpgradeNotAvailable;
            }

            if (commit)
            {
                player.TestDrive = Upgrade;
                player.ClientListener.OnPlayerChanged();
            }

            return MetaActionResult.Success;
        }
    }

    /// <summary>
    /// The server recording a finished battle: Renown and the party's loot for each hero that fought, and a history entry. Applying the same battle twice changes nothing, so the battle can offer its
    /// result until it is acknowledged.
    /// </summary>
    [ModelAction(ActionCodes.PlayerApplyBattleResult)]
    public class PlayerApplyBattleResult : PlayerSynchronizedServerAction
    {
        public EntityId     Battle       { get; private set; }
        public HeroId       Hero         { get; private set; }
        public BattleResult Result       { get; private set; }
        public string       PartnerName  { get; private set; }
        public bool         WithSidekick { get; private set; }
        public CardId       TestDrive    { get; private set; }
        /// <summary>The player's other heroes in the battle, as in a solo battle, each paid like <see cref="Hero"/>.</summary>
        public List<HeroId> OtherHeroes  { get; private set; } = new List<HeroId>();

        PlayerApplyBattleResult() { }

        public PlayerApplyBattleResult(EntityId battle, HeroId hero, BattleResult result, string partnerName, bool withSidekick, CardId testDrive, List<HeroId> otherHeroes)
        {
            OtherHeroes  = otherHeroes ?? new List<HeroId>();
            Battle       = battle;
            Hero         = hero;
            Result       = result;
            PartnerName  = partnerName;
            WithSidekick = withSidekick;
            TestDrive    = testDrive;
        }

        public override MetaActionResult Execute(PlayerModel player, bool commit)
        {
            if (Hero == null || Result == null || !player.GameConfig.Heroes.ContainsKey(Hero))
                return ActionResults.NoSuchHero;
            HashSet<HeroId> heroes = new HashSet<HeroId> { Hero };
            foreach (HeroId other in OtherHeroes)
            {
                // Each hero once, and only heroes the config knows.
                if (other == null || !heroes.Add(other) || !player.GameConfig.Heroes.ContainsKey(other))
                    return ActionResults.NoSuchHero;
            }

            if (commit)
            {
                foreach (BattleRecord known in player.History)
                {
                    if (known.BattleId == Battle)
                    {
                        player.ClientListener.OnPlayerChanged();
                        return MetaActionResult.Success;
                    }
                }

                BattleRecord record = new BattleRecord(Battle, Hero, Result, PartnerName, WithSidekick, player.CurrentTime);
                record.LevelBefore = player.LevelOf(Hero);
                foreach (HeroId other in OtherHeroes)
                    record.OtherHeroes.Add(new RecordedHero(other, player.LevelOf(other)));
                if (Result.Outcome != BattleOutcome.Abandoned)
                {
                    HeroProgress progress = Pay(player, Hero);
                    if (TestDrive != null && player.GameConfig.Cards.ContainsKey(TestDrive))
                        progress.TestDriven.Add(TestDrive);
                    if (player.TestDrive == TestDrive)
                        player.TestDrive = null;
                    foreach (HeroId other in OtherHeroes)
                        Pay(player, other);
                }
                record.LevelAfter = player.LevelOf(Hero);
                foreach (RecordedHero other in record.OtherHeroes)
                    other.LevelAfter = player.LevelOf(other.Hero);

                player.History.Insert(0, record);
                int keep = player.GameConfig.Global.HistoryLength;
                if (player.History.Count > keep)
                    player.History.RemoveRange(keep, player.History.Count - keep);

                player.ServerListener.OnShipChanged();
                player.ClientListener.OnBattleRecorded(record);
                player.ClientListener.OnPlayerChanged();
            }

            return MetaActionResult.Success;
        }

        /// <summary>Pay a hero the battle's Renown and the party's loot, and count the battle for it.</summary>
        HeroProgress Pay(PlayerModel player, HeroId hero)
        {
            player.AddRenown(hero, Result.Renown);
            HeroProgress progress = player.Heroes[hero];
            progress.Gold += Result.Gold;
            progress.Battles++;
            progress.BestScore = System.Math.Max(progress.BestScore, Result.FinalScore);
            return progress;
        }
    }
}
