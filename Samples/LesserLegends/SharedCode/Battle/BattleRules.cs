using Metaplay.Core;
using Metaplay.Core.Math;
using System;
using System.Collections.Generic;

namespace Game.Logic
{
    /// <summary>
    /// The rules of a battle. Every method here is a pure function of the model and its arguments: no clock,
    /// no randomness except a generator the caller seeds from the action being executed.
    /// </summary>
    public static class BattleRules
    {
        /// <summary>The health the party walks away with, counting a fallen hero's as none, and its full health.</summary>
        public static (int Hp, int MaxHp) PartyHealth(BattleModel battle)
        {
            int hp    = 0;
            int maxHp = 0;
            for (int seat = 0; seat < battle.Heroes.Count; seat++)
            {
                Figure hero = battle.HeroFigure(seat);
                hp    += hero.Alive ? hero.Hp : 0;
                maxHp += hero.MaxHp;
            }
            return (hp, maxHp);
        }

        /// <summary>
        /// The score the party keeps if it walks away now, by a retreat or at the round cap: part of the score
        /// depends on how much health it walks away with.
        /// </summary>
        public static int ScoreKeptLeaving(BattleModel battle)
        {
            (int hp, int maxHp) = PartyHealth(battle);
            int share = battle.Content.Global.HealthScorePercent;
            return battle.Score * ((100 - share) * maxHp + share * hp) / (100 * maxHp);
        }

        #region Setup and muster

        /// <summary>
        /// Seat the battle and open the muster. Called once by the host. A seat is built against its player's config,
        /// which can differ from the battle's after a config change, so the seat keeps only the island vote, cards and
        /// Deeds the battle knows. A battle cannot place a hero it does not know, so it is not made.
        /// </summary>
        public static void Setup(BattleModel battle, List<BattleSeat> seats, BattleTimings timings)
        {
            SharedGameConfig content = battle.Content;
            foreach (BattleSeat seat in seats)
            {
                if (seat.Hero == null || !content.Heroes.ContainsKey(seat.Hero))
                    throw new InvalidOperationException($"The battle's game config has no hero '{seat.Hero}'.");
                if (seat.IslandVote != null && !content.Islands.ContainsKey(seat.IslandVote))
                    seat.IslandVote = null;
                seat.Deck.RemoveAll(card => card == null || !content.Cards.ContainsKey(card));
                seat.Deeds.RemoveAll(deed => deed == null || !content.Deeds.ContainsKey(deed));
                if (seat.TestDrive != null && !seat.Deck.Contains(seat.TestDrive))
                    seat.TestDrive = null;
            }

            battle.Seats   = seats;
            battle.Timings = timings;
            battle.Phase   = BattlePhase.Muster;
            ArmDeadline(battle, BattleDeadlineKind.Muster);
        }

        /// <summary>Whether every human seat's player has been at the table, or declined the battle and left the seat to the sidekick (<see cref="BattleSeatDeclined"/>): this closes the muster.</summary>
        public static bool MusterIsComplete(BattleModel battle) => !battle.Seats.Exists(seat => seat.AwaitsPlayer);

        /// <summary>Close the muster: settle the island, place the heroes with their decks and start round 1.</summary>
        public static void StartBattle(BattleModel battle, RandomPCG rng)
        {
            // The island is the one both seats asked for, or one of the two at random. A seat that asked for none
            // takes any island: if neither asked, it is drawn from those every seat may play.
            List<IslandId> votes = new List<IslandId>();
            foreach (BattleSeat seat in battle.Seats)
            {
                if (seat.IslandVote != null)
                    votes.Add(seat.IslandVote);
            }
            if (votes.Count == 0)
            {
                int lowest = int.MaxValue;
                foreach (BattleSeat seat in battle.Seats)
                    lowest = Math.Min(lowest, seat.Level);
                foreach (IslandInfo island in battle.Content.IslandsFor(lowest))
                    votes.Add(island.Id);
            }
            battle.Island = votes[votes.Count > 1 ? rng.NextInt(votes.Count) : 0];
            battle.Emit(new BattleStartedEvent { Island = battle.Island });

            BattleMap map = battle.Map;
            battle.Figures.Clear();
            battle.Heroes.Clear();
            for (int seat = 0; seat < battle.Seats.Count; seat++)
            {
                HeroInfo hero = battle.Content.Heroes[battle.Seats[seat].Hero];
                battle.Figures.Add(new Figure
                {
                    Id    = seat,
                    Seat  = seat,
                    Pos   = map.HeroStarts[seat],
                    Hp    = hero.Hp,
                    MaxHp = hero.Hp,
                    Alive = true,
                });
                battle.Heroes.Add(new HeroState
                {
                    DrawPile = new List<CardId>(battle.Seats[seat].Deck),
                    Deeds    = new List<DeedId>(battle.Seats[seat].Deeds),
                });
                battle.Emit(new FigureSpawnedEvent { FigureId = seat, Enemy = null, Pos = map.HeroStarts[seat], Hp = hero.Hp });
            }
            battle.NextFigureId = battle.Seats.Count;

            battle.Round = 0;
            BeginRound(battle, rng);
        }

        #endregion

        #region Clocks

        public static void ArmDeadline(BattleModel battle, BattleDeadlineKind kind)
        {
            MetaDuration duration = kind == BattleDeadlineKind.Muster ? battle.Timings.Muster : battle.Timings.Turn;
            if (duration <= MetaDuration.Zero)
            {
                ClearDeadline(battle);
                return;
            }
            if (kind == BattleDeadlineKind.Turn)
            {
                // One player playing both heroes gets the turn time for each of them.
                if (battle.IsOnePlayer)
                    duration *= BattleSeats.Count;
                duration += battle.Timings.Presentation;
            }
            battle.Pacing.DeadlineAt   = battle.CurrentTime + duration;
            battle.Pacing.DeadlineKind = kind;
        }

        public static void ClearDeadline(BattleModel battle)
        {
            battle.Pacing.DeadlineAt   = null;
            battle.Pacing.DeadlineKind = BattleDeadlineKind.None;
        }

        #endregion

        #region Rounds

        /// <summary>
        /// Whether the party may call a retreat at all. While false, no retreat can be called, the battle screen shows
        /// none, and a battle ends only at the round cap, on a wipe or when the players leave.
        /// </summary>
        public static readonly bool RetreatEnabled = false;

        public static bool CanRetreat(BattleModel battle)
            => RetreatEnabled && RetreatRoundReached(battle);

        /// <summary>Whether the battle is in a party turn late enough for a retreat, whether or not retreats are switched on.</summary>
        public static bool RetreatRoundReached(BattleModel battle)
            => battle.Phase == BattlePhase.Heroes && battle.Round > battle.Content.Global.EarliestRetreatRound;

        /// <summary>
        /// Whether a retreat called by <paramref name="caller"/> waits for the partner's answer: the party's veto is
        /// unspent and the partner's seat has a player of its own, neither bot-driven nor held by the caller. Otherwise
        /// the call ends the battle at once.
        /// </summary>
        public static bool RetreatWaitsForAnswer(BattleModel battle, int caller)
            => !battle.RetreatVetoUsed && !battle.Seats[BattleSeats.Other(caller)].IsBotDriven && !battle.IsOnePlayer;

        /// <summary>Start the next round: revive, spawn the wave, and open the party turn with fresh card plays and cards.</summary>
        static void BeginRound(BattleModel battle, RandomPCG rng)
        {
            GlobalConfig global = battle.Content.Global;
            battle.Round++;
            battle.RetreatCalledBy = BattleSeats.None;
            battle.RetreatVetoedSeat = BattleSeats.None;

            if (battle.Round > global.RoundCap)
            {
                battle.Round = global.RoundCap;
                End(battle, BattleOutcome.Completed);
                return;
            }

            foreach (HeroState hero in battle.Heroes)
            {
                hero.CardsPlayed = 0;
                hero.Shield      = 0;
            }

            battle.Phase = BattlePhase.Heroes;
            battle.Emit(new RoundStartedEvent { Round = battle.Round });

            // A hero who went down is back for the new round at half health. With no free hex anywhere, the
            // hero stays down until a round starts with one.
            for (int seat = 0; seat < battle.Heroes.Count; seat++)
            {
                Figure hero = battle.HeroFigure(seat);
                if (!hero.Alive && TryFindFreeHex(battle, hero.Pos, out Hex revivePos))
                {
                    hero.Pos   = revivePos;
                    hero.Hp    = (hero.MaxHp + 1) / 2;
                    hero.Alive = true;
                    battle.Emit(new HeroRevivedEvent { FigureId = hero.Id, Pos = hero.Pos, Hp = hero.Hp });
                }
            }

            foreach (WaveSpawn spawn in battle.IslandInfo.WaveFor(battle.Round))
                SpawnEnemy(battle, spawn);

            for (int seat = 0; seat < battle.Heroes.Count; seat++)
            {
                HeroState hero = battle.Heroes[seat];
                // A hero still down takes no part in the party turn.
                hero.TurnEnded = !battle.HeroFigure(seat).Alive;
                if (!hero.TurnEnded)
                    Draw(battle, seat, rng);
            }

            ArmDeadline(battle, BattleDeadlineKind.Turn);
        }

        /// <summary>Draw at the start of the party turn, until the hand holds <see cref="GlobalConfig.HandSize"/>.</summary>
        static void Draw(BattleModel battle, int seat, RandomPCG rng)
            => DrawCards(battle, seat, battle.Content.Global.HandSize - battle.Heroes[seat].Hand.Count, rng);

        /// <summary>
        /// Draw up to <paramref name="count"/> cards at random, stopping at <see cref="GlobalConfig.MaxHandSize"/>.
        /// An empty draw pile takes the discard pile back first; with both empty nothing more is drawn.
        /// </summary>
        static void DrawCards(BattleModel battle, int seat, int count, RandomPCG rng)
        {
            HeroState hero  = battle.Heroes[seat];
            int       drawn = 0;
            while (drawn < count && hero.Hand.Count < battle.Content.Global.MaxHandSize)
            {
                if (hero.DrawPile.Count == 0)
                {
                    if (hero.Discard.Count == 0)
                        break;
                    hero.DrawPile.AddRange(hero.Discard);
                    hero.Discard.Clear();
                    battle.Emit(new ReshuffledEvent { Seat = seat });
                }
                int ndx = rng.NextInt(hero.DrawPile.Count);
                hero.Hand.Add(hero.DrawPile[ndx]);
                hero.DrawPile.RemoveAt(ndx);
                drawn++;
            }
            if (drawn > 0)
                battle.Emit(new CardsDrawnEvent { Seat = seat, Count = drawn });
        }

        /// <summary>Spawn one enemy of a wave. With no free hex anywhere on the map, the enemy does not spawn this round.</summary>
        static void SpawnEnemy(BattleModel battle, WaveSpawn spawn)
        {
            EnemyInfo info = battle.Content.Enemies[spawn.Enemy];
            battle.Map.TryGetSpawnPoint(spawn.SpawnPoint, out Hex at);
            if (!TryFindFreeHex(battle, at, out Hex pos))
                return;
            Figure enemy = new Figure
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
            battle.Figures.Add(enemy);
            battle.Emit(new FigureSpawnedEvent { FigureId = enemy.Id, Enemy = enemy.Enemy, Pos = enemy.Pos, Hp = enemy.Hp });
        }

        /// <summary>
        /// The hex itself if a figure can be put there, otherwise the nearest one where it can, with the first in
        /// map order winning a tie. False if no hex of the map is free.
        /// </summary>
        static bool TryFindFreeHex(BattleModel battle, Hex wanted, out Hex found)
        {
            found = wanted;
            int bestDistance = int.MaxValue;
            foreach ((Hex hex, Terrain _) in battle.Map.Cells)
            {
                if (!battle.Map.IsStandable(hex) || battle.FigureAt(hex) != null)
                    continue;
                int distance = Hex.Distance(hex, wanted);
                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    found        = hex;
                }
            }
            return bestDistance != int.MaxValue;
        }

        static bool AllHeroesEnded(BattleModel battle)
        {
            foreach (HeroState hero in battle.Heroes)
            {
                if (!hero.TurnEnded)
                    return false;
            }
            return true;
        }

        /// <summary>
        /// Close the party turn if both heroes have ended theirs and no retreat call is waiting: the enemies act,
        /// and the next round begins.
        /// </summary>
        public static void TryFinishPartyTurn(BattleModel battle, RandomPCG rng)
        {
            if (battle.Phase != BattlePhase.Heroes || !AllHeroesEnded(battle) || battle.RetreatCalledBy != BattleSeats.None)
                return;
            // A turn ends only with no card in play (CanEndHeroTurn). A path that skipped that check stops here, before
            // the model changes, instead of starting a round that would drop the card from every pile.
            foreach (HeroState hero in battle.Heroes)
            {
                if (hero.HasActiveCard)
                    throw new InvalidOperationException("The party turn closed with a hero's card in play");
            }

            battle.Phase = BattlePhase.Enemies;
            ClearDeadline(battle);
            battle.Emit(new EnemyPhaseStartedEvent());
            foreach (Figure enemy in EnemyOrder(battle))
            {
                // An enemy felled earlier in the list is skipped. Enemies do not fell each other, but the check
                // costs nothing and keeps the walk honest.
                if (!enemy.Alive)
                    continue;
                EnemyTurn(battle, enemy);
                if (battle.IsEnded)
                    return;
            }
            BeginRound(battle, rng);
        }

        /// <summary>
        /// The living enemies in the order they act: lower initiative (<c>Enemies.csv</c>) first, then lower
        /// figure id, so older enemies act before newer ones.
        /// </summary>
        public static List<Figure> EnemyOrder(BattleModel battle)
        {
            List<Figure> order = new List<Figure>();
            foreach (Figure figure in battle.Figures)
            {
                if (!figure.IsHero && figure.Alive)
                    order.Add(figure);
            }
            order.Sort((a, b) =>
            {
                int initA = battle.Content.Enemies[a.Enemy].Init;
                int initB = battle.Content.Enemies[b.Enemy].Init;
                return initA != initB ? initA.CompareTo(initB) : a.Id.CompareTo(b.Id);
            });
            return order;
        }

        public static void End(BattleModel battle, BattleOutcome outcome)
        {
            GlobalConfig global = battle.Content.Global;
            // A battle that ends during a party turn did not finish that round.
            int roundsPlayed = battle.Phase == BattlePhase.Heroes ? battle.Round - 1 : battle.Round;
            battle.Phase = BattlePhase.Ended;
            battle.RetreatCalledBy = BattleSeats.None;
            ClearDeadline(battle);

            BattleResult result = new BattleResult
            {
                Outcome    = outcome,
                Rounds     = roundsPlayed,
                Kills      = battle.Kills,
                Island     = battle.Island,
            };

            if (outcome != BattleOutcome.Abandoned)
            {
                int score = battle.Score;
                result.Gold = battle.Gold;
                if (outcome == BattleOutcome.Wiped)
                {
                    score       = score * global.WipeKeepPercent / 100;
                    result.Gold = battle.Gold * global.WipeKeepPercent / 100;
                }
                else
                    score = ScoreKeptLeaving(battle);

                result.FinalScore = score;
                result.Tier       = battle.IslandInfo.TierFor(score);
                result.Renown = result.Tier == LegendTier.Legend ? global.RenownLegend
                              : result.Tier == LegendTier.Song ? global.RenownSong
                              : result.Tier == LegendTier.Footnote ? global.RenownFootnote
                              : global.RenownNoTier;
            }

            battle.Result = result;
            battle.Emit(new BattleEndedEvent { Outcome = outcome });
        }

        #endregion

        #region Hero turns

        /// <summary>
        /// Whether a hero can play a card from its hand now: it is acting, has no card in
        /// progress, and has played fewer than <see cref="GlobalConfig.CardsPerTurn"/> cards this turn.
        /// </summary>
        public static bool CanPlayCard(BattleModel battle, int seat, CardId card)
        {
            if (!battle.IsHeroActing(seat) || card == null)
                return false;
            HeroState hero = battle.Heroes[seat];
            if (hero.HasActiveCard || !hero.Hand.Contains(card))
                return false;
            return CardsLeft(battle, seat) > 0 && battle.Content.Cards.ContainsKey(card);
        }

        /// <summary>The cards a hero may still play this party turn.</summary>
        public static int CardsLeft(BattleModel battle, int seat)
            => Math.Max(0, battle.Content.Global.CardsPerTurn - battle.Heroes[seat].CardsPlayed);

        public static void PlayCard(BattleModel battle, int seat, CardId card, RandomPCG rng)
        {
            HeroState hero = battle.Heroes[seat];
            hero.CardsPlayed++;
            hero.Hand.Remove(card);
            hero.ActiveCard = card;
            battle.Emit(new CardPlayedEvent { Seat = seat, Card = card });
            ResolveUnpickedSteps(battle, seat, rng);
        }

        /// <summary>Whether a hero can end its part of the party turn: it is acting and has nothing half done.</summary>
        public static bool CanEndHeroTurn(BattleModel battle, int seat)
            => battle.IsHeroActing(seat) && !battle.Heroes[seat].HasActiveCard;

        /// <summary>End a hero's part of the party turn. The hand is kept.</summary>
        public static void EndHeroTurn(BattleModel battle, int seat, RandomPCG rng)
        {
            MarkTurnEnded(battle, seat);
            TryFinishPartyTurn(battle, rng);
        }

        static void MarkTurnEnded(BattleModel battle, int seat)
        {
            battle.Heroes[seat].TurnEnded = true;
            battle.Emit(new HeroTurnEndedEvent { Seat = seat });
        }

        /// <summary>Whether any hero the seat's player plays is still acting.</summary>
        public static bool IsPlayerActing(BattleModel battle, int seat)
        {
            if (!BattleSeats.IsValid(seat))
                return false;
            for (int played = 0; played < battle.Heroes.Count; played++)
            {
                if (battle.IsPlayedWith(seat, played) && battle.IsHeroActing(played))
                    return true;
            }
            return false;
        }

        /// <summary>
        /// Whether the seat's player can end the turn: a hero the player plays is still acting, and none of them
        /// has a card in play.
        /// </summary>
        public static bool CanEndPlayerTurn(BattleModel battle, int seat)
        {
            if (!BattleSeats.IsValid(seat))
                return false;
            bool anyActing = false;
            for (int played = 0; played < battle.Heroes.Count; played++)
            {
                if (!battle.IsPlayedWith(seat, played) || !battle.IsHeroActing(played))
                    continue;
                if (!CanEndHeroTurn(battle, played))
                    return false;
                anyActing = true;
            }
            return anyActing;
        }

        /// <summary>End the part of every hero the seat's player plays that is still acting.</summary>
        public static void EndPlayerTurn(BattleModel battle, int seat, RandomPCG rng)
        {
            for (int played = 0; played < battle.Heroes.Count; played++)
            {
                if (battle.IsPlayedWith(seat, played) && battle.IsHeroActing(played))
                    MarkTurnEnded(battle, played);
            }
            TryFinishPartyTurn(battle, rng);
        }

        /// <summary>
        /// The steps of a card as this hero plays them: the printed numbers plus the hero's Deeds and, for a hero
        /// with the Winds trait, the bonus of the wind the card names.
        /// </summary>
        public static List<ActionStep> EffectiveSteps(BattleModel battle, int seat, CardInfo card)
        {
            SharedGameConfig content = battle.Content;
            int attack = 0, range = 0, move = 0, heal = 0, push = 0, pushAlways = 0;
            if (seat < battle.Heroes.Count)
            {
                foreach (DeedId deedId in battle.Heroes[seat].Deeds)
                {
                    DeedInfo deed = content.Deeds[deedId];
                    attack += deed.AttackBonus;
                    range  += deed.RangeBonus;
                    move   += deed.MoveBonus;
                    heal   += deed.HealBonus;
                    push   += deed.PushBonus;
                }
            }
            if (content.Heroes[card.Hero].Trait == HeroTrait.Winds)
            {
                switch (card.Wind)
                {
                    case WindName.North: pushAlways += 1; break;
                    case WindName.East:  move += 1; break;
                    case WindName.South: attack += 1; break;
                    case WindName.West:  range += 1; heal += 1; break;
                }
            }

            List<ActionStep> steps = new List<ActionStep>();
            foreach (ActionStep step in card.Steps)
            {
                switch (step.Op)
                {
                    case StepOp.Move:
                        steps.Add(new ActionStep(StepOp.Move, step.Amount + move, jump: step.Jump));
                        break;
                    case StepOp.Attack:
                        steps.Add(new ActionStep(StepOp.Attack, step.Amount + attack,
                            range:   step.Range > 1 ? step.Range + range : step.Range,
                            targets: step.Targets,
                            area:    step.Area,
                            push:    (step.Push > 0 ? step.Push + push : 0) + pushAlways));
                        break;
                    case StepOp.Heal:
                        steps.Add(new ActionStep(StepOp.Heal, step.Amount + heal,
                            range: step.Range > 0 ? step.Range + range : 0));
                        break;
                    default:
                        steps.Add(step);
                        break;
                }
            }
            return steps;
        }

        /// <summary>The step a hero is resolving, or null when it has no card in play.</summary>
        public static ActionStep CurrentStep(BattleModel battle, int seat)
        {
            if (!battle.IsHeroActing(seat))
                return null;
            HeroState hero = battle.Heroes[seat];
            if (!hero.HasActiveCard)
                return null;
            List<ActionStep> steps = EffectiveSteps(battle, seat, battle.Content.Cards[hero.ActiveCard]);
            return hero.StepIndex < steps.Count ? steps[hero.StepIndex] : null;
        }

        /// <summary>The hexes a hero can move to with its current step.</summary>
        public static List<Hex> MoveDestinations(BattleModel battle, int seat)
        {
            ActionStep step = CurrentStep(battle, seat);
            if (step == null || step.Op != StepOp.Move)
                return new List<Hex>();
            return PathMap.Destinations(battle, battle.HeroFigure(seat), step.Amount, step.Jump);
        }

        /// <summary>The figures a hero's current attack or heal step can name, in figure order.</summary>
        public static List<Figure> StepTargets(BattleModel battle, int seat)
        {
            ActionStep step = CurrentStep(battle, seat);
            if (step == null || step.Op == StepOp.Move)
                return new List<Figure>();
            return TargetsOf(battle, seat, step);
        }

        /// <summary>The figures an attack or heal step of a hero reaches from where the hero stands, in figure order.</summary>
        static List<Figure> TargetsOf(BattleModel battle, int seat, ActionStep step)
            => TargetsFrom(battle, seat, step, battle.HeroFigure(seat).Pos);

        /// <summary>
        /// The figures an attack or heal step of a hero would reach if the hero stood on <paramref name="pos"/>, in
        /// figure order. An attack reaches the living enemies within its reach and in line of sight, less those the
        /// hero's current step has already hit, which are none when no card is in play. A heal reaches the hero itself
        /// and the other living heroes within its range and in line of sight, so a heal of range 0 reaches the hero
        /// alone.
        /// </summary>
        public static List<Figure> TargetsFrom(BattleModel battle, int seat, ActionStep step, Hex pos)
        {
            List<Figure> targets = new List<Figure>();
            Figure    hero  = battle.HeroFigure(seat);
            HeroState state = battle.Heroes[seat];
            foreach (Figure figure in battle.Figures)
            {
                if (!figure.Alive)
                    continue;
                if (step.Op == StepOp.Attack)
                {
                    if (figure.IsHero || state.StepTargets.Contains(figure.Id))
                        continue;
                    if (InReach(battle, pos, figure.Pos, step.Reach))
                        targets.Add(figure);
                }
                else if (figure.IsHero && (figure == hero || InReach(battle, pos, figure.Pos, step.Range)))
                    targets.Add(figure);
            }
            return targets;
        }

        public static bool InReach(BattleModel battle, Hex from, Hex to, int range)
            => Hex.Distance(from, to) <= range && battle.Map.HasLineOfSight(from, to);

        public static void Move(BattleModel battle, int seat, Hex destination, RandomPCG rng)
        {
            ActionStep step  = CurrentStep(battle, seat);
            Figure     hero  = battle.HeroFigure(seat);
            PathMap    paths = PathMap.Flood(battle, hero, step.Amount, step.Jump);
            paths.TryGetCost(destination, out int cost);
            List<Hex> path = paths.PathTo(destination);
            hero.Pos = destination;

            if (battle.Content.Heroes[battle.Seats[seat].Hero].Trait == HeroTrait.Momentum)
            {
                HeroState state = battle.Heroes[seat];
                state.Momentum = Math.Min(battle.Content.Global.MaxMomentum, state.Momentum + cost);
            }

            battle.Emit(new MovedEvent { FigureId = hero.Id, Path = path, Jump = step.Jump });
            NextStep(battle, seat, rng);
        }

        /// <summary>Resolve a hero's current attack or heal step against a figure <see cref="StepTargets"/> offers.</summary>
        public static void Target(BattleModel battle, int seat, Figure target, RandomPCG rng)
        {
            ActionStep step  = CurrentStep(battle, seat);
            Figure     hero  = battle.HeroFigure(seat);
            HeroState  state = battle.Heroes[seat];

            if (step.Op == StepOp.Heal)
            {
                int healed = Math.Min(step.Amount, target.MaxHp - target.Hp);
                target.Hp += healed;
                battle.Emit(new HealedEvent { HealerId = hero.Id, TargetId = target.Id, Amount = healed, HpAfter = target.Hp });
                NextStep(battle, seat, rng);
                return;
            }

            state.StepTargets.Add(target.Id);
            HeroAttack(battle, seat, hero, target, step);

            if (state.StepTargets.Count >= step.Targets || StepTargets(battle, seat).Count == 0)
                NextStep(battle, seat, rng);
        }

        static void HeroAttack(BattleModel battle, int seat, Figure hero, Figure target, ActionStep step)
        {
            HeroState state = battle.Heroes[seat];
            int damage = Math.Max(0, step.Amount + state.Momentum);
            state.Momentum = 0;

            Hex targetPos = target.Pos;
            target.Hp = Math.Max(0, target.Hp - damage);
            bool felled = target.Hp == 0;
            if (felled)
                target.Alive = false;
            battle.Emit(new AttackEvent
            {
                AttackerId = hero.Id, TargetId = target.Id, From = hero.Pos, To = targetPos,
                Damage = damage, HpAfter = target.Hp, Felled = felled,
            });

            if (felled)
            {
                ScoreKill(battle, target);
                int splash = 0;
                foreach (DeedId deedId in state.Deeds)
                    splash += battle.Content.Deeds[deedId].KillSplash;
                if (splash > 0)
                    Splash(battle, targetPos, splash);
            }
            else if (step.Push > 0)
                Push(battle, hero.Pos, target, step.Push);
        }

        static void ScoreKill(BattleModel battle, Figure enemy)
        {
            EnemyInfo info  = battle.Content.Enemies[enemy.Enemy];
            int       value = info.Score;
            battle.Kills++;
            battle.Score += value;
            battle.Gold  += info.Gold;
            battle.Emit(new ScoreChangedEvent { Score = battle.Score, Delta = value, FigureId = enemy.Id, Gold = info.Gold });
        }

        static void Splash(BattleModel battle, Hex center, int damage)
        {
            foreach (Figure figure in battle.Figures)
            {
                if (!figure.IsHero && figure.Alive && Hex.Distance(figure.Pos, center) == 1)
                    DamageEnemy(battle, figure, damage);
            }
        }

        /// <summary>
        /// Push a figure in a straight line away from a hex, one hex at a time. A push that meets a hex the
        /// figure cannot enter stops there, and the figure takes <see cref="GlobalConfig.CollisionDamage"/> for
        /// each hex it had left to travel. So does an enemy standing in the way.
        /// </summary>
        static void Push(BattleModel battle, Hex from, Figure target, int distance)
        {
            int       direction = PushDirection(from, target.Pos);
            List<Hex> path      = new List<Hex>();
            Figure    blocker   = null;
            while (path.Count < distance)
            {
                Hex next = target.Pos.Neighbor(direction);
                blocker = battle.FigureAt(next);
                if (!battle.Map.IsStandable(next) || blocker != null)
                    break;
                target.Pos = next;
                path.Add(next);
            }
            if (path.Count > 0)
                battle.Emit(new PushedEvent { FigureId = target.Id, Path = path });

            int damage = (distance - path.Count) * battle.Content.Global.CollisionDamage;
            if (damage <= 0)
                return;
            DamageEnemy(battle, target, damage);
            if (blocker != null && !blocker.IsHero)
                DamageEnemy(battle, blocker, damage);
        }

        /// <summary>
        /// The direction a push from one hex sends a figure on another: the one of the six that points most
        /// nearly along the line between the two, and the first of them in the fixed order when two are equally near.
        /// </summary>
        public static int PushDirection(Hex from, Hex target)
        {
            // The best direction has the largest dot product with the line. This is the dot product of the two
            // in cube coordinates, written out in axial ones.
            int q = target.Q - from.Q, r = target.R - from.R;
            int best    = 0;
            int bestDot = int.MinValue;
            for (int direction = 0; direction < 6; direction++)
            {
                Hex step = new Hex(0, 0).Neighbor(direction);
                int dot  = q * (2 * step.Q + step.R) + r * (step.Q + 2 * step.R);
                if (dot > bestDot)
                {
                    bestDot = dot;
                    best    = direction;
                }
            }
            return best;
        }

        /// <summary>Damage an enemy with no attacker's swing behind it: a kill splash, or a blocked push.</summary>
        static void DamageEnemy(BattleModel battle, Figure figure, int damage)
        {
            figure.Hp = Math.Max(0, figure.Hp - damage);
            bool felled = figure.Hp == 0;
            if (felled)
                figure.Alive = false;
            battle.Emit(new SplashEvent { TargetId = figure.Id, Damage = damage, HpAfter = figure.Hp, Felled = felled });
            if (felled)
                ScoreKill(battle, figure);
        }

        /// <summary>
        /// Leave a hero's current step, whether it was resolved or skipped, and resolve any steps after it that
        /// need no pick.
        /// </summary>
        public static void NextStep(BattleModel battle, int seat, RandomPCG rng)
        {
            HeroState hero = battle.Heroes[seat];
            hero.StepIndex++;
            hero.StepTargets.Clear();
            ResolveUnpickedSteps(battle, seat, rng);
        }

        /// <summary>
        /// Resolve the hero's steps from the current one on for as long as they need no pick (draw, shield, and
        /// an area attack, which hits every enemy it reaches). After the last step the card leaves play: to the discard pile, or, for an Exhaust card, out
        /// of the battle.
        /// </summary>
        static void ResolveUnpickedSteps(BattleModel battle, int seat, RandomPCG rng)
        {
            HeroState        hero  = battle.Heroes[seat];
            CardInfo         card  = battle.Content.Cards[hero.ActiveCard];
            List<ActionStep> steps = EffectiveSteps(battle, seat, card);
            while (hero.StepIndex < steps.Count && !steps[hero.StepIndex].IsPicked)
            {
                ActionStep step = steps[hero.StepIndex];
                battle.Emit(new AutoStepEvent { Seat = seat, Step = step });
                switch (step.Op)
                {
                    case StepOp.Draw:
                        DrawCards(battle, seat, step.Amount, rng);
                        break;
                    case StepOp.Attack:
                        // The only attack that needs no pick is an area attack.
                        foreach (Figure hit in TargetsOf(battle, seat, step))
                        {
                            // An earlier hit's splash may have felled this one already.
                            if (hit.Alive)
                                HeroAttack(battle, seat, battle.HeroFigure(seat), hit, step);
                        }
                        break;
                    case StepOp.Shield:
                        hero.Shield += step.Amount;
                        battle.Emit(new ShieldGainedEvent { FigureId = battle.HeroFigure(seat).Id, Amount = step.Amount, ShieldAfter = hero.Shield });
                        break;
                }
                // The step moves on once it has resolved, so the events it emitted show it as the one resolving.
                hero.StepIndex++;
            }
            if (hero.StepIndex < steps.Count)
                return;
            FinishCard(battle, seat, card);
        }

        /// <summary>
        /// Take a hero's card out of play and reset its steps, so the next card starts from its first step. The card
        /// goes to the discard pile, or, for an Exhaust card, out of the battle.
        /// </summary>
        static void FinishCard(BattleModel battle, int seat, CardInfo card)
        {
            HeroState hero = battle.Heroes[seat];
            hero.ActiveCard = null;
            hero.StepIndex  = 0;
            hero.StepTargets.Clear();
            (card.Exhaust ? hero.Exhausted : hero.Discard).Add(card.Id);
        }

        #endregion

        #region Enemy turns

        /// <summary>
        /// An enemy's whole turn. It attacks the hero it can get in reach of most cheaply, preferring the weaker
        /// hero on a tie, and otherwise closes in. An enemy that skirmishes instead attacks from as far away as it
        /// can. There is no randomness, so the party can plan around it.
        /// </summary>
        static void EnemyTurn(BattleModel battle, Figure enemy)
        {
            EnemyInfo info = battle.Content.Enemies[enemy.Enemy];
            battle.Emit(new TurnStartedEvent { FigureId = enemy.Id });

            PathMap paths = PathMap.Flood(battle, enemy, int.MaxValue, jump: false);

            Figure bestHero = null;
            Hex    bestHex  = enemy.Pos;
            int    bestCost = int.MaxValue;
            // For a skirmisher: the attack hex within its move that keeps the heroes farthest away.
            Figure farHero  = null;
            Hex    farHex   = enemy.Pos;
            int    farAway  = -1;
            foreach (Hex hex in paths.Reached)
            {
                if (!PathMap.CanStop(battle, enemy, hex))
                    continue;
                paths.TryGetCost(hex, out int cost);
                // A skirmisher's hex counts only if it is within its move and farther away than the best so far.
                int  away    = info.Skirmish && cost <= info.Move ? NearestHeroDistance(battle, hex) : -1;
                bool farther = away > farAway;
                for (int seat = 0; seat < battle.Heroes.Count; seat++)
                {
                    Figure hero = battle.HeroFigure(seat);
                    if (!hero.Alive || !InReach(battle, hex, hero.Pos, info.Range))
                        continue;
                    if (cost < bestCost || (cost == bestCost && hero.Hp < bestHero.Hp))
                    {
                        bestCost = cost;
                        bestHero = hero;
                        bestHex  = hex;
                    }
                    // From the same hex, the weaker of the heroes in reach.
                    if (farther && (farAway != away || hero.Hp < farHero.Hp))
                    {
                        farAway = away;
                        farHero = hero;
                        farHex  = hex;
                    }
                }
            }
            if (farHero != null)
            {
                bestHero = farHero;
                bestHex  = farHex;
            }

            Hex destination = enemy.Pos;
            if (bestHero != null)
            {
                // Walk towards the attack hex as far as the move allows, stopping only where it can stand.
                foreach (Hex hex in paths.PathTo(bestHex))
                {
                    paths.TryGetCost(hex, out int cost);
                    if (cost > info.Move)
                        break;
                    if (PathMap.CanStop(battle, enemy, hex))
                        destination = hex;
                }
            }

            if (destination != enemy.Pos)
            {
                List<Hex> path = paths.PathTo(destination);
                enemy.Pos = destination;
                battle.Emit(new MovedEvent { FigureId = enemy.Id, Path = path, Jump = false });
            }

            if (info.Cleave)
            {
                for (int seat = 0; seat < battle.Heroes.Count && !battle.IsEnded; seat++)
                {
                    Figure hero = battle.HeroFigure(seat);
                    if (hero.Alive && InReach(battle, enemy.Pos, hero.Pos, info.Range))
                        EnemyAttack(battle, enemy, hero);
                }
            }
            else if (bestHero != null && InReach(battle, enemy.Pos, bestHero.Pos, info.Range))
                EnemyAttack(battle, enemy, bestHero);

            // A wipe ends the battle in the middle of the turn.
            if (!battle.IsEnded)
                battle.Emit(new TurnEndedEvent { FigureId = enemy.Id });
        }

        static int NearestHeroDistance(BattleModel battle, Hex from)
        {
            int nearest = int.MaxValue;
            for (int seat = 0; seat < battle.Heroes.Count; seat++)
            {
                Figure hero = battle.HeroFigure(seat);
                if (hero.Alive)
                    nearest = Math.Min(nearest, Hex.Distance(from, hero.Pos));
            }
            return nearest;
        }

        /// <summary>The most <see cref="EnemyInfo.Rally"/> among the other living enemies next to an enemy.</summary>
        public static int RallyFor(BattleModel battle, Figure enemy)
        {
            int rally = 0;
            foreach (Figure figure in battle.Figures)
            {
                if (figure != enemy && !figure.IsHero && figure.Alive && Hex.Distance(figure.Pos, enemy.Pos) == 1)
                    rally = Math.Max(rally, battle.Content.Enemies[figure.Enemy].Rally);
            }
            return rally;
        }

        static void EnemyAttack(BattleModel battle, Figure enemy, Figure hero)
        {
            int armor = 0;
            foreach (DeedId deedId in battle.Heroes[hero.Seat].Deeds)
                armor += battle.Content.Deeds[deedId].Armor;
            int       damage = Math.Max(0, enemy.Attack + RallyFor(battle, enemy) - armor);
            HeroState guard  = battle.Heroes[hero.Seat];
            int       blocked = Math.Min(guard.Shield, damage);
            guard.Shield -= blocked;
            damage       -= blocked;
            hero.Hp = Math.Max(0, hero.Hp - damage);
            bool felled = hero.Hp == 0;
            // The hero is down until the next round, and the party pays for it in score.
            if (felled)
            {
                hero.Alive = false;
                guard.Downs++;
                guard.Momentum = 0;
            }
            battle.Emit(new AttackEvent
            {
                AttackerId = enemy.Id, TargetId = hero.Id, From = enemy.Pos, To = hero.Pos,
                Damage = damage, Blocked = blocked, HpAfter = hero.Hp, Felled = felled,
            });
            if (!felled)
                return;

            int loss = battle.Score * battle.Content.Global.DownLossPercent / 100;
            if (loss > 0)
            {
                battle.Score -= loss;
                battle.Emit(new ScoreChangedEvent { Score = battle.Score, Delta = -loss, FigureId = hero.Id });
            }

            foreach (Figure figure in battle.Figures)
            {
                if (figure.IsHero && figure.Alive)
                    return;
            }
            End(battle, BattleOutcome.Wiped);
        }

        #endregion
    }
}
