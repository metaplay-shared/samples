using Game.Logic;
using Metaplay.Core;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Game.Server.Battle
{
    /// <summary>How a result delivery attempt ended (<see cref="ResultDelivery.EndAttempt"/>).</summary>
    public enum DeliveryOutcome
    {
        /// <summary>Every human seat has recorded the result.</summary>
        Delivered,
        /// <summary>Some seat has not, and the attempts are used up: the battle gives up.</summary>
        GaveUp,
        /// <summary>Some seat has not: the result is offered again at <see cref="ResultDelivery.RetryAt"/>.</summary>
        Retry,
    }

    /// <summary>
    /// One account the result is offered to: every seat its player holds, the first of them (<paramref name="Roster"/>),
    /// whose hero leads the result, the heroes of the other seats, and the player's partner.
    /// </summary>
    public sealed record ResultRecipient(List<int> Seats, BattleSeat Roster, List<HeroId> OtherHeroes, BattleSeat Partner);

    /// <summary>
    /// Delivering a finished battle's result to the players' accounts: who gets one, how many attempts are made, and when
    /// the next one is. The battle keeps a wakelock for the whole of it (<see cref="WakelockDuration"/>), so the result
    /// reaches the accounts even if both players close the game on the results screen. Times are passed in, so the unit
    /// tests run it without an actor (ResultDeliveryTests).
    /// </summary>
    public sealed class ResultDelivery
    {
        /// <summary>Whether delivery has started. It starts once, when the battle ends.</summary>
        bool _started;

        /// <summary>How many attempts have been made.</summary>
        public int Attempts { get; private set; }

        /// <summary>When the next attempt is due, or null when none is.</summary>
        public MetaTime? RetryAt { get; private set; }

        /// <summary>How long the battle is kept alive for delivery: every attempt's interval, and one more.</summary>
        public static TimeSpan WakelockDuration(TimeSpan retryInterval, int maxAttempts) => retryInterval * (maxAttempts + 1);

        /// <summary>Start delivery. Returns false if it has already started.</summary>
        public bool TryStart()
        {
            if (_started)
                return false;
            _started = true;
            return true;
        }

        /// <summary>An attempt begins: it is counted, and no retry is due while it runs.</summary>
        public void BeginAttempt()
        {
            Attempts++;
            RetryAt = null;
        }

        /// <summary>
        /// The attempt has offered the result to every account still owed one. <paramref name="allAcked"/> is whether every
        /// human seat has now recorded it. Otherwise the next attempt is due <paramref name="retryInterval"/> from
        /// <paramref name="now"/>, unless <paramref name="maxAttempts"/> have been made.
        /// </summary>
        public DeliveryOutcome EndAttempt(bool allAcked, MetaTime now, int maxAttempts, TimeSpan retryInterval)
        {
            if (allAcked)
                return DeliveryOutcome.Delivered;
            if (Attempts >= maxAttempts)
                return DeliveryOutcome.GaveUp;
            RetryAt = now + MetaDuration.FromTimeSpan(retryInterval);
            return DeliveryOutcome.Retry;
        }

        /// <summary>
        /// The accounts still owed the result: one per player, however many seats they hold, as in a solo battle. A player's
        /// first seat's hero leads the result, which names the heroes of the others. The partner is the first seat the player
        /// does not hold, if there is one. A seat that has recorded the result, or is not a person's, gets none.
        /// </summary>
        public static List<ResultRecipient> Recipients(BattleModel model)
        {
            List<ResultRecipient> recipients = new List<ResultRecipient>();
            for (int seat = 0; seat < BattleSeats.Count; seat++)
            {
                BattleSeat roster = model.Seats[seat];
                if (roster.Kind != SeatKind.Human || model.ResultAcked[seat])
                    continue;
                List<int> held = model.SeatsOfPlayer(roster.PlayerId);
                if (held[0] != seat)
                    continue;
                List<HeroId> otherHeroes = held.Skip(1).Select(s => model.Seats[s].Hero).ToList();
                BattleSeat partner = model.Seats.FirstOrDefault(s => s.PlayerId != roster.PlayerId || s.Kind != SeatKind.Human);
                recipients.Add(new ResultRecipient(held, roster, otherHeroes, partner));
            }
            return recipients;
        }
    }
}
