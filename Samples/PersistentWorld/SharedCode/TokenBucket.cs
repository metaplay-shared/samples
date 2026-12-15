using Metaplay.Core;
using System;

namespace Game.Logic
{
    /// <summary>
    /// A token bucket, which limits how often something can happen: it holds up to a burst of tokens, each use takes one, and it
    /// refills at a steady rate.
    /// For example, with 5 tokens per second and a burst of 10, a client can do 10 things at once, and after that one thing every
    /// 200 milliseconds.
    /// <para>
    /// The bucket counts in whole units, with one token being as many units as its period has milliseconds, and it refills by the
    /// number of tokens per period for each millisecond that passes.
    /// So the arithmetic is exact, and the same on every machine.
    /// A clock that goes back adds nothing.
    /// </para>
    /// </summary>
    public sealed class TokenBucket
    {
        readonly long _perMillisecond;
        readonly long _unitsPerToken;
        readonly long _capacity;
        long          _units;
        MetaTime      _refilledAt;

        /// <summary>Creates a full bucket, which refills by <paramref name="tokensPerPeriod"/> tokens per <paramref name="period"/>.</summary>
        public TokenBucket(MetaTime now, int tokensPerPeriod, MetaDuration period, int burst)
        {
            if (tokensPerPeriod < 1)
                throw new ArgumentOutOfRangeException(nameof(tokensPerPeriod));
            if (period.Milliseconds < 1)
                throw new ArgumentOutOfRangeException(nameof(period));
            if (burst < 1)
                throw new ArgumentOutOfRangeException(nameof(burst));
            _perMillisecond = tokensPerPeriod;
            _unitsPerToken  = period.Milliseconds;
            _capacity       = burst * _unitsPerToken;
            _units          = _capacity;
            _refilledAt     = now;
        }

        /// <summary>
        /// Returns whether there is a token at <paramref name="now"/>.
        /// </summary>
        public bool CanTake(MetaTime now)
        {
            Refill(now);
            return _units >= _unitsPerToken;
        }

        /// <summary>
        /// Takes a token, if there is one.
        /// Returns false if the bucket is empty, meaning that what it limits must be refused.
        /// </summary>
        public bool TryTake(MetaTime now)
        {
            if (!CanTake(now))
                return false;
            _units -= _unitsPerToken;
            return true;
        }

        /// <summary>
        /// Returns whether the bucket is full again at <paramref name="now"/>.
        /// A full bucket is the same as a new one, so a keeper of many buckets can drop it.
        /// </summary>
        public bool IsFull(MetaTime now)
        {
            Refill(now);
            return _units >= _capacity;
        }

        void Refill(MetaTime now)
        {
            long elapsedMs = (now - _refilledAt).Milliseconds;
            if (elapsedMs <= 0)
                return;
            _units      = Math.Min(_capacity, _units + elapsedMs * _perMillisecond);
            _refilledAt = now;
        }
    }
}
