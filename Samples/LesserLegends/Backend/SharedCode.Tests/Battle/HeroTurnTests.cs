using NUnit.Framework;
using System.Collections.Generic;

namespace Game.Logic.Tests
{
    /// <summary>
    /// A hero's part of the party turn: playing cards, moving, attacking, pushing, healing, the steps
    /// that resolve on their own, Exhaust cards, and the Deeds a hero brings. Thessa is seat 0 and Evadne seat 1.
    /// The step lists each test relies on are quoted from <c>Cards.csv</c>.
    /// </summary>
    [TestFixture]
    public class HeroTurnTests : BattleFixture
    {
        /// <summary>Thessa's hex for most tests: all six neighbors are paving.</summary>
        static readonly Hex Center = Cell(6, 3);

        BattleModel ThessaAtCenter()
        {
            BattleModel battle = Empty();
            PlaceHero(battle, 0, Center);
            return battle;
        }

        static List<int> TargetIds(BattleModel battle, int seat = 0) => BattleRules.StepTargets(battle, seat).ConvertAll(figure => figure.Id);

        #region Playing cards

        [Test]
        public void PlayCard_CountsAsAPlayAndTakesItFromTheHand()
        {
            BattleModel battle = ThessaAtCenter();
            HeroState   hero   = battle.Heroes[0];
            RecordingBattleListener events = Record(battle);

            Play(battle, 0, "ic1");

            Assert.That(hero.CardsPlayed, Is.EqualTo(1));
            Assert.That(hero.Hand, Does.Not.Contain(Card("ic1")));
            Assert.That(hero.ActiveCard, Is.EqualTo(Card("ic1")));
            Assert.That(hero.StepIndex, Is.EqualTo(0));
            CardPlayedEvent played = (CardPlayedEvent)events.Events.Find(ev => ev is CardPlayedEvent);
            Assert.That(played.Seat, Is.EqualTo(0));
            Assert.That(played.Card, Is.EqualTo(Card("ic1")));
        }

        [Test]
        public void PlayCard_IsRefusedOnceTheTurnsCardsArePlayed()
        {
            BattleModel battle = ThessaAtCenter();
            for (int played = 0; played < Config.Global.CardsPerTurn; played++)
            {
                // Whatever the card, its picks are skipped, and with no enemy about its other steps change no play count.
                CardId card = battle.Heroes[0].Hand[0];
                Do(battle, 0, new PlayCardIntent(card));
                while (battle.Heroes[0].HasActiveCard)
                    Do(battle, 0, new SkipStepIntent());
            }

            Assert.That(Submit(battle, 0, new PlayCardIntent(battle.Heroes[0].Hand[0])), Is.EqualTo(BattleRefusal.Illegal));
            Do(battle, 0, new EndTurnIntent());
        }

        [Test]
        public void PlayCard_IsRefusedForACardNotInTheHand()
        {
            BattleModel battle = ThessaAtCenter();
            battle.Heroes[0].Hand.Remove(Card("ic6"));
            Assert.That(Submit(battle, 0, new PlayCardIntent(Card("ic6"))), Is.EqualTo(BattleRefusal.Illegal));
            Assert.That(Submit(battle, 0, new PlayCardIntent(Card("ew4"))), Is.EqualTo(BattleRefusal.Illegal), "the partner's card");
            Assert.That(Submit(battle, 0, new PlayCardIntent(null)), Is.EqualTo(BattleRefusal.Illegal));
        }

        [Test]
        public void PlayCard_IsRefusedWhileACardIsInPlay()
        {
            BattleModel battle = ThessaAtCenter();
            Play(battle, 0, "ic6");
            Assert.That(Submit(battle, 0, new PlayCardIntent(Card("ic4"))), Is.EqualTo(BattleRefusal.Illegal));
        }

        [Test]
        public void BothHeroesPlayAtTheSameTime()
        {
            BattleModel battle = ThessaAtCenter();
            Play(battle, 0, "ic6");
            Play(battle, 1, "ew4");

            Assert.That(battle.Heroes[0].ActiveCard, Is.EqualTo(Card("ic6")));
            Assert.That(battle.Heroes[1].ActiveCard, Is.EqualTo(Card("ew4")));
            Assert.That(BattleRules.CurrentStep(battle, 0).Op, Is.EqualTo(StepOp.Move));
            Assert.That(BattleRules.CurrentStep(battle, 1).Op, Is.EqualTo(StepOp.Move));
        }

        [Test]
        public void SkipStep_NeedsACardInPlay()
        {
            BattleModel battle = ThessaAtCenter();
            Assert.That(Submit(battle, 0, new SkipStepIntent()), Is.EqualTo(BattleRefusal.Illegal));

            // Measured Force: attack 3 range 3.
            Play(battle, 0, "ic4");
            Do(battle, 0, new SkipStepIntent());
            Assert.That(battle.Heroes[0].HasActiveCard, Is.False, "a one-step card is finished by skipping its step");
        }

        [Test]
        public void FinishedCard_GoesToTheDiscardPile()
        {
            BattleModel battle = ThessaAtCenter();
            // Make an Entrance: move 3; attack 2.
            Play(battle, 0, "ic6");
            Do(battle, 0, new SkipStepIntent());
            Assert.That(battle.Heroes[0].HasActiveCard, Is.True, "the attack step is left");
            Do(battle, 0, new SkipStepIntent());

            HeroState hero = battle.Heroes[0];
            Assert.That(hero.HasActiveCard, Is.False);
            Assert.That(hero.Discard, Is.EqualTo(new List<CardId> { Card("ic6") }));
            Play(battle, 0, "ic4");
        }

        [Test]
        public void EndTurn_IsRefusedWhileACardIsInPlay()
        {
            BattleModel battle = ThessaAtCenter();
            Play(battle, 0, "ic6");
            Assert.That(Submit(battle, 0, new EndTurnIntent()), Is.EqualTo(BattleRefusal.Illegal));
        }

        [Test]
        public void EndTurn_StopsTheHeroButNotItsPartner()
        {
            BattleModel battle = ThessaAtCenter();
            int handBefore = battle.Heroes[0].Hand.Count;

            Do(battle, 0, new EndTurnIntent());

            Assert.That(battle.Heroes[0].TurnEnded, Is.True);
            Assert.That(battle.Heroes[0].Hand, Has.Count.EqualTo(handBefore), "the hand is kept");
            Assert.That(battle.Phase, Is.EqualTo(BattlePhase.Heroes), "the partner is still acting");
            Assert.That(Submit(battle, 0, new PlayCardIntent(Card("ic6"))), Is.EqualTo(BattleRefusal.NotYourTurn));
            Assert.That(Submit(battle, 0, new EndTurnIntent()), Is.EqualTo(BattleRefusal.NotYourTurn));
            Play(battle, 1, "ew4");
        }

        [Test]
        public void HeroIntents_AreRefusedAlikeForAHeroNotActing()
        {
            BattleIntent[] intents =
            {
                new PlayCardIntent(Card("ic6")), new MoveIntent(Cell(6, 2)), new TargetIntent(1), new SkipStepIntent(),
                new EndHeroTurnIntent(),
            };

            BattleModel ended = ThessaAtCenter();
            Do(ended, 0, new EndHeroTurnIntent());
            BattleModel muster = BattleTestHelper.Create(Config);
            foreach (BattleIntent intent in intents)
            {
                string name = intent.GetType().Name;
                Assert.That(intent.Check(ended, 0), Is.EqualTo(BattleRefusal.NotYourTurn), $"{name} after the hero ended its turn");
                Assert.That(intent.Check(muster, 0), Is.EqualTo(BattleRefusal.WrongPhase), $"{name} during the muster");
            }
        }

        /// <summary>A battle where one player holds both seats.</summary>
        BattleModel OnePlayerAtCenter()
        {
            BattleModel battle = ThessaAtCenter();
            battle.Seats[1].PlayerId = battle.Seats[0].PlayerId;
            Assert.That(battle.IsOnePlayer, Is.True, "test setup");
            return battle;
        }

        [Test]
        public void EndTurn_EndsBothHeroesOfOnePlayer()
        {
            BattleModel battle = OnePlayerAtCenter();
            RecordingBattleListener events = Record(battle);

            Do(battle, 0, new EndTurnIntent());

            Assert.That(events.Events.FindAll(ev => ev is HeroTurnEndedEvent), Has.Count.EqualTo(2));
            Assert.That(battle.Round, Is.EqualTo(2), "the enemies acted and the next round began");
        }

        [Test]
        public void EndTurn_OfOnePlayer_IsRefusedWhileEitherHeroHasACardInPlay()
        {
            BattleModel battle = OnePlayerAtCenter();
            Play(battle, 1, "ew4");

            Assert.That(Submit(battle, 0, new EndTurnIntent()), Is.EqualTo(BattleRefusal.Illegal));

            Do(battle, 1, new SkipStepIntent());
            Do(battle, 0, new EndTurnIntent());
            Assert.That(battle.Round, Is.EqualTo(2));
        }

        [Test]
        public void EndTurn_OfOnePlayer_EndsTheHeroStillActingFromTheOtherSeat()
        {
            BattleModel battle = OnePlayerAtCenter();
            Do(battle, 0, new EndHeroTurnIntent());
            Assert.That(battle.Phase, Is.EqualTo(BattlePhase.Heroes), "test setup: Evadne is still acting");

            Do(battle, 0, new EndTurnIntent());

            Assert.That(battle.Round, Is.EqualTo(2));
        }

        [Test]
        public void EndHeroTurn_LeavesTheSamePlayersOtherHeroActing()
        {
            BattleModel battle = OnePlayerAtCenter();

            Do(battle, 0, new EndHeroTurnIntent());

            Assert.That(battle.Heroes[0].TurnEnded, Is.True);
            Assert.That(battle.IsHeroActing(1), Is.True);
        }

        #endregion

        #region Steps that resolve on their own

        [Test]
        public void DrawStep_DrawsFromTheDrawPile()
        {
            BattleModel battle = ThessaAtCenter();
            HeroState   hero   = battle.Heroes[0];
            hero.Hand.Remove(Card("ic4"));
            hero.DrawPile.Add(Card("ic4"));

            // No Wall Holds: move 4 jump; draw 1.
            Play(battle, 0, "ic2");
            Do(battle, 0, new MoveIntent(Cell(4, 3)));

            Assert.That(hero.Hand, Does.Contain(Card("ic4")));
            Assert.That(hero.DrawPile, Is.Empty);
            Assert.That(hero.HasActiveCard, Is.False, "the draw was the last step");
        }

        [Test]
        public void DrawStep_TakesTheDiscardPileBackWhenTheDrawPileIsEmpty()
        {
            BattleModel battle = ThessaAtCenter();
            HeroState   hero   = battle.Heroes[0];
            hero.Hand.Remove(Card("ic4"));
            hero.Discard.Add(Card("ic4"));
            RecordingBattleListener events = Record(battle);

            Play(battle, 0, "ic2");
            Do(battle, 0, new SkipStepIntent());

            Assert.That(hero.Hand, Does.Contain(Card("ic4")));
            Assert.That(hero.Discard, Is.EqualTo(new List<CardId> { Card("ic2") }), "only the card just finished");
            Assert.That(events.Events.Exists(ev => ev is ReshuffledEvent), Is.True);
        }

        [Test]
        public void DrawStep_StopsAtTheHandLimit()
        {
            BattleModel battle = ThessaAtCenter();
            HeroState   hero   = battle.Heroes[0];
            while (hero.Hand.Count < Config.Global.MaxHandSize + 1)
                hero.Hand.Add(Card("ic14"));
            hero.DrawPile.Add(Card("ic11"));

            Play(battle, 0, "ic2");
            Do(battle, 0, new SkipStepIntent());

            Assert.That(hero.Hand, Has.Count.EqualTo(Config.Global.MaxHandSize));
            Assert.That(hero.DrawPile, Is.EqualTo(new List<CardId> { Card("ic11") }));
        }

        [Test]
        public void ShieldStep_AbsorbsEnemyDamageUntilTheNextTurn()
        {
            BattleModel battle = ThessaAtCenter();
            Figure guard = AddEnemy(battle, "guard", Cell(7, 3));
            RecordingBattleListener events = Record(battle);

            // Stand Behind Me: move 2; heal 3 range 1; shield 2.
            PlayTo(battle, 0, "ic9", StepOp.Heal);
            Do(battle, 0, new SkipStepIntent());
            Assert.That(battle.Heroes[0].Shield, Is.EqualTo(2));

            EndPartyTurn(battle);

            AttackEvent attack = (AttackEvent)events.Events.Find(ev => ev is AttackEvent atk && atk.AttackerId == guard.Id);
            Assert.That(attack.Blocked, Is.EqualTo(System.Math.Min(2, guard.Attack)));
            Assert.That(attack.Damage, Is.EqualTo(System.Math.Max(0, guard.Attack - 2)));
            Assert.That(battle.Heroes[0].Shield, Is.EqualTo(0), "the next turn starts without it");
        }

        #endregion

        #region Moves

        [Test]
        public void Move_OnlyToALegalDestination()
        {
            BattleModel battle = ThessaAtCenter();
            AddEnemy(battle, "guard", Cell(7, 3));
            PlayTo(battle, 0, "ic6", StepOp.Move);

            List<Hex> legal = BattleRules.MoveDestinations(battle, 0);
            Assert.That(legal, Does.Not.Contain(Cell(7, 3)), "occupied");
            Assert.That(Submit(battle, 0, new MoveIntent(Cell(7, 3))), Is.EqualTo(BattleRefusal.Illegal), "onto the enemy");
            Assert.That(Submit(battle, 0, new MoveIntent(Cell(8, 4))), Is.EqualTo(BattleRefusal.Illegal), "onto a rock");
            Assert.That(Submit(battle, 0, new MoveIntent(Center)), Is.EqualTo(BattleRefusal.Illegal), "staying put is a skip, not a move");
            Assert.That(Submit(battle, 0, new MoveIntent(Cell(6, 8))), Is.EqualTo(BattleRefusal.Illegal), "too far");
            Assert.That(Submit(battle, 1, new MoveIntent(Cell(5, 3))), Is.EqualTo(BattleRefusal.Illegal), "the partner has no move step in play");

            Do(battle, 0, new MoveIntent(Cell(3, 3)));
            Assert.That(battle.HeroFigure(0).Pos, Is.EqualTo(Cell(3, 3)));
            Assert.That(BattleRules.CurrentStep(battle, 0).Op, Is.EqualTo(StepOp.Attack), "the card moves on to its attack");
        }

        [Test]
        public void Move_IsRefusedOnAnAttackStep()
        {
            BattleModel battle = ThessaAtCenter();
            PlayTo(battle, 0, "ic6", StepOp.Attack);
            Assert.That(BattleRules.MoveDestinations(battle, 0), Is.Empty);
            Assert.That(Submit(battle, 0, new MoveIntent(Cell(5, 3))), Is.EqualTo(BattleRefusal.Illegal));
        }

        [Test]
        public void Momentum_IsGainedPerMovePointAndCapped()
        {
            BattleModel battle = ThessaAtCenter();
            PlayTo(battle, 0, "ic6", StepOp.Move);
            Do(battle, 0, new MoveIntent(Cell(4, 3)));
            Assert.That(battle.Heroes[0].Momentum, Is.EqualTo(2));

            // No Wall Holds: move 4 jump; draw 1. A jump costs one point a hex.
            BattleModel far = ThessaAtCenter();
            PlayTo(far, 0, "ic2", StepOp.Move);
            Do(far, 0, new MoveIntent(Cell(4, 6)));
            Assert.That(far.Heroes[0].Momentum, Is.EqualTo(Config.Global.MaxMomentum), "four points spent, capped at the maximum");
        }

        [Test]
        public void Momentum_CountsWaterAsTwoPoints()
        {
            BattleModel battle = Empty();
            PlaceHero(battle, 0, Cell(3, 2));
            PlayTo(battle, 0, "ic6", StepOp.Move);
            Do(battle, 0, new MoveIntent(Cell(4, 2)));
            Assert.That(battle.Heroes[0].Momentum, Is.EqualTo(2));
        }

        [Test]
        public void Momentum_IsAddedToTheNextAttackAndSpent()
        {
            BattleModel battle = ThessaAtCenter();
            Figure captain = AddEnemy(battle, "captain", Cell(3, 3));

            // Make an Entrance: move 3; attack 2.
            PlayTo(battle, 0, "ic6", StepOp.Move);
            Do(battle, 0, new MoveIntent(Cell(4, 3)));
            Assert.That(battle.Heroes[0].Momentum, Is.EqualTo(2));
            Do(battle, 0, new TargetIntent(captain.Id));

            Assert.That(captain.Hp, Is.EqualTo(captain.MaxHp - (2 + 2)));
            Assert.That(battle.Heroes[0].Momentum, Is.EqualTo(0));
        }

        [Test]
        public void Momentum_IsOnlyForTheMomentumTrait()
        {
            BattleModel battle = Empty();
            PlaceHero(battle, 1, Center);
            PlayTo(battle, 1, "ew4", StepOp.Move);
            Do(battle, 1, new MoveIntent(Cell(3, 3)));
            Assert.That(battle.Heroes[1].Momentum, Is.EqualTo(0));
        }

        [Test]
        public void JumpMove_ReportsAJump()
        {
            BattleModel battle = Empty();
            // Weightless: move 3 jump, and East adds 1 move.
            PlaceHero(battle, 1, Cell(7, 3));
            RecordingBattleListener events = Record(battle);
            PlayTo(battle, 1, "ew4", StepOp.Move);
            Do(battle, 1, new MoveIntent(Cell(11, 3)));

            MovedEvent moved = events.Events.Find(ev => ev is MovedEvent) as MovedEvent;
            Assert.That(moved, Is.Not.Null);
            Assert.That(moved.Jump, Is.True);
            Assert.That(moved.Path[^1], Is.EqualTo(Cell(11, 3)), "over the rocks");
        }

        #endregion

        #region Attacks

        [Test]
        public void Attack_ReachNeedsRangeAndLineOfSight()
        {
            BattleModel battle = Empty();
            Hex from = Cell(8, 3);
            PlaceHero(battle, 0, from);
            Figure behindRocks = AddEnemy(battle, "guard", Cell(11, 3));
            Figure inSight     = AddEnemy(battle, "guard", Cell(5, 3));
            Figure tooFar      = AddEnemy(battle, "guard", Cell(4, 3));
            Assert.That(Hex.Distance(from, behindRocks.Pos), Is.EqualTo(3), "test setup");
            Assert.That(battle.Map.HasLineOfSight(from, behindRocks.Pos), Is.False, "test setup");
            Assert.That(Hex.Distance(from, inSight.Pos), Is.EqualTo(3), "test setup");
            Assert.That(Hex.Distance(from, tooFar.Pos), Is.EqualTo(4), "test setup");

            // Measured Force: attack 3 range 3.
            PlayTo(battle, 0, "ic4", StepOp.Attack);

            Assert.That(TargetIds(battle), Is.EqualTo(new List<int> { inSight.Id }));
            Assert.That(Submit(battle, 0, new TargetIntent(behindRocks.Id)), Is.EqualTo(BattleRefusal.Illegal));
            Assert.That(Submit(battle, 0, new TargetIntent(tooFar.Id)), Is.EqualTo(BattleRefusal.Illegal));
            Assert.That(Submit(battle, 0, new TargetIntent(1)), Is.EqualTo(BattleRefusal.Illegal), "a hero is not an attack target");
        }

        [Test]
        public void Attack_MeleeReachesOnlyNeighbors()
        {
            BattleModel battle = ThessaAtCenter();
            Figure near = AddEnemy(battle, "guard", Cell(7, 3));
            AddEnemy(battle, "guard", Cell(8, 3));
            PlayTo(battle, 0, "ic6", StepOp.Attack);
            Assert.That(TargetIds(battle), Is.EqualTo(new List<int> { near.Id }));
        }

        [Test]
        public void Attack_MultiTarget_NamesEachTargetOnce()
        {
            BattleModel battle = ThessaAtCenter();
            Figure west = AddEnemy(battle, "captain", Cell(5, 3));
            Figure east = AddEnemy(battle, "captain", Cell(7, 3));
            AddEnemy(battle, "captain", Cell(7, 2));

            // Mason's Temper: move 1; attack 2 targets 2.
            PlayTo(battle, 0, "ic10", StepOp.Attack);
            Do(battle, 0, new TargetIntent(west.Id));
            Assert.That(battle.Heroes[0].HasActiveCard, Is.True, "one target left to name");
            Assert.That(TargetIds(battle), Does.Not.Contain(west.Id));
            Assert.That(Submit(battle, 0, new TargetIntent(west.Id)), Is.EqualTo(BattleRefusal.Illegal), "already hit by this step");

            Do(battle, 0, new TargetIntent(east.Id));
            Assert.That(battle.Heroes[0].HasActiveCard, Is.False, "two targets named");
            Assert.That(west.Hp, Is.EqualTo(west.MaxHp - 2));
            Assert.That(east.Hp, Is.EqualTo(east.MaxHp - 2));

            // Make an Entrance: move 3; attack 2.
            PlayTo(battle, 0, "ic6", StepOp.Attack);
            Assert.That(TargetIds(battle), Does.Contain(west.Id), "the next card's attack may hit what the last card hit");
        }

        [Test]
        public void Attack_MultiTarget_EndsWhenNothingIsLeftInReach()
        {
            BattleModel battle = ThessaAtCenter();
            Figure only = AddEnemy(battle, "captain", Cell(5, 3));

            PlayTo(battle, 0, "ic10", StepOp.Attack);
            Do(battle, 0, new TargetIntent(only.Id));
            Assert.That(battle.Heroes[0].HasActiveCard, Is.False);
        }

        [Test]
        public void Attack_Area_HitsEveryNeighborWithoutAPick()
        {
            BattleModel battle = ThessaAtCenter();
            Figure west    = AddEnemy(battle, "captain", Cell(5, 3));
            Figure east    = AddEnemy(battle, "captain", Cell(7, 3));
            Figure outside = AddEnemy(battle, "captain", Cell(8, 3));
            RecordingBattleListener events = Record(battle);

            // Clear the Square: move 2; attack 2 area. Leaving the move resolves the attack.
            Play(battle, 0, "ic1");
            Do(battle, 0, new SkipStepIntent());

            Assert.That(west.Hp, Is.EqualTo(west.MaxHp - 2));
            Assert.That(east.Hp, Is.EqualTo(east.MaxHp - 2));
            Assert.That(outside.Hp, Is.EqualTo(outside.MaxHp));
            Assert.That(events.Events.FindAll(ev => ev is AttackEvent), Has.Count.EqualTo(2), "one attack per figure hit");
            Assert.That(battle.Heroes[0].HasActiveCard, Is.False);

            // The step is announced before its hits, so a client can name it before they play.
            int announced = events.Events.FindIndex(ev => ev is AutoStepEvent);
            Assert.That(announced, Is.GreaterThanOrEqualTo(0).And.LessThan(events.Events.FindIndex(ev => ev is AttackEvent)));
            AutoStepEvent auto = (AutoStepEvent)events.Events[announced];
            Assert.That((auto.Seat, auto.Step.Op, auto.Step.Area), Is.EqualTo((0, StepOp.Attack, true)));
        }

        [Test]
        public void Attack_DealsItsStrength()
        {
            BattleModel battle = ThessaAtCenter();
            Figure captain = AddEnemy(battle, "captain", Cell(7, 3));
            RecordingBattleListener events = Record(battle);

            PlayTo(battle, 0, "ic6", StepOp.Attack);
            Do(battle, 0, new TargetIntent(captain.Id));

            Assert.That(captain.Hp, Is.EqualTo(captain.MaxHp - 2));
            AttackEvent attack = (AttackEvent)events.Events.Find(ev => ev is AttackEvent);
            Assert.That(attack.Damage, Is.EqualTo(2));
        }

        #endregion

        #region Push

        [Test]
        public void Push_MovesTheTargetAwayFromTheAttacker()
        {
            BattleModel battle = ThessaAtCenter();
            Figure captain = AddEnemy(battle, "captain", Cell(5, 3));
            RecordingBattleListener events = Record(battle);

            // Bell-Ringer: move 1; attack 2 push 2.
            PlayTo(battle, 0, "ic3", StepOp.Attack);
            Do(battle, 0, new TargetIntent(captain.Id));

            Assert.That(Hex.Distance(Center, captain.Pos), Is.EqualTo(3), "pushed two hexes further away");
            Assert.That(battle.Map.IsStandable(captain.Pos), Is.True);
            PushedEvent pushed = (PushedEvent)events.Events.Find(ev => ev is PushedEvent);
            Assert.That(pushed.Path, Has.Count.EqualTo(2));
            Assert.That(pushed.Path[^1], Is.EqualTo(captain.Pos));
        }

        [Test]
        public void Push_GoesInAStraightLineAwayFromTheAttacker()
        {
            BattleModel battle = ThessaAtCenter();
            Figure captain = AddEnemy(battle, "captain", Cell(5, 3));

            PlayTo(battle, 0, "ic3", StepOp.Attack);
            Do(battle, 0, new TargetIntent(captain.Id));

            Assert.That(captain.Pos, Is.EqualTo(Cell(3, 3)), "along the row, away from the hero");
            Assert.That(captain.Hp, Is.EqualTo(captain.MaxHp - 2), "a push with room deals no damage of its own");
        }

        [Test]
        public void Push_IntoARuinDealsCollisionDamageForEachHexNotTravelled()
        {
            BattleModel battle = ThessaAtCenter();
            PlaceHero(battle, 0, Cell(6, 3));
            Figure captain = AddEnemy(battle, "captain", Cell(7, 3));
            Assert.That(battle.Map.TerrainAt(Cell(9, 3)), Is.EqualTo(Terrain.Rock), "test setup: a ruin two hexes behind the captain");
            RecordingBattleListener events = Record(battle);

            // Door Slam: move 2; attack 2 push 3. One hex of the push is free, two are not travelled.
            battle.Heroes[0].Hand.Add(Card("ic12"));
            PlayTo(battle, 0, "ic12", StepOp.Attack);
            Do(battle, 0, new TargetIntent(captain.Id));

            Assert.That(captain.Pos, Is.EqualTo(Cell(8, 3)));
            Assert.That(captain.Hp, Is.EqualTo(captain.MaxHp - 2 - 2 * Config.Global.CollisionDamage));
            SplashEvent collision = (SplashEvent)events.Events.Find(ev => ev is SplashEvent);
            Assert.That((collision.TargetId, collision.Damage), Is.EqualTo((captain.Id, 2 * Config.Global.CollisionDamage)));
        }

        [Test]
        public void Push_IntoAnotherEnemyDamagesBoth()
        {
            BattleModel battle = ThessaAtCenter();
            Figure captain = AddEnemy(battle, "captain", Cell(7, 3));
            Figure behind  = AddEnemy(battle, "captain", Cell(8, 3));

            // Bell-Ringer: attack 2 push 2, with no hex of the push free.
            PlayTo(battle, 0, "ic3", StepOp.Attack);
            Do(battle, 0, new TargetIntent(captain.Id));

            int collision = 2 * Config.Global.CollisionDamage;
            Assert.That(captain.Pos, Is.EqualTo(Cell(7, 3)));
            Assert.That(captain.Hp, Is.EqualTo(captain.MaxHp - 2 - collision));
            Assert.That(behind.Hp, Is.EqualTo(behind.MaxHp - collision));
        }

        [Test]
        public void Push_IntoAHeroDamagesOnlyTheEnemy()
        {
            BattleModel battle = ThessaAtCenter();
            Figure captain = AddEnemy(battle, "captain", Cell(7, 3));
            PlaceHero(battle, 1, Cell(8, 3));
            int evadneHp = battle.HeroFigure(1).Hp;

            PlayTo(battle, 0, "ic3", StepOp.Attack);
            Do(battle, 0, new TargetIntent(captain.Id));

            Assert.That(captain.Hp, Is.EqualTo(captain.MaxHp - 2 - 2 * Config.Global.CollisionDamage));
            Assert.That(battle.HeroFigure(1).Hp, Is.EqualTo(evadneHp));
        }

        [Test]
        public void Push_ACollisionThatFellsScores()
        {
            BattleModel battle = ThessaAtCenter();
            Figure guard  = AddEnemy(battle, "guard", Cell(7, 3));
            Figure behind = AddEnemy(battle, "captain", Cell(8, 3));
            guard.Hp = 3;

            PlayTo(battle, 0, "ic3", StepOp.Attack);
            Do(battle, 0, new TargetIntent(guard.Id));

            Assert.That(guard.Alive, Is.False);
            Assert.That(behind.Alive, Is.True);
            Assert.That(battle.Score, Is.EqualTo(Config.Enemies[Enemy("guard")].Score));
            Assert.That(battle.Kills, Is.EqualTo(1));
        }

        [Test]
        public void Push_AFelledTargetIsNotPushed()
        {
            BattleModel battle = ThessaAtCenter();
            Figure guard = AddEnemy(battle, "guard", Cell(7, 3));
            guard.Hp = 1;
            RecordingBattleListener events = Record(battle);

            PlayTo(battle, 0, "ic3", StepOp.Attack);
            Do(battle, 0, new TargetIntent(guard.Id));

            Assert.That(guard.Alive, Is.False);
            Assert.That(events.Events.Exists(ev => ev is PushedEvent), Is.False);
        }

        #endregion

        #region Kills

        [Test]
        public void Kill_ScoresTheEnemy()
        {
            BattleModel battle = ThessaAtCenter();
            Figure guard = AddEnemy(battle, "guard", Cell(7, 3));
            guard.Hp = 1;
            int expected = Config.Enemies[Enemy("guard")].Score;

            PlayTo(battle, 0, "ic6", StepOp.Attack);
            Do(battle, 0, new TargetIntent(guard.Id));

            Assert.That(guard.Alive, Is.False);
            Assert.That(guard.Hp, Is.EqualTo(0));
            Assert.That(battle.Score, Is.EqualTo(expected));
            Assert.That(battle.Kills, Is.EqualTo(1));
            Assert.That(battle.FigureAt(Cell(7, 3)), Is.Null, "a felled enemy leaves its hex free");
        }

        [Test]
        public void KillSplash_HitsEnemiesNextToTheFelledOne()
        {
            BattleModel battle = ThessaAtCenter();
            battle.Heroes[0].Deeds.Add(Deed("bellcracked"));
            Figure victim   = AddEnemy(battle, "guard", Cell(7, 3));
            Figure adjacent = AddEnemy(battle, "guard", Cell(8, 3));
            Figure weak     = AddEnemy(battle, "guard", Cell(7, 2));
            Figure apart    = AddEnemy(battle, "guard", Cell(4, 3));
            PlaceHero(battle, 1, Cell(7, 4));
            victim.Hp = 1;
            weak.Hp   = 1;
            int evadneHp = battle.HeroFigure(1).Hp;
            Assert.That(Hex.Distance(victim.Pos, battle.HeroFigure(1).Pos), Is.EqualTo(1), "test setup");

            PlayTo(battle, 0, "ic6", StepOp.Attack);
            Do(battle, 0, new TargetIntent(victim.Id));

            Assert.That(adjacent.Hp, Is.EqualTo(adjacent.MaxHp - 1));
            Assert.That(weak.Alive, Is.False, "a splash can fell");
            Assert.That(apart.Hp, Is.EqualTo(apart.MaxHp), "not next to the felled enemy");
            Assert.That(battle.HeroFigure(0).Hp, Is.EqualTo(battle.HeroFigure(0).MaxHp), "heroes are not splashed");
            Assert.That(battle.HeroFigure(1).Hp, Is.EqualTo(evadneHp), "heroes are not splashed");
            Assert.That(battle.Kills, Is.EqualTo(2));
            Assert.That(battle.Score, Is.EqualTo(2 * Config.Enemies[Enemy("guard")].Score));
        }

        [Test]
        public void KillSplash_AnAreaAttackDoesNotHitAnEnemyItsSplashFelled()
        {
            BattleModel battle = ThessaAtCenter();
            battle.Heroes[0].Deeds.Add(Deed("bellcracked"));
            Figure first  = AddEnemy(battle, "guard", Cell(7, 3));
            Figure second = AddEnemy(battle, "guard", Cell(7, 2));
            first.Hp  = 2;
            second.Hp = 1;
            Assert.That(Hex.Distance(Center, first.Pos), Is.EqualTo(1), "test setup");
            Assert.That(Hex.Distance(Center, second.Pos), Is.EqualTo(1), "test setup");
            Assert.That(Hex.Distance(first.Pos, second.Pos), Is.EqualTo(1), "test setup");
            RecordingBattleListener events = Record(battle);

            // Clear the Square: move 2; attack 2 area. The first guard falls to the attack and its splash fells the second.
            Play(battle, 0, "ic1");
            Do(battle, 0, new SkipStepIntent());

            Assert.That((first.Alive, second.Alive), Is.EqualTo((false, false)));
            Assert.That(events.Events.FindAll(ev => ev is AttackEvent), Has.Count.EqualTo(1), "the second guard was already down");
            Assert.That(battle.Kills, Is.EqualTo(2));
            Assert.That(battle.Score, Is.EqualTo(2 * Config.Enemies[Enemy("guard")].Score));
        }

        [Test]
        public void WithoutKillSplash_AKillDoesNotSplash()
        {
            BattleModel battle = ThessaAtCenter();
            Figure victim   = AddEnemy(battle, "guard", Cell(7, 3));
            Figure adjacent = AddEnemy(battle, "guard", Cell(8, 3));
            victim.Hp = 1;

            PlayTo(battle, 0, "ic6", StepOp.Attack);
            Do(battle, 0, new TargetIntent(victim.Id));

            Assert.That(adjacent.Hp, Is.EqualTo(adjacent.MaxHp));
        }

        #endregion

        #region Heals

        [Test]
        public void Heal_ReachesSelfAndAlliesInRange_AndClampsToMaxHp()
        {
            BattleModel battle = Empty();
            PlaceHero(battle, 0, Center);
            PlaceHero(battle, 1, Cell(7, 3));
            Figure thessa = battle.HeroFigure(0);
            Figure evadne = battle.HeroFigure(1);
            evadne.Hp = evadne.MaxHp - 1;
            AddEnemy(battle, "guard", Cell(5, 3));

            // Stand Behind Me: move 2; heal 3 range 1; shield 2.
            PlayTo(battle, 0, "ic9", StepOp.Heal);
            Assert.That(TargetIds(battle), Is.EquivalentTo(new[] { thessa.Id, evadne.Id }), "self and the neighbor, never an enemy");

            Do(battle, 0, new TargetIntent(evadne.Id));
            Assert.That(evadne.Hp, Is.EqualTo(evadne.MaxHp), "healed 1 of 3");
        }

        [Test]
        public void Heal_DoesNotReachAnAllyOutOfRange()
        {
            BattleModel battle = Empty();
            PlaceHero(battle, 0, Center);
            PlaceHero(battle, 1, Cell(8, 3));
            PlayTo(battle, 0, "ic9", StepOp.Heal);
            Assert.That(TargetIds(battle), Is.EqualTo(new List<int> { 0 }));
            Assert.That(Submit(battle, 0, new TargetIntent(1)), Is.EqualTo(BattleRefusal.Illegal));
        }

        [Test]
        public void Heal_RangeZeroIsSelfOnly()
        {
            BattleModel battle = Empty();
            PlaceHero(battle, 0, Center);
            PlaceHero(battle, 1, Cell(7, 3));
            battle.HeroFigure(0).Hp = 3;
            battle.Heroes[0].Hand.Add(Card("ic11"));
            // Keystone: attack 3; heal 2 range 0.
            PlayTo(battle, 0, "ic11", StepOp.Heal);

            Assert.That(TargetIds(battle), Is.EqualTo(new List<int> { 0 }));
            Do(battle, 0, new TargetIntent(0));
            Assert.That(battle.HeroFigure(0).Hp, Is.EqualTo(5));
        }

        #endregion

        #region Exhaust and Deeds

        [Test]
        public void Exhaust_RemovesTheCardForTheBattle()
        {
            BattleModel battle = ThessaAtCenter();
            Figure captain = AddEnemy(battle, "captain", Cell(8, 3));
            CardInfo card = Config.Cards[Card("ic7")];
            Assert.That(card.Exhaust, Is.True, "test setup");

            // Bronze Thunder: attack 5 range 3, Exhaust.
            Play(battle, 0, "ic7");
            Do(battle, 0, new TargetIntent(captain.Id));

            HeroState hero = battle.Heroes[0];
            Assert.That(hero.Hand, Does.Not.Contain(card.Id));
            Assert.That(hero.Discard, Does.Not.Contain(card.Id));
            Assert.That(hero.Exhausted, Is.EqualTo(new List<CardId> { card.Id }));
            Assert.That(hero.Deeds, Is.Empty, "an exhausted card grants nothing");
            Play(battle, 0, "ic6");
        }

        [Test]
        public void Exhaust_ASkippedCardIsStillExhausted()
        {
            BattleModel battle = ThessaAtCenter();
            Play(battle, 0, "ic7");
            Do(battle, 0, new SkipStepIntent());
            Assert.That(battle.Heroes[0].Exhausted, Does.Contain(Card("ic7")));
        }

        [Test]
        public void Deeds_ComeFromTheSeatAndLastTheBattle()
        {
            BattleModel battle = BattleTestHelper.Create(Config);
            battle.Seats[0].Deeds = new List<DeedId> { Deed("doorholds"), Deed("heavyhand") };
            BattleTestHelper.Arrive(battle, 0);
            BattleTestHelper.Arrive(battle, 1);

            Assert.That(battle.Heroes[0].Deeds, Is.EqualTo(battle.Seats[0].Deeds));
            Assert.That(battle.Heroes[0].Deeds, Is.Not.SameAs(battle.Seats[0].Deeds), "the battle holds its own copy");
            Assert.That(battle.Heroes[1].Deeds, Is.Empty);
            Assert.That(Step(battle, 0, "ic6", 1).Amount, Is.EqualTo(Config.Cards[Card("ic6")].Steps[1].Amount + 1), "applies from the first turn");

            EndPartyTurn(battle);
            Assert.That(battle.Round, Is.EqualTo(2), "test setup");
            Assert.That(battle.Heroes[0].Deeds, Is.EqualTo(battle.Seats[0].Deeds), "still held in the next round");
        }

        static ActionStep Step(BattleModel battle, int seat, string card, int index = 0)
            => BattleRules.EffectiveSteps(battle, seat, battle.Content.Cards[Card(card)])[index];

        [Test]
        public void Deeds_ChangeEffectiveSteps()
        {
            BattleModel battle = Empty();
            HeroState hero = battle.Heroes[0];

            ActionStep melee  = Step(battle, 0, "ic6", 1);  // attack 2
            ActionStep ranged = Step(battle, 0, "ic4");     // attack 3 range 3
            ActionStep push   = Step(battle, 0, "ic3", 1);  // attack 2 push 2
            ActionStep move   = Step(battle, 0, "ic6", 0);  // move 3
            ActionStep heal   = Step(battle, 0, "ic9", 1);  // heal 3 range 1
            ActionStep self   = Step(battle, 0, "ic11", 1); // heal 2 range 0
            ActionStep shield = Step(battle, 0, "ic9", 2);  // shield 2

            hero.Deeds.Add(Deed("heavyhand"));
            Assert.That(Step(battle, 0, "ic6", 1).Amount, Is.EqualTo(melee.Amount + 1));
            Assert.That(Step(battle, 0, "ic4").Amount, Is.EqualTo(ranged.Amount + 1));

            hero.Deeds.Clear();
            hero.Deeds.Add(Deed("westwind"));
            Assert.That(Step(battle, 0, "ic4").Range, Is.EqualTo(ranged.Range + 1), "a ranged attack reaches further");
            Assert.That(Step(battle, 0, "ic6", 1).Range, Is.EqualTo(melee.Range), "a melee attack stays melee");
            Assert.That(Step(battle, 0, "ic9", 1).Range, Is.EqualTo(heal.Range + 1));
            Assert.That(Step(battle, 0, "ic11", 1).Range, Is.EqualTo(0), "a self heal stays a self heal");

            hero.Deeds.Clear();
            hero.Deeds.Add(Deed("nowall"));
            Assert.That(Step(battle, 0, "ic6", 0).Amount, Is.EqualTo(move.Amount + 1));

            hero.Deeds.Clear();
            hero.Deeds.Add(Deed("mendingword"));
            Assert.That(Step(battle, 0, "ic9", 1).Amount, Is.EqualTo(heal.Amount + 1));
            Assert.That(Step(battle, 0, "ic11", 1).Amount, Is.EqualTo(self.Amount + 1));

            hero.Deeds.Clear();
            hero.Deeds.Add(Deed("nextvalley"));
            Assert.That(Step(battle, 0, "ic3", 1).Push, Is.EqualTo(push.Push + 1));
            Assert.That(Step(battle, 0, "ic6", 1).Push, Is.EqualTo(0), "an attack without push gains none");

            hero.Deeds.Clear();
            hero.Deeds.Add(Deed("heavyhand"));
            hero.Deeds.Add(Deed("nowall"));
            hero.Deeds.Add(Deed("mendingword"));
            Assert.That(Step(battle, 0, "ic9", 2).Amount, Is.EqualTo(shield.Amount), "no Deed touches a shield");

            hero.Deeds.Clear();
            hero.Deeds.Add(Deed("heavyhand"));
            hero.Deeds.Add(Deed("heavyhand"));
            Assert.That(Step(battle, 0, "ic6", 1).Amount, Is.EqualTo(melee.Amount + 2), "Deeds stack");
        }

        [Test]
        public void Deeds_AreThePlayersOwn()
        {
            BattleModel battle = Empty();
            ActionStep before = Step(battle, 1, "ew5");
            battle.Heroes[0].Deeds.Add(Deed("heavyhand"));
            Assert.That(Step(battle, 1, "ew5").Amount, Is.EqualTo(before.Amount), "Thessa's Deed does not help Evadne");
        }

        [Test]
        public void Armor_ReducesEnemyDamage()
        {
            BattleModel battle = Empty();
            PlaceHero(battle, 0, Center);
            battle.Heroes[0].Deeds.Add(Deed("doorholds"));
            Figure guard = AddEnemy(battle, "guard", Cell(7, 3));
            RecordingBattleListener events = Record(battle);
            EndPartyTurn(battle);

            AttackEvent attack = (AttackEvent)events.Events.Find(ev => ev is AttackEvent);
            Assert.That(attack.AttackerId, Is.EqualTo(guard.Id));
            Assert.That(attack.Damage, Is.EqualTo(guard.Attack - 1));
        }

        #endregion

        #region Winds

        [Test]
        public void Winds_EachWindAddsItsBonus()
        {
            BattleModel battle = Empty();
            Assert.That(Config.Cards[Card("ew2")].Wind, Is.EqualTo(WindName.North), "test setup");
            Assert.That(Config.Cards[Card("ew4")].Wind, Is.EqualTo(WindName.East), "test setup");
            Assert.That(Config.Cards[Card("ew1")].Wind, Is.EqualTo(WindName.South), "test setup");
            Assert.That(Config.Cards[Card("ew5")].Wind, Is.EqualTo(WindName.West), "test setup");
            Assert.That(Config.Cards[Card("ew9")].Wind, Is.EqualTo(WindName.West), "test setup");

            // North: +1 push. Cold Horizon: move 2; attack 2 area push 1.
            Assert.That(Step(battle, 1, "ew2", 1).Push, Is.EqualTo(2));
            Assert.That(Step(battle, 1, "ew2", 1).Amount, Is.EqualTo(2));
            // East: +1 move. Weightless: move 3 jump.
            Assert.That(Step(battle, 1, "ew4").Amount, Is.EqualTo(4));
            Assert.That(Step(battle, 1, "ew4").Jump, Is.True);
            // South: +1 attack. Falling Stars: attack 2 range 3 targets 2.
            Assert.That(Step(battle, 1, "ew1").Amount, Is.EqualTo(3));
            Assert.That(Step(battle, 1, "ew1").Range, Is.EqualTo(3));
            Assert.That(Step(battle, 1, "ew1").Targets, Is.EqualTo(2));
            // West: +1 range and +1 healing. Constellation Line: attack 3 range 3. Late Delivery: move 2; heal 3 range 3.
            Assert.That(Step(battle, 1, "ew5").Range, Is.EqualTo(4));
            Assert.That(Step(battle, 1, "ew5").Amount, Is.EqualTo(3));
            Assert.That(Step(battle, 1, "ew9", 1).Amount, Is.EqualTo(4));
            Assert.That(Step(battle, 1, "ew9", 1).Range, Is.EqualTo(4));
        }

        [Test]
        public void Winds_ApplyToEveryStepTheyTouch()
        {
            BattleModel battle = Empty();
            // Late Delivery (West): its move gains nothing; West touches range and heals only.
            Assert.That(Step(battle, 1, "ew9", 0).Amount, Is.EqualTo(2));
            // Between Two Gusts (East): move 2 jump; attack 2 range 3. The move gains, the attack does not.
            Assert.That(Step(battle, 1, "ew8", 0).Amount, Is.EqualTo(3));
            Assert.That(Step(battle, 1, "ew8", 1).Amount, Is.EqualTo(2));
            // Sheltering Gale (West): attack 2 range 3; heal 2 range 2. Both steps reach further, the heal heals more.
            Assert.That(Step(battle, 1, "ew6", 0).Range, Is.EqualTo(4));
            Assert.That(Step(battle, 1, "ew6", 1).Range, Is.EqualTo(3));
            Assert.That(Step(battle, 1, "ew6", 1).Amount, Is.EqualTo(3));
        }

        [Test]
        public void Winds_DoNotApplyToAHeroWithoutTheTrait()
        {
            BattleModel battle = Empty();
            Assert.That(Step(battle, 0, "ic6", 1).Amount, Is.EqualTo(2));
            Assert.That(Step(battle, 0, "ic6", 0).Amount, Is.EqualTo(3));
        }

        #endregion
    }
}
