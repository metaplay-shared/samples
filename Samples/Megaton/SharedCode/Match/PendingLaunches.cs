using Metaplay.Core;
using System.Collections.Generic;

namespace Game.Logic
{
    /// <summary>
    /// A launch a client has sent but has not yet seen run. <see cref="MatchLaunchMissile"/> runs on a client only when the
    /// server sends it back, so until then the warhead still shows ready in the client's model.
    /// </summary>
    public readonly struct PendingLaunch
    {
        public readonly WarheadType Warhead;
        public readonly EntityId    TargetNation;
        public readonly int         TargetCityIndex;
        public readonly MetaTime    SentAt;

        public PendingLaunch(WarheadType warhead, EntityId targetNation, int targetCityIndex, MetaTime sentAt)
        {
            Warhead         = warhead;
            TargetNation    = targetNation;
            TargetCityIndex = targetCityIndex;
            SentAt          = sentAt;
        }
    }

    /// <summary>
    /// The launches a client has sent and not yet seen run. A launch is settled when the action has run on the client
    /// and removed the warhead, or after <see cref="Timeout"/>. The timeout covers a refused launch, which no message
    /// reports to the client.
    /// </summary>
    public class PendingLaunches
    {
        /// <summary>How long a launch may stay unconfirmed before it counts as refused.</summary>
        public static readonly MetaDuration Timeout = MetaDuration.FromSeconds(5);

        readonly List<PendingLaunch> _launches = new List<PendingLaunch>();

        public IReadOnlyList<PendingLaunch> Launches => _launches;

        public bool Contains(WarheadType warhead)
        {
            for (int ndx = 0; ndx < _launches.Count; ndx++)
            {
                if (_launches[ndx].Warhead == warhead)
                    return true;
            }
            return false;
        }

        public void Add(PendingLaunch launch) => _launches.Add(launch);

        public void Clear() => _launches.Clear();

        /// <summary>
        /// Removes the launches whose warhead is not ready in <paramref name="self"/>, which means the launch has run,
        /// and the launches older than <see cref="Timeout"/>. A null <paramref name="self"/> means the client is out of
        /// the match, and removes every launch.
        /// </summary>
        public void Settle(MatchNationState self, MetaTime now)
        {
            for (int ndx = _launches.Count - 1; ndx >= 0; ndx--)
            {
                PendingLaunch launch = _launches[ndx];
                if (self == null || !self.HasReady(launch.Warhead) || now - launch.SentAt > Timeout)
                    _launches.RemoveAt(ndx);
            }
        }
    }
}
