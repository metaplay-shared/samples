using System;
using System.Collections.Generic;

namespace Game.Logic
{
    /// <summary>
    /// The policy that plays a seat nobody is playing: the computer partner when no other player joins, a seat whose player left,
    /// and the rest of a turn whose deadline lapsed. It reads only the public battle and answers with the same
    /// intents a client sends, so it can never do anything a player could not.
    /// <para>
    /// It is deliberately simple and has no randomness: play the card worth the most until none is worth
    /// playing, attack what is in reach, otherwise get in reach, and heal the most hurt hero the heal reaches. It asks
    /// the rules what a step reaches (<see cref="BattleRules.TargetsFrom"/>), so it never values a target it could not
    /// pick. It never calls or answers a retreat; that decision belongs to a person.
    /// </para>
    /// </summary>
    public static class Sidekick
    {
        /// <summary>
        /// Whether the battle is waiting for a decision from a seat. <see cref="Choose"/> returns an intent
        /// exactly when this is true, and this is much cheaper to ask.
        /// </summary>
        public static bool IsWaitingFor(BattleModel battle, int seat)
        {
            switch (battle.Phase)
            {
                case BattlePhase.Heroes: return battle.IsHeroActing(seat);
                default:                 return false;
            }
        }

        /// <summary>The next intent for a seat, or null when the battle is not waiting for it.</summary>
        public static BattleIntent Choose(BattleModel battle, int seat)
        {
            if (!IsWaitingFor(battle, seat))
                return null;
            return ChooseTurn(battle, seat);
        }

        static BattleIntent ChooseTurn(BattleModel battle, int seat)
        {
            HeroState hero = battle.Heroes[seat];
            if (!hero.HasActiveCard)
            {
                CardId card = BestCard(battle, seat);
                return card != null ? new PlayCardIntent(card) : new EndHeroTurnIntent();
            }

            List<ActionStep> steps = BattleRules.EffectiveSteps(battle, seat, battle.Content.Cards[hero.ActiveCard]);
            ActionStep       step  = steps[hero.StepIndex];
            if (step.Op == StepOp.Move)
            {
                Hex? destination = ChooseMove(battle, seat, steps);
                return destination.HasValue ? new MoveIntent(destination.Value) : new SkipStepIntent();
            }

            List<Figure> targets = BattleRules.StepTargets(battle, seat);
            Figure best = null;
            foreach (Figure target in targets)
            {
                if (step.Op == StepOp.Heal)
                {
                    int missing = target.MaxHp - target.Hp;
                    if (missing > 0 && (best == null || missing > best.MaxHp - best.Hp))
                        best = target;
                }
                else if (best == null || target.Hp < best.Hp)
                    best = target;
            }
            return best != null ? new TargetIntent(best.Id) : new SkipStepIntent();
        }

        /// <summary>
        /// The playable card worth the most right now, or null when no card is worth playing. On equal worth the
        /// one earlier in the hand wins.
        /// </summary>
        static CardId BestCard(BattleModel battle, int seat)
        {
            HeroState hero      = battle.Heroes[seat];
            Situation situation = new Situation(battle, seat);
            CardId    best      = null;
            int       bestValue = 0;
            foreach (CardId cardId in hero.Hand)
            {
                if (!BattleRules.CanPlayCard(battle, seat, cardId))
                    continue;
                CardInfo card  = battle.Content.Cards[cardId];
                int      value = CardValue(battle, seat, card, situation);
                if (value > bestValue)
                {
                    best      = cardId;
                    bestValue = value;
                }
            }
            return best;
        }

        /// <summary>
        /// How much a card is worth playing now. An attack or heal step counts only if the rules' targeting
        /// (<see cref="BattleRules.TargetsFrom"/>) gives it a target from a hex the card's earlier moves can reach,
        /// so a card is not spent swinging at nothing or healing nobody. A card that moves but is otherwise worth
        /// nothing is worth a little when no enemy is in reach of any attack in hand, so a hero still closes in.
        /// The card's moves before a step count as one move of their summed points, jumping if any of them jumps, and
        /// each step is valued on its own, so a card whose steps want different hexes is valued above what one route
        /// can deliver.
        /// </summary>
        static int CardValue(BattleModel battle, int seat, CardInfo card, Situation situation)
        {
            int  moved = 0;
            bool jump  = false;
            int  value = 0;
            foreach (ActionStep step in BattleRules.EffectiveSteps(battle, seat, card))
            {
                switch (step.Op)
                {
                    case StepOp.Move:
                        moved += step.Amount;
                        jump  |= step.Jump;
                        break;
                    case StepOp.Attack:
                        if (situation.HasTarget(step, moved, jump))
                            value += step.Amount * (step.Area ? 2 : step.Targets) + (step.Range > 1 ? 1 : 0);
                        break;
                    case StepOp.Heal:
                        value += situation.MostMissingHpInReach(step, moved, jump) >= step.Amount ? step.Amount + 2 : 0;
                        break;
                    case StepOp.Draw:
                        value += Math.Min(step.Amount, situation.Drawable) * 2;
                        break;
                    case StepOp.Shield:
                        value += situation.NearestEnemy <= 4 ? step.Amount : 0;
                        break;
                }
            }
            if (moved > 0 && value == 0 && situation.AliveEnemies > 0 && situation.NothingInReach())
                value = 1;
            // An exhausted card is gone for the battle, so it waits for a crowd worth spending it on.
            if (card.Exhaust && value > 0)
                value += situation.AliveEnemies >= 3 ? 1 : -4;
            return value;
        }

        /// <summary>The most health missing from any hero a heal step reaches with the hero on a hex, or 0.</summary>
        static int MostMissingHpFrom(BattleModel battle, int seat, ActionStep step, Hex pos)
        {
            int missing = 0;
            foreach (Figure target in BattleRules.TargetsFrom(battle, seat, step, pos))
                missing = Math.Max(missing, target.MaxHp - target.Hp);
            return missing;
        }

        /// <summary>What every card of one choice is scored against, worked out once for the whole hand.</summary>
        sealed class Situation
        {
            readonly BattleModel _battle;
            readonly int         _seat;
            public readonly Hex Pos;
            public readonly int NearestEnemy;
            public readonly int AliveEnemies;
            /// <summary>How many cards a draw step could draw once the card played has left the hand.</summary>
            public readonly int Drawable;
            readonly Dictionary<(int Moved, bool Jump), List<Hex>> _stands = new Dictionary<(int Moved, bool Jump), List<Hex>>();
            bool? _nothingInReach;

            public Situation(BattleModel battle, int seat)
            {
                _battle       = battle;
                _seat         = seat;
                Pos           = battle.HeroFigure(seat).Pos;
                NearestEnemy  = NearestEnemyDistance(battle, Pos);
                AliveEnemies  = battle.AliveEnemyCount;
                HeroState hero = battle.Heroes[seat];
                Drawable       = Math.Min(battle.Content.Global.MaxHandSize - (hero.Hand.Count - 1), hero.DrawPile.Count + hero.Discard.Count);
            }

            /// <summary>
            /// The hexes the hero could stand on after moving up to <paramref name="moved"/> hexes: where it stands
            /// and every hex a move of that many points reaches.
            /// </summary>
            List<Hex> Stands(int moved, bool jump)
            {
                if (!_stands.TryGetValue((moved, jump), out List<Hex> stands))
                {
                    stands = new List<Hex> { Pos };
                    if (moved > 0)
                        stands.AddRange(PathMap.Destinations(_battle, _battle.HeroFigure(_seat), moved, jump));
                    _stands[(moved, jump)] = stands;
                }
                return stands;
            }

            /// <summary>Whether an attack step has a target from a hex a move of <paramref name="moved"/> points reaches.</summary>
            public bool HasTarget(ActionStep step, int moved, bool jump)
            {
                // No hex that far away can reach an enemy beyond the move plus the reach.
                if (NearestEnemy > moved + step.Reach)
                    return false;
                foreach (Hex pos in Stands(moved, jump))
                {
                    if (BattleRules.TargetsFrom(_battle, _seat, step, pos).Count > 0)
                        return true;
                }
                return false;
            }

            /// <summary>The most health missing from any hero a heal step reaches from a hex a move of <paramref name="moved"/> points reaches, or 0.</summary>
            public int MostMissingHpInReach(ActionStep step, int moved, bool jump)
            {
                int missing = 0;
                foreach (Hex pos in Stands(moved, jump))
                    missing = Math.Max(missing, MostMissingHpFrom(_battle, _seat, step, pos));
                return missing;
            }

            /// <summary>Whether no enemy is in reach of any attack in the hand from where the hero stands.</summary>
            public bool NothingInReach()
            {
                _nothingInReach ??= !EnemyInReach(_battle, Pos, Math.Max(1, HandAttackReach(_battle, _seat)));
                return _nothingInReach.Value;
            }
        }

        /// <summary>The longest attack reach among the cards in the hero's hand, or 0 when there is none.</summary>
        static int HandAttackReach(BattleModel battle, int seat)
        {
            int reach = 0;
            foreach (CardId cardId in battle.Heroes[seat].Hand)
            {
                CardInfo card = battle.Content.Cards[cardId];
                foreach (ActionStep step in BattleRules.EffectiveSteps(battle, seat, card))
                {
                    if (step.Op == StepOp.Attack)
                        reach = Math.Max(reach, step.Reach);
                }
            }
            return reach;
        }

        static bool EnemyInReach(BattleModel battle, Hex from, int range)
        {
            foreach (Figure figure in battle.Figures)
            {
                if (!figure.IsHero && figure.Alive && BattleRules.InReach(battle, from, figure.Pos, range))
                    return true;
            }
            return false;
        }

        static int NearestEnemyDistance(BattleModel battle, Hex from)
        {
            int nearest = int.MaxValue;
            foreach (Figure figure in battle.Figures)
            {
                if (!figure.IsHero && figure.Alive)
                    nearest = Math.Min(nearest, Hex.Distance(from, figure.Pos));
            }
            return nearest;
        }

        /// <summary>
        /// The reach of the attack still to come after the current move: a later step of the card in play, or else
        /// the longest attack in the hand, which the hero plays this turn or the next. 0 when there is none.
        /// </summary>
        static int UpcomingAttackReach(BattleModel battle, int seat, List<ActionStep> steps)
        {
            HeroState hero = battle.Heroes[seat];
            for (int ndx = hero.StepIndex + 1; ndx < steps.Count; ndx++)
            {
                if (steps[ndx].Op == StepOp.Attack)
                    return steps[ndx].Reach;
            }
            return HandAttackReach(battle, seat);
        }

        /// <summary>The first step of an op after the current one of the card in play, or null.</summary>
        static ActionStep NextStepOf(BattleModel battle, int seat, List<ActionStep> steps, StepOp op)
        {
            for (int ndx = battle.Heroes[seat].StepIndex + 1; ndx < steps.Count; ndx++)
            {
                if (steps[ndx].Op == op)
                    return steps[ndx];
            }
            return null;
        }

        /// <summary>Where to move, or null to stay put.</summary>
        static Hex? ChooseMove(BattleModel battle, int seat, List<ActionStep> steps)
        {
            Figure     hero = battle.HeroFigure(seat);
            ActionStep step = steps[battle.Heroes[seat].StepIndex];
            List<Hex>  hexes = new List<Hex> { hero.Pos };
            hexes.AddRange(PathMap.Destinations(battle, hero, step.Amount, step.Jump));

            // A heal later in the card keeps the hero to the hexes from which it reaches the hero missing the most health.
            ActionStep heal = NextStepOf(battle, seat, steps, StepOp.Heal);
            if (heal != null)
            {
                List<int> missing     = hexes.ConvertAll(hex => MostMissingHpFrom(battle, seat, heal, hex));
                int       mostMissing = 0;
                foreach (int hp in missing)
                    mostMissing = Math.Max(mostMissing, hp);
                if (mostMissing > 0)
                {
                    List<Hex> healFrom = new List<Hex>();
                    for (int ndx = 0; ndx < hexes.Count; ndx++)
                    {
                        if (missing[ndx] == mostMissing)
                            healFrom.Add(hexes[ndx]);
                    }
                    hexes = healFrom;
                }
            }

            // Where the hero stands if it is still allowed, otherwise the first hex that is.
            Hex best = hexes[0];
            int reach = UpcomingAttackReach(battle, seat, steps);
            // A hero that fights at range keeps its distance when it has no attack left this turn.
            bool keepsDistance = battle.Content.Heroes[battle.Seats[seat].Hero].Trait == HeroTrait.Winds;
            if (battle.AliveEnemyCount > 0 && (reach > 0 || keepsDistance))
            {
                int bestScore = MoveScore(battle, best, reach);
                foreach (Hex hex in hexes)
                {
                    int score = MoveScore(battle, hex, reach);
                    if (score < bestScore)
                    {
                        bestScore = score;
                        best      = hex;
                    }
                }
            }
            return best == hero.Pos ? null : best;
        }

        /// <summary>How good a hex is to stand on. Lower is better.</summary>
        static int MoveScore(BattleModel battle, Hex hex, int reach)
        {
            int nearest = NearestEnemyDistance(battle, hex);
            if (reach == 0)
                return -nearest;
            if (EnemyInReach(battle, hex, reach))
                return reach > 1 ? -nearest : 0;
            // Not in reach from here: closer is better, and always worse than any hex that is in reach.
            return 1000 + nearest;
        }
    }
}
