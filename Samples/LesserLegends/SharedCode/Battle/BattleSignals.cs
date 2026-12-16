using Metaplay.Core;
using Metaplay.Core.Message;
using Metaplay.Core.Model;
using System;

namespace Game.Logic
{
    /// <summary>
    /// What a signal says. A ping's kind follows from what stands on its hex (<see cref="BattleSignals.PingKindAt"/>).
    /// See <c>docs/design/pings-and-signals.md</c>.
    /// </summary>
    [MetaSerializable]
    public enum BattleSignalKind
    {
        /// <summary>The hex the player's mouse rests on, or none once it has left the board.</summary>
        Pointer = 0,
        /// <summary>A ping on a hex with nobody on it.</summary>
        Here    = 1,
        /// <summary>A ping on an enemy.</summary>
        Attack  = 2,
        /// <summary>A ping on a hero.</summary>
        Help    = 3,
        /// <summary>
        /// The card the player has raised in the hand, with the pointer resting on it or a tap, or none once it is lowered.
        /// It carries a card and no hex.
        /// </summary>
        Card    = 4,
    }

    /// <summary>
    /// Signals between the players of a battle. They are relayed by the host outside the battle's model: the rules never
    /// read them, and nothing about them is kept.
    /// </summary>
    public static class BattleSignals
    {
        /// <summary>The kind of a ping on <paramref name="hex"/>, from what stands on it in <paramref name="battle"/>.</summary>
        public static BattleSignalKind PingKindAt(BattleModel battle, Hex hex)
        {
            Figure figure = battle.FigureAt(hex);
            if (figure == null)
                return BattleSignalKind.Here;
            return figure.IsHero ? BattleSignalKind.Help : BattleSignalKind.Attack;
        }

        /// <summary>
        /// What a seat played by the computer signals before it sends <paramref name="intent"/>, as a person would: the hex
        /// the intent picks, to point at, and the ping that announces it. Null for an intent that picks no hex, such as
        /// playing a card or ending the turn.
        /// </summary>
        public static (Hex Hex, BattleSignalKind Ping)? Announce(BattleModel battle, BattleIntent intent)
        {
            switch (intent)
            {
                case MoveIntent move:
                    return (move.Destination, BattleSignalKind.Here);
                case TargetIntent target when battle.FigureById(target.FigureId) is Figure figure:
                    return (figure.Pos, PingKindAt(battle, figure.Pos));
                default:
                    return null;
            }
        }

        /// <summary>
        /// The card a seat played by the computer raises before it sends <paramref name="intent"/>, as a person would: the
        /// card the intent plays. Null for any other intent, which lowers it.
        /// </summary>
        public static CardId AnnounceCard(BattleIntent intent)
            => intent is PlayCardIntent play ? play.Card : null;

        /// <summary>
        /// Whether a signal may be relayed in the battle as it stands: the battle is past its muster and not over, the
        /// kind is known, and its hex is on the island's map. Only a pointer may come without a hex, to clear it, and a
        /// raised card comes without one. Who sends it is the host's to check.
        /// </summary>
        public static bool Check(BattleModel battle, BattleSignalKind kind, Hex? hex)
        {
            if (!TakesSignals(battle) || !Enum.IsDefined(typeof(BattleSignalKind), kind))
                return false;
            if (kind == BattleSignalKind.Card)
                return !hex.HasValue;
            if (!hex.HasValue)
                return kind == BattleSignalKind.Pointer;
            return battle.Map.TerrainAt(hex.Value) != Terrain.Void;
        }

        /// <summary>
        /// Whether <paramref name="seat"/> may show <paramref name="card"/> raised: the battle takes signals, and the card
        /// is in the seat's hand. Null, lowering the card, always may.
        /// </summary>
        public static bool CheckCard(BattleModel battle, int seat, CardId card)
            => TakesSignals(battle) && (card == null || battle.Heroes[seat].Hand.Contains(card));

        /// <summary>Whether a signal from <see cref="BattleSignalBase.Seat"/> may be relayed in the battle as it stands.</summary>
        public static bool Check(BattleModel battle, BattleSignalBase signal)
            => Check(battle, signal.Kind, signal.Hex)
            && (signal.Kind == BattleSignalKind.Card ? CheckCard(battle, signal.Seat, signal.Card) : signal.Card == null);

        /// <summary>Whether the battle takes signals: it is past its muster, on its island's map, and not over.</summary>
        public static bool TakesSignals(BattleModel battle)
            => battle.Phase != BattlePhase.Muster && !battle.IsEnded && battle.Map != null;
    }

    /// <summary>
    /// A signal's content: the seat it is from, what it says, and the hex it is on or, for a raised card, the card. Its
    /// members take their own tags, apart from the default range that the messages derived from it use.
    /// </summary>
    [MetaImplicitMembersRange(100, 110)]
    public abstract class BattleSignalBase : MetaMessage
    {
        public int              Seat { get; private set; }
        public BattleSignalKind Kind { get; private set; }
        /// <summary>The hex signalled, or null for a pointer that has left the board.</summary>
        public Hex?             Hex  { get; private set; }
        /// <summary>The card raised, for <see cref="BattleSignalKind.Card"/>, or null once it is lowered.</summary>
        public CardId           Card { get; private set; }

        protected BattleSignalBase() { }

        protected BattleSignalBase(int seat, BattleSignalKind kind, Hex? hex, CardId card)
        {
            Seat = seat;
            Kind = kind;
            Hex  = hex;
            Card = card;
        }
    }

    /// <summary>
    /// A signal from one of the sender's seats, sent on the battle's entity channel. The host relays it to the other
    /// players as <see cref="BattleSignalNotice"/>. Nothing comes back to the sender.
    /// </summary>
    [MetaMessage(MessageCodes.BattleSignalMessage, MessageDirection.ClientToServer), MessageRoutingRuleEntityChannel]
    public class BattleSignalMessage : BattleSignalBase
    {
        BattleSignalMessage() { }
        public BattleSignalMessage(int seat, BattleSignalKind kind, Hex? hex) : base(seat, kind, hex, card: null) { }
        /// <summary>The card the seat's player has raised in the hand, or null once it is lowered.</summary>
        public BattleSignalMessage(int seat, CardId card) : base(seat, BattleSignalKind.Card, hex: null, card) { }
    }

    /// <summary>
    /// Another seat's signal: a player's, relayed by the host, or the sidekick's, which the host sends for it.
    /// <see cref="BattleSignalBase.Seat"/> is the seat it came from.
    /// </summary>
    [MetaMessage(MessageCodes.BattleSignalNotice, MessageDirection.ServerToClient)]
    public class BattleSignalNotice : BattleSignalBase
    {
        BattleSignalNotice() { }
        public BattleSignalNotice(int seat, BattleSignalKind kind, Hex? hex) : base(seat, kind, hex, card: null) { }
        /// <summary>The card the seat has raised, or null once it is lowered.</summary>
        public BattleSignalNotice(int seat, CardId card) : base(seat, BattleSignalKind.Card, hex: null, card) { }
        /// <summary>A player's signal, relayed to the other players as it came.</summary>
        public BattleSignalNotice(BattleSignalMessage relayed) : base(relayed.Seat, relayed.Kind, relayed.Hex, relayed.Card) { }
    }
}
