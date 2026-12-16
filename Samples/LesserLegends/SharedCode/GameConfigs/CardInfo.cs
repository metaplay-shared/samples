using Metaplay.Core.Config;
using Metaplay.Core.Model;
using System;
using System.Collections.Generic;

namespace Game.Logic
{
    /// <summary>
    /// The closed vocabulary of things one step of a card can do. Adding a card is a config change; adding an op
    /// is an engine change. Move, attack and heal wait for the player to pick a hex or a figure. The others act
    /// on the hero playing the card and resolve at once, and so does an attack that hits every adjacent enemy.
    /// </summary>
    [MetaSerializable]
    public enum StepOp
    {
        Move   = 0,
        Attack = 1,
        Heal   = 2,
        /// <summary>Draw cards from the draw pile, up to the hand limit.</summary>
        Draw   = 3,
        /// <summary>Gain shield, which absorbs damage from enemy attacks until the hero's next turn starts.</summary>
        Shield = 5,
    }

    /// <summary>The four winds Evadne's cards invoke. Each adds a different bonus to the card that names it.</summary>
    [MetaSerializable]
    public enum WindName
    {
        None  = 0,
        North = 1,
        East  = 2,
        South = 3,
        West  = 4,
    }

    /// <summary>
    /// One step of a card action. A card is an ordered list of these, resolved one at a time. Most wait for a
    /// pick from the player. The step vocabulary is closed (<see cref="StepOp"/>), so a new card is a config
    /// row and never a code change.
    /// </summary>
    [MetaSerializable]
    public class ActionStep
    {
        [MetaMember(1)] public StepOp Op      { get; private set; }
        /// <summary>Move points, attack strength or healing amount.</summary>
        [MetaMember(2)] public int    Amount  { get; private set; }
        /// <summary>Attack or heal range in hexes. A heal with range 0 reaches only the hero itself.</summary>
        [MetaMember(3)] public int    Range   { get; private set; }
        /// <summary>How many separate targets an attack may name.</summary>
        [MetaMember(4)] public int    Targets { get; private set; }
        /// <summary>An attack that hits every adjacent enemy with no pick.</summary>
        [MetaMember(5)] public bool   Area    { get; private set; }
        /// <summary>Hexes a damaged target is pushed away from the attacker.</summary>
        [MetaMember(6)] public int    Push    { get; private set; }
        /// <summary>A move that ignores obstacles, enemies and difficult terrain on the way.</summary>
        [MetaMember(7)] public bool   Jump    { get; private set; }

        /// <summary>How far away a target may stand: 1 for an area attack, otherwise <see cref="Range"/>. Computed, not serialized.</summary>
        public int Reach => Area ? 1 : Range;

        /// <summary>Whether the step needs the player to pick a hex or a figure. The others resolve as soon as they come up.</summary>
        public bool IsPicked => Op == StepOp.Move || Op == StepOp.Heal || (Op == StepOp.Attack && !Area);

        ActionStep() { }

        public ActionStep(StepOp op, int amount, int range = 1, int targets = 1, bool area = false, int push = 0, bool jump = false)
        {
            Op      = op;
            Amount  = amount;
            Range   = range;
            Targets = targets;
            Area    = area;
            Push    = push;
            Jump    = jump;
        }

        /// <summary>
        /// Parse the sheet notation for a card's action: steps separated by <c>;</c>, each an op, an amount and
        /// optional modifiers. For example <c>move 4; attack 2 range 3 targets 2 push 1</c>.
        /// </summary>
        public static bool TryParseList(string text, out List<ActionStep> steps, out string error)
        {
            steps = new List<ActionStep>();
            error = null;
            if (string.IsNullOrWhiteSpace(text))
            {
                error = "the action is empty";
                return false;
            }

            foreach (string rawStep in text.Split(';'))
            {
                string[] words = rawStep.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (words.Length < 2)
                {
                    error = $"step '{rawStep.Trim()}' needs an op and an amount";
                    return false;
                }

                StepOp op;
                switch (words[0])
                {
                    case "move":   op = StepOp.Move;   break;
                    case "attack": op = StepOp.Attack; break;
                    case "heal":   op = StepOp.Heal;   break;
                    case "draw":   op = StepOp.Draw;   break;
                    case "shield": op = StepOp.Shield; break;
                    default:
                        error = $"unknown op '{words[0]}' (expected move, attack, heal, draw or shield)";
                        return false;
                }

                if (!int.TryParse(words[1], out int amount) || amount < 1)
                {
                    error = $"amount '{words[1]}' is not a positive whole number";
                    return false;
                }

                int  range   = 1;
                int  targets = 1;
                int  push    = 0;
                bool area    = false;
                bool jump    = false;
                for (int ndx = 2; ndx < words.Length; ndx++)
                {
                    string word = words[ndx];
                    if (word == "jump" && op == StepOp.Move)
                        jump = true;
                    else if (word == "area" && op == StepOp.Attack)
                        area = true;
                    else if ((word == "range" || word == "targets" || word == "push") && (op == StepOp.Attack || op == StepOp.Heal))
                    {
                        if (ndx + 1 >= words.Length || !int.TryParse(words[ndx + 1], out int value) || value < 0)
                        {
                            error = $"'{word}' needs a whole number after it";
                            return false;
                        }
                        if ((word == "range" || word == "targets") && op == StepOp.Attack && value < 1)
                        {
                            error = $"'{word}' on an attack step must be at least 1";
                            return false;
                        }
                        if (word == "range")
                            range = value;
                        else if (word == "targets" && op == StepOp.Attack)
                            targets = value;
                        else if (word == "push" && op == StepOp.Attack)
                            push = value;
                        else
                        {
                            error = $"'{word}' does not apply to {StepName(op)}";
                            return false;
                        }
                        ndx++;
                    }
                    else
                    {
                        error = $"'{word}' does not apply to {StepName(op)}";
                        return false;
                    }
                }

                steps.Add(new ActionStep(op, amount, range, targets, area, push, jump));
            }

            return true;
        }

        static string StepName(StepOp op)
        {
            string name = op.ToString().ToLowerInvariant();
            return "aeiou".IndexOf(name[0]) >= 0 ? $"an {name} step" : $"a {name} step";
        }
    }

    /// <summary>
    /// One version of an ability card. Playing it resolves its <see cref="Steps"/> in order. A base card has no <see cref="Base"/>. An upgrade names the base card it
    /// belongs to and the version it replaces (<see cref="Requires"/>), which is how a card forks: two upgrades
    /// that require the same version are alternatives.
    /// </summary>
    [MetaSerializable]
    public class CardInfo : IGameConfigData<CardId>
    {
        [MetaMember(1)]  public CardId           Id           { get; private set; }
        [MetaMember(2)]  public HeroId           Hero         { get; private set; }
        [MetaMember(3)]  public string           Name         { get; private set; }
        [MetaMember(4)]  public WindName         Wind         { get; private set; }
        /// <summary>Hero level at which a base card joins the pool. Upgrades use <see cref="RequiredLevel"/>.</summary>
        [MetaMember(6)]  public int              UnlockLevel  { get; private set; }
        /// <summary>The base card this row upgrades, or null for a base card.</summary>
        [MetaMember(12)] public CardId           Base         { get; private set; }
        /// <summary>The version this upgrade replaces: the base card or an earlier upgrade.</summary>
        [MetaMember(13)] public CardId           Requires     { get; private set; }
        /// <summary>1 to 3 for an upgrade, 0 for a base card.</summary>
        [MetaMember(14)] public int              Tier         { get; private set; }
        /// <summary>Gold an upgrade costs.</summary>
        [MetaMember(15)] public int              GoldCost     { get; private set; }
        /// <summary>Hero level an upgrade needs.</summary>
        [MetaMember(16)] public int              RequiredLevel { get; private set; }
        /// <summary>The play style an upgrade leans towards, shown as a tag.</summary>
        [MetaMember(17)] public string           Archetype    { get; private set; }
        /// <summary>What the card does, one step at a time.</summary>
        [MetaMember(19)] public List<ActionStep> Steps        { get; private set; }
        /// <summary>Playing the card removes it for the rest of the battle.</summary>
        [MetaMember(20)] public bool             Exhaust      { get; private set; }
        /// <summary>Upgrade points an upgrade costs. A hero earns them by leveling.</summary>
        [MetaMember(23)] public int              PointCost    { get; private set; }

        public CardId ConfigKey => Id;

        public bool   IsUpgrade => Base != null;
        /// <summary>The base card of this version: itself for a base card.</summary>
        public CardId BaseId    => Base ?? Id;

        public CardInfo() { }

        public CardInfo(CardId id, HeroId hero, string name, WindName wind, int unlockLevel, List<ActionStep> steps, bool exhaust,
                        CardId baseCard, CardId requires, int tier, int goldCost, int pointCost, int requiredLevel, string archetype)
        {
            Id            = id;
            Hero          = hero;
            Name          = name;
            Wind          = wind;
            UnlockLevel   = unlockLevel;
            Steps         = steps;
            Exhaust       = exhaust;
            Base          = baseCard;
            Requires      = requires;
            Tier          = tier;
            GoldCost      = goldCost;
            PointCost     = pointCost;
            RequiredLevel = requiredLevel;
            Archetype     = archetype;
        }
    }

    /// <summary>
    /// The sheet shape of a card. The <c>Steps</c> column is written in the step notation and parsed here, so a
    /// typo in a card fails the config build with the card named.
    /// </summary>
    public class CardSourceItem : IGameConfigSourceItem<CardId, CardInfo>
    {
        public CardId   Id;
        public HeroId   Hero;
        public string   Name;
        public WindName Wind;
        public int      UnlockLevel;
        public string   Steps;
        public bool     Exhaust;
        public CardId   Base;
        public CardId   Requires;
        public int      Tier;
        public int      Gold;
        public int      Points;
        public int      RequiredLevel;
        public string   Archetype;

        public CardId ConfigKey => Id;

        public CardInfo ToConfigData(GameConfigBuildLog buildLog)
        {
            if (!ActionStep.TryParseList(Steps, out List<ActionStep> steps, out string error))
                buildLog.Error($"Cards '{Id}': Steps '{Steps}' does not parse: {error}");
            return new CardInfo(Id, Hero, Name, Wind, UnlockLevel, steps, Exhaust, Base, Requires, Tier, Gold, Points, RequiredLevel, Archetype);
        }
    }
}
