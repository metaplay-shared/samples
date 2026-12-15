using Game.Logic;
using Metaplay.Core;
using WebClient.Components.Chat;
using WebClientBase.Services;

namespace WebClient.Services;

/// <summary>
/// The client's own timings:
/// <list type="bullet">
/// <item>how long speech bubbles stay up;</item>
/// <item>how often the client flushes its ticks to the server when it has no actions to send;</item>
/// <item>how the world is drawn between its updates (<see cref="WorldDrawingTime"/>).</item>
/// </list>
/// None of this is game config, because the server has no part in any of it.
/// The one value that is the server's, <see cref="WorldSendInterval"/>, is a copy kept by hand.
/// <para>
/// The defaults are the game's.
/// <c>?timings=e2e</c> in the page URL, which the E2E suite passes on every page it opens, shortens the waits, so that a test that
/// waits for a bubble to go doesn't spend seconds doing it.
/// The client reads it from the query the page was loaded with (<see cref="StartPage.Query"/>).
/// The suite's own copy of the short values is <c>WebClient.Tests/E2ETimings.cs</c>.
/// </para>
/// <para>
/// The notes that the client shows for a few seconds keep their normal durations, even with the E2E suite's timings.
/// A test sees a note by polling for it, and Playwright's assertions poll up to a second apart, so a note much shorter than its
/// normal two and a half seconds or more could come and go unseen.
/// </para>
/// </summary>
public static class ClientTimings
{
    /// <summary>Whether the page asked for the E2E suite's short timings.</summary>
    public static bool IsE2E => StartPage.Query.Has("timings", "e2e");

    /// <summary>How long a speech bubble stays over its sender's character.</summary>
    public static MetaDuration ChatBubbleShownFor => IsE2E ? MetaDuration.FromMilliseconds(3000) : ChatBubbles.ShownFor;

    /// <summary>
    /// How often the player's ticks are flushed to the server when there are no actions to send with them.
    /// Each flush carries checksums that the server compares against its own, so this is also how soon a checksum mismatch between
    /// the client's and the server's player model shows.
    /// </summary>
    public static MetaDuration IdleFlushInterval => IsE2E ? MetaDuration.FromMilliseconds(500) : MetaDuration.FromSeconds(5);

    /// <summary>
    /// How often a world sends its ticks to its players when nothing happens.
    /// This is a copy of the server's <c>GameTimings:WorldTickIntervalWithClients</c> (<c>Backend/Server/GameTimingOptions.cs</c>),
    /// which the client can't read, so this copy must be changed with it.
    /// The client extrapolates the world for this long, plus <see cref="DrawingHoldMargin"/>, after its newest update.
    /// If this copy were shorter than the server's value, walking would stop and start again between the server's sends.
    /// </summary>
    public static MetaDuration WorldSendInterval => MetaDuration.FromSeconds(1);

    /// <summary>
    /// How much longer than <see cref="WorldSendInterval"/> the client extrapolates the world with no update from it, before the
    /// drawing time stands still (<see cref="WorldDrawingTime.HoldAfter"/>).
    /// This is the margin for jitter.
    /// </summary>
    public static MetaDuration DrawingHoldMargin => MetaDuration.FromMilliseconds(250);

    /// <summary>
    /// How much faster or slower than real time the drawing time may run while smoothing out the jitter of the world's updates
    /// (<see cref="WorldDrawingTime.MaxRateChange"/>).
    /// For example, 0.1 lets it run at 90% to 110% of the speed of real time.
    /// </summary>
    public static double DrawingMaxRateChange => 0.1;

    /// <summary>How long the smoothing takes to catch up to its target time (<see cref="WorldDrawingTime.CatchUpTime"/>).</summary>
    public static MetaDuration DrawingCatchUpTime => MetaDuration.FromSeconds(1);

    /// <summary>
    /// How far the drawing time can be off its target before smoothing is skipped (<see cref="WorldDrawingTime.JumpOver"/>).
    /// Further behind, the drawing time jumps to the target at once; further ahead, it stands still until the target is back within
    /// this distance.
    /// </summary>
    public static MetaDuration DrawingJumpOver => MetaDuration.FromMilliseconds(250);
}
