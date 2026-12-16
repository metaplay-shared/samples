namespace WebClient.Tests;

/// <summary>
/// Scripts that set the board's playback speed on a page that is already running (the client's <c>SetPlaybackSpeed</c>
/// test hook), for <see cref="GamePageTest.RunOnPageAsync"/>. A test that must act during one playback opens the game at
/// <see cref="LegendsPageTest.GameUrl"/>'s quick speed, so the battle's start plays back quickly, and slows the board
/// down only for the playback it watches.
/// </summary>
static class PlaybackSpeed
{
    /// <summary>Beats three times their full length (<c>?speed=3</c>).</summary>
    public const string Slow = "() => DotNet.invokeMethodAsync('WebClient', 'SetPlaybackSpeed', 3)";
}
