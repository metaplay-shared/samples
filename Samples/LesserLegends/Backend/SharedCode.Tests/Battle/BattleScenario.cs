using NUnit.Framework;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace Game.Logic.Tests
{
    /// <summary>
    /// Base of the battle fixtures: loads the committed config once and offers short ways to name its content
    /// and to set up a board for one rule.
    /// <para>
    /// Positions are written as <see cref="Cell"/>(column, row) of an island's <c>Rows[]</c>, so a test can be
    /// read against the sheet. Tests that depend on a hex's terrain assert it first, so a map edit fails with a
    /// clear message instead of a puzzling one.
    /// </para>
    /// </summary>
    public abstract class BattleFixture
    {
        protected SharedGameConfig Config { get; private set; }

        [OneTimeSetUp]
        public async Task LoadConfig()
        {
            Config = await TestGameConfig.LoadSharedAsync();
        }

        protected static CardId  Card(string id)   => CardId.FromString(id);
        protected static DeedId  Deed(string id)   => DeedId.FromString(id);
        protected static EnemyId Enemy(string id)  => EnemyId.FromString(id);
        protected static IslandId Island(string id) => IslandId.FromString(id);

        /// <summary>The hex at a column and row of an island's <c>Rows[]</c>.</summary>
        protected static Hex Cell(int column, int row) => Hex.FromOffset(column, row);

        /// <summary>
        /// A battle on the Agora in the party turn of round 1, with no enemies on the board, every level 1 card of
        /// the hero in each hero's hand and nothing in the draw pile, and seat 1 played by <paramref name="seat1"/>.
        /// </summary>
        protected BattleModel Empty(SeatKind seat1 = SeatKind.Human, BattleTimings timings = default)
        {
            BattleModel battle = BattleTestHelper.CreateStarted(Config, "agora", seat1: seat1, timings: timings);
            battle.Figures.RemoveAll(figure => !figure.IsHero);
            for (int seat = 0; seat < BattleSeats.Count; seat++)
            {
                battle.Heroes[seat].Hand = Config.BaseCardsOf(battle.Seats[seat].Hero).FindAll(card => card.UnlockLevel <= 1).ConvertAll(card => card.Id);
                battle.Heroes[seat].DrawPile.Clear();
            }
            return battle;
        }

        /// <summary>Put an enemy on the board with its config stats.</summary>
        protected Figure AddEnemy(BattleModel battle, string enemy, Hex pos)
        {
            EnemyInfo info = Config.Enemies[Enemy(enemy)];
            Assert.That(battle.Map.IsStandable(pos), Is.True, $"test setup: {pos} is not a hex a figure can stand on");
            Assert.That(battle.FigureAt(pos), Is.Null, $"test setup: {pos} is taken");
            Figure figure = new Figure
            {
                Id     = battle.NextFigureId++,
                Seat   = BattleSeats.None,
                Enemy  = info.Id,
                Pos    = pos,
                Hp     = info.Hp,
                MaxHp  = info.Hp,
                Attack = info.Attack,
                Alive  = true,
            };
            battle.Figures.Add(figure);
            return figure;
        }

        protected static void PlaceHero(BattleModel battle, int seat, Hex pos)
        {
            Assert.That(battle.Map.IsStandable(pos), Is.True, $"test setup: {pos} is not a hex a figure can stand on");
            battle.HeroFigure(seat).Pos = pos;
        }

        /// <summary>Play a card from the hand, expecting it to be accepted.</summary>
        protected static void Play(BattleModel battle, int seat, string card)
            => Do(battle, seat, new PlayCardIntent(Card(card)));

        /// <summary>Play a card and skip its steps until the first one of <paramref name="op"/> comes up.</summary>
        protected static void PlayTo(BattleModel battle, int seat, string card, StepOp op)
        {
            Play(battle, seat, card);
            while (BattleRules.CurrentStep(battle, seat) is ActionStep step && step.Op != op)
                Do(battle, seat, new SkipStepIntent());
            Assert.That(BattleRules.CurrentStep(battle, seat)?.Op, Is.EqualTo(op), $"test setup: {card} has no {op} step");
        }

        /// <summary>Every hero still acting ends its turn, so the enemies act and the next round begins.</summary>
        protected static void EndPartyTurn(BattleModel battle)
        {
            for (int seat = 0; seat < BattleSeats.Count; seat++)
            {
                if (battle.IsHeroActing(seat))
                    Do(battle, seat, new EndTurnIntent());
            }
        }

        protected static BattleRefusal Submit(BattleModel battle, int seat, BattleIntent intent)
            => BattleTestHelper.Submit(battle, seat, intent);

        /// <summary>Submit an intent that the test expects to be accepted.</summary>
        protected static void Do(BattleModel battle, int seat, BattleIntent intent)
            => Assert.That(Submit(battle, seat, intent), Is.EqualTo(BattleRefusal.None), $"{intent.GetType().Name} was refused");

        protected static RecordingBattleListener Record(BattleModel battle)
        {
            RecordingBattleListener listener = new RecordingBattleListener();
            battle.ClientListener = listener;
            return listener;
        }
    }
}
