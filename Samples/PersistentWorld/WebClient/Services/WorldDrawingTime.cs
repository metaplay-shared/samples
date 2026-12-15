using Game.Logic;
using Metaplay.Core;
using Metaplay.Core.MultiplayerEntity;

namespace WebClient.Services;

/// <summary>
/// Tracks the moment in time that the client should render the world for.
/// This is not exactly the same as either the world's model time (<see cref="MultiplayerModelBase{WorldModel}.CurrentTime"/>)
/// or the client device's real time.
/// This is based on the world's model time, but further applies extrapolation and smoothing:
/// <list type="bullet">
/// <item>
/// Extrapolation, because the server sends world model timeline advancement updates (= ticks) only every so often, so
/// drawing based on only that would produce choppy movement. Rather we extrapolate from the latest server-reported tick,
/// accounting for the client real-time elapsed since that tick arrived.
/// </item>
/// <item>
/// Smoothing, to account for connection latency jitter.
/// </item>
/// </list>
/// <para>
/// The extrapolation is simple client prediction.
/// It is possible for it to predict slightly wrong: for example, it may predict that a player is walking along its previous path
/// even though that player may have already changed its path but this client hasn't yet received that new walking action from the server.
/// The server sends actions to clients right away, so this misprediction is limited by the connection latency.
/// </para>
/// <para>
/// There are a few parameters that control the extrapolation and smoothing.
/// <see cref="HoldAfter"/> sets maximum extrapolation.
/// <see cref="CatchUpTime"/>, <see cref="MaxRateChange"/> and <see cref="JumpOver"/> control the smoothing.
/// </para>
/// </summary>
public sealed class WorldDrawingTime
{
    /// <summary>
    /// How far ahead to extrapolate at most.
    /// Beyond this, the drawing time stands still; this happens when the connection is stalled.
    /// This should be set to the interval at which the server sends ticks, plus some margin for jitter.
    /// </summary>
    public MetaDuration HoldAfter { get; }

    /// <summary>
    /// How fast or slow the smoothed drawing time is allowed to change, compared to real client device time.
    /// For example, if this is 0.1, the speed at which the drawing time changes is within 90% (1-0.1) and 110% (1+0.1)
    /// of the speed of real time.
    /// </summary>
    public double MaxRateChange { get; }

    /// <summary>
    /// How long it takes for the smoothing to catch up to its target time.
    /// The gap closes gradually rather than at a steady speed: for example, if this is 2 seconds, about two thirds of a small gap
    /// is closed after 2 seconds, and nearly all of it after 6.
    /// The catch-up speed is still bounded by <see cref="MaxRateChange"/>, so for large gaps, it can take longer.
    /// </summary>
    public MetaDuration CatchUpTime { get; }

    /// <summary>
    /// When the drawing time is behind its target by more than this, smoothing is skipped and the drawing time jumps right away
    /// to the target. When it is ahead of its target by more than this, it stands still until the target is back within this
    /// distance, because the drawing time never goes backwards.
    /// </summary>
    public MetaDuration JumpOver { get; }

    bool     _hasUpdate;
    long     _newestArrivedAt;
    MetaTime _newestTickTime;
    bool     _started;
    long     _lastAt;
    double   _drawnMs;

    public WorldDrawingTime(MetaDuration holdAfter, double maxRateChange, MetaDuration catchUpTime, MetaDuration jumpOver)
    {
        if (holdAfter < MetaDuration.Zero)
            throw new ArgumentOutOfRangeException(nameof(holdAfter), holdAfter, "must not be negative");
        if (!(maxRateChange >= 0 && maxRateChange < 1))
            throw new ArgumentOutOfRangeException(nameof(maxRateChange), maxRateChange, "must be at least 0 and less than 1");
        if (catchUpTime <= MetaDuration.Zero)
            throw new ArgumentOutOfRangeException(nameof(catchUpTime), catchUpTime, "must be positive");
        if (jumpOver < MetaDuration.Zero)
            throw new ArgumentOutOfRangeException(nameof(jumpOver), jumpOver, "must not be negative");

        HoldAfter     = holdAfter;
        MaxRateChange = maxRateChange;
        CatchUpTime   = catchUpTime;
        JumpOver      = jumpOver;
    }

    /// <summary>
    /// Call this when an update arrives from the server that brings a newer tick than any before.
    /// <paramref name="clientNowMs"/> is the client's real time when it arrived,
    /// and <paramref name="newestTickTime"/> is the model time of the newest tick in it.
    /// </summary>
    public void OnUpdateArrived(long clientNowMs, MetaTime newestTickTime)
    {
        _hasUpdate       = true;
        _newestArrivedAt = clientNowMs;
        _newestTickTime  = newestTickTime;
    }

    /// <summary>
    /// Returns the model time to draw the world at right now. Call this once per frame,
    /// because the smoothing advances from one call to the next.
    /// <para>
    /// <paramref name="clientNowMs"/> is the client's real time in milliseconds, counted from any fixed point (e.g. when a stopwatch
    /// started). Only the differences between these times matter, so the clock must not jump the way a wall clock can.
    /// </para>
    /// <para>
    /// Before any update has arrived, this simply returns <paramref name="modelTime"/>.
    /// </para>
    /// </summary>
    public MetaTime At(long clientNowMs, MetaTime modelTime)
    {
        if (!_hasUpdate)
            return modelTime;

        double tickMs      = _newestTickTime.MillisecondsSinceEpoch;
        double holdUntilMs = tickMs + HoldAfter.Milliseconds;
        // The target: the newest tick's time, extrapolated by the real time since it arrived, but at most HoldAfter.
        double targetMs    = tickMs + Math.Clamp(clientNowMs - _newestArrivedAt, 0, HoldAfter.Milliseconds);

        if (!_started)
        {
            _started = true;
            _drawnMs = targetMs;
        }
        else
        {
            double elapsedMs = Math.Max(0, clientNowMs - _lastAt);
            // How far the drawing time would be from the target if it had advanced at exactly real-time speed since the last frame.
            double offMs     = targetMs - (_drawnMs + elapsedMs);
            // Far off: jump straight to the target. Otherwise: run slightly faster or slower than real time to close the gap.
            double nextMs    = Math.Abs(offMs) > JumpOver.Milliseconds
                ? targetMs
                : _drawnMs + elapsedMs * (1 + Math.Clamp(offMs / CatchUpTime.Milliseconds, -MaxRateChange, MaxRateChange));
            // Never go backwards, and never past the extrapolation limit.
            _drawnMs = Math.Max(_drawnMs, Math.Min(nextMs, holdUntilMs));
        }
        _lastAt = clientNowMs;
        return MetaTime.FromMillisecondsSinceEpoch((long)Math.Floor(_drawnMs));
    }
}
