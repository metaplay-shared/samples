using Game.Logic;
using Metaplay.Core;
using System;
using System.Collections.Generic;

namespace Game.Server.Battle
{
    /// <summary>What the host acts on when its timer fires for a stamp (<see cref="BattleAttention.Due"/>).</summary>
    public enum AttentionKind
    {
        /// <summary>No stamp of the battle is the one the timer fired for.</summary>
        None,
        /// <summary>The deadline the rules armed has lapsed (<see cref="BattlePacing.DeadlineKind"/>).</summary>
        Deadline,
        /// <summary>The grace of one or more disconnected seats has run out: the sidekick takes them.</summary>
        Grace,
        /// <summary>The result is to be offered again to the accounts that have not recorded it.</summary>
        ResultRetry,
    }

    /// <summary>What a stamp calls for: its kind, and for <see cref="AttentionKind.Grace"/>, the seats whose grace ran out. <see cref="GraceSeats"/> is null for every other kind.</summary>
    public readonly record struct Attention(AttentionKind Kind, List<int> GraceSeats);

    /// <summary>
    /// The host's decisions about what needs its attention: the stamps it must act on (the deadline the rules armed, the
    /// grace clocks of disconnected seats, and the next result delivery attempt), and whether any person is left playing.
    /// They read the model and the result's retry time only, so the unit tests run them without an actor (BattleTimerTests).
    /// </summary>
    public static class BattleAttention
    {
        /// <summary>
        /// The earliest stamp the host has to act on: the deadline the rules armed, a disconnected seat's grace, or the next
        /// attempt to deliver the result. A battle that has ended has no deadline or grace to act on.
        /// </summary>
        public static MetaTime? NextAttentionAt(BattleModel model, MetaTime? resultRetryAt)
        {
            MetaTime? next = null;
            void Consider(MetaTime? stamp)
            {
                if (stamp.HasValue && (!next.HasValue || stamp.Value < next.Value))
                    next = stamp;
            }

            if (!model.IsEnded)
            {
                Consider(model.Pacing.DeadlineAt);
                foreach (MetaTime? grace in model.Pacing.GraceEndsAt)
                    Consider(grace);
            }
            Consider(resultRetryAt);
            return next;
        }

        /// <summary>
        /// What the timer fired for <paramref name="stamp"/> calls for. The deadline comes first, then the grace clocks, then
        /// the result's retry. A solo player who leaves holds both seats, whose grace ends at the same time, so every seat
        /// whose grace ends at the stamp is named.
        /// </summary>
        public static Attention Due(BattleModel model, MetaTime? resultRetryAt, MetaTime stamp)
        {
            if (!model.IsEnded)
            {
                if (model.Pacing.DeadlineAt == stamp)
                    return new Attention(AttentionKind.Deadline, null);

                List<int> graceSeats = new List<int>();
                for (int seat = 0; seat < BattleSeats.Count; seat++)
                {
                    if (model.Pacing.GraceEndsAt[seat] == stamp)
                        graceSeats.Add(seat);
                }
                if (graceSeats.Count > 0)
                    return new Attention(AttentionKind.Grace, graceSeats);
            }

            if (resultRetryAt == stamp)
                return new Attention(AttentionKind.ResultRetry, null);
            return new Attention(AttentionKind.None, null);
        }

        /// <summary>Whether every human seat is covered by the sidekick policy and its player is not connected.</summary>
        public static bool NobodyIsPlaying(BattleModel model)
        {
            foreach (BattleSeat seat in model.Seats)
            {
                if (seat.Kind == SeatKind.Human && (!seat.IsCovered || seat.IsConnected))
                    return false;
            }
            return true;
        }
    }

    /// <summary>
    /// The host's one timer, armed for the earliest stamp (<see cref="BattleAttention.NextAttentionAt"/>). Timers are never
    /// cancelled: a timer that fires for a stamp that is no longer the earliest does nothing. A stamp acted on without
    /// moving the battle is looked at again <see cref="NoProgressRetry"/> later. Times are passed in, so the unit tests run
    /// it without an actor (BattleTimerTests).
    /// </summary>
    public sealed class BattleTimer
    {
        /// <summary>How soon a stamp acted on without moving the battle is looked at again.</summary>
        public static readonly TimeSpan NoProgressRetry = TimeSpan.FromSeconds(1);

        /// <summary>The stamp a timer waits for, or null when none waits.</summary>
        public MetaTime? ArmedFor { get; private set; }

        /// <summary>
        /// Arm the timer for <paramref name="next"/>, the earliest stamp now. Returns the time to schedule a timer at, or
        /// null when none is needed: there is no stamp, or a timer already waits for this one. The timer fires
        /// <paramref name="padding"/> after the stamp.
        /// </summary>
        public MetaTime? Arm(MetaTime? next, TimeSpan padding)
        {
            if (ArmedFor == next)
                return null;
            ArmedFor = next;
            return next + MetaDuration.FromTimeSpan(padding);
        }

        /// <summary>
        /// A timer armed for <paramref name="armedFor"/> fired, and <paramref name="current"/> is the earliest stamp now.
        /// Returns whether to act on it: only when it is still the earliest. Acting on it leaves no timer waiting, so the
        /// stamp the host arms next gets one, even when it is the same time again.
        /// </summary>
        public bool Fire(MetaTime armedFor, MetaTime? current)
        {
            if (current != armedFor)
                return false;
            ArmedFor = null;
            return true;
        }

        /// <summary>
        /// The host acted on <paramref name="actedOn"/>, and <paramref name="next"/> is the earliest stamp now. When the stamp
        /// is still the earliest and acting on it did not move the battle (<paramref name="moved"/> is false), it lapsed in
        /// vain: returns how soon to look at it again, <see cref="NoProgressRetry"/>, and counts that timer as the one
        /// waiting for the stamp, so the host arms no other timer for it, which would fire at once. Otherwise returns null.
        /// </summary>
        public TimeSpan? Acted(MetaTime actedOn, MetaTime? next, bool moved)
        {
            if (moved || next != actedOn)
                return null;
            ArmedFor = actedOn;
            return NoProgressRetry;
        }
    }
}
