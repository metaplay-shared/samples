using Game.Logic;
using System.Collections.Generic;

namespace Game.Server.Battle
{
    /// <summary>
    /// The signals the host keeps for each seat because they last: the hex its pointer is on and the card it has raised.
    /// The host shows them to a player who joins and owns their end: a person's go when they disconnect or when the other
    /// seat goes to the sidekick, which leaves nobody to see them and the person's client sends nothing more; the
    /// sidekick's go when the seat's player takes it back; a raised card goes when it leaves the hand; and all of them go
    /// when the battle ends.
    /// Each change returns the notice that tells the players, or null when nothing changed. See
    /// <c>docs/design/pings-and-signals.md</c>.
    /// </summary>
    public sealed class HeldSignals
    {
        /// <summary>One lasting signal of each seat, and whether the sidekick put it there.</summary>
        sealed class Held<T>
        {
            public readonly T[]    Values     = new T[BattleSeats.Count];
            public readonly bool[] BySidekick = new bool[BattleSeats.Count];
        }

        readonly Held<Hex?>   _pointers = new Held<Hex?>();
        readonly Held<CardId> _cards    = new Held<CardId>();

        /// <summary>
        /// Keep a pointer or a raised card a player sent. The host relays the player's signal itself, so this returns
        /// nothing. Other kinds are not kept.
        /// </summary>
        public void FromPlayer(BattleSignalBase signal)
        {
            if (signal.Kind == BattleSignalKind.Pointer)
                Keep(_pointers, signal.Seat, signal.Hex, bySidekick: false);
            else if (signal.Kind == BattleSignalKind.Card)
                Keep(_cards, signal.Seat, signal.Card, bySidekick: false);
        }

        /// <summary>Point the sidekick's pointer for a seat at a hex, or take it away with null.</summary>
        public BattleSignalNotice SidekickPointer(int seat, Hex? hex)
            => Keep(_pointers, seat, hex, bySidekick: hex.HasValue) ? new BattleSignalNotice(seat, BattleSignalKind.Pointer, hex) : null;

        /// <summary>Raise the sidekick's card for a seat, or lower it with null.</summary>
        public BattleSignalNotice SidekickCard(int seat, CardId card)
            => Keep(_cards, seat, card, bySidekick: card != null) ? new BattleSignalNotice(seat, card) : null;

        /// <summary>
        /// Take away the signals nobody is behind any more: every one once the battle has ended, a disconnected person's,
        /// the sidekick's on a seat its player has taken back, and a raised card that is no longer in the hand.
        /// </summary>
        public List<BattleSignalNotice> ClearStale(BattleModel battle)
        {
            List<BattleSignalNotice> notices = new List<BattleSignalNotice>();
            for (int seat = 0; seat < BattleSeats.Count && seat < battle.Seats.Count; seat++)
            {
                BattleSeat battleSeat = battle.Seats[seat];
                bool       nobodyToSee = battle.Seats[BattleSeats.Other(seat)].IsBotDriven;
                // Whether nobody is behind what the seat's player, or the sidekick, put there, or nobody is left to see it.
                bool Stale<T>(Held<T> held) => battle.IsEnded
                    || (!battleSeat.IsBotDriven && (!battleSeat.IsConnected || nobodyToSee || held.BySidekick[seat]));
                if (Stale(_pointers))
                    Add(notices, Clear(_pointers, seat) ? new BattleSignalNotice(seat, BattleSignalKind.Pointer, null) : null);
                CardId card = _cards.Values[seat];
                if (Stale(_cards) || (card != null && (seat >= battle.Heroes.Count || !battle.Heroes[seat].Hand.Contains(card))))
                    Add(notices, Clear(_cards, seat) ? new BattleSignalNotice(seat, card: null) : null);
            }
            return notices;
        }

        /// <summary>The notices that show a player who joins the signals held now.</summary>
        public List<BattleSignalNotice> Current()
        {
            List<BattleSignalNotice> notices = new List<BattleSignalNotice>();
            for (int seat = 0; seat < BattleSeats.Count; seat++)
            {
                if (_pointers.Values[seat] is Hex hex)
                    notices.Add(new BattleSignalNotice(seat, BattleSignalKind.Pointer, hex));
                if (_cards.Values[seat] is CardId card)
                    notices.Add(new BattleSignalNotice(seat, card));
            }
            return notices;
        }

        /// <summary>Keep a seat's signal and who put it there. Returns whether the signal changed.</summary>
        static bool Keep<T>(Held<T> held, int seat, T value, bool bySidekick)
        {
            held.BySidekick[seat] = bySidekick;
            if (EqualityComparer<T>.Default.Equals(held.Values[seat], value))
                return false;
            held.Values[seat] = value;
            return true;
        }

        static bool Clear<T>(Held<T> held, int seat) => Keep(held, seat, default, bySidekick: false);

        static void Add(List<BattleSignalNotice> notices, BattleSignalNotice notice)
        {
            if (notice != null)
                notices.Add(notice);
        }
    }
}
