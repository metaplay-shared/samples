using Game.Logic;
using System;

namespace Game.Server.Battle
{
    /// <summary>
    /// How many signals each seat of a battle may send: a burst, then a steady rate. Pings, the pointer and the raised
    /// card have budgets of their own, so moving the mouse never uses up the pings. A signal over budget is dropped. See
    /// <c>docs/design/pings-and-signals.md</c>.
    /// <para>
    /// The SDK's <c>PeriodThrottle</c> does not fit: it allows a count per fixed window, so it lets twice the count
    /// through across a window's edge, and it takes a lock the actor does not need.
    /// </para>
    /// </summary>
    public sealed class SignalBudget
    {
        /// <summary>A budget's size and how fast it fills again.</summary>
        public readonly record struct Rate(double Burst, double PerSecond);

        /// <summary>A few pings in a row, then one a second.</summary>
        public static readonly Rate Pings = new Rate(Burst: 5, PerSecond: 1);

        /// <summary>
        /// The client sends the pointer at most five times a second. The budget leaves room for a client whose sends
        /// bunch up after a slow frame.
        /// </summary>
        public static readonly Rate Pointer = new Rate(Burst: 10, PerSecond: 8);

        /// <summary>The raised card is paced as the pointer is: the client sends it at most five times a second.</summary>
        public static readonly Rate Card = Pointer;

        readonly Bucket[] _pings   = NewBuckets(Pings);
        readonly Bucket[] _pointer = NewBuckets(Pointer);
        readonly Bucket[] _card    = NewBuckets(Card);

        /// <summary>
        /// Take one signal of <paramref name="kind"/> from the seat's budget at <paramref name="now"/>. Returns false, and
        /// takes nothing, when the budget is spent.
        /// </summary>
        public bool TrySpend(int seat, BattleSignalKind kind, DateTime now)
        {
            if (seat < 0 || seat >= BattleSeats.Count)
                return false;
            Bucket[] buckets = kind switch
            {
                BattleSignalKind.Pointer => _pointer,
                BattleSignalKind.Card    => _card,
                _                        => _pings,
            };
            return buckets[seat].TrySpend(now);
        }

        static Bucket[] NewBuckets(Rate rate)
        {
            Bucket[] buckets = new Bucket[BattleSeats.Count];
            for (int seat = 0; seat < buckets.Length; seat++)
                buckets[seat] = new Bucket(rate);
            return buckets;
        }

        /// <summary>A budget that starts full and fills again at its rate, up to its burst.</summary>
        sealed class Bucket
        {
            readonly Rate _rate;
            double        _tokens;
            DateTime      _filledAt = DateTime.MinValue;

            public Bucket(Rate rate)
            {
                _rate   = rate;
                _tokens = rate.Burst;
            }

            public bool TrySpend(DateTime now)
            {
                if (now > _filledAt)
                {
                    _tokens   = Math.Min(_rate.Burst, _tokens + (now - _filledAt).TotalSeconds * _rate.PerSecond);
                    _filledAt = now;
                }
                if (_tokens < 1)
                    return false;
                _tokens -= 1;
                return true;
            }
        }
    }
}
