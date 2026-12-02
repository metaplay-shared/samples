// TEST CODE. Not part of the game: see ClientTesting/README.md.

// The test project that plays the web client compiles this file too, with nullable annotations on.
#nullable disable

using System.Threading.Tasks;

namespace Game.ClientTesting
{
    /// <summary>The buttons an autoplay scenario presses, besides the arsenal's tiles.</summary>
    public enum AutoplayButton
    {
        /// <summary>The menu's Play.</summary>
        Play,
        /// <summary>The match-finding dialog's Start now.</summary>
        StartNow,
        /// <summary>The match-finding dialog's Leave queue.</summary>
        LeaveQueue,
        /// <summary>The round result's button back to the menu.</summary>
        ReturnToMenu,
        /// <summary>The connection overlay's Reconnect.</summary>
        Reconnect,
    }

    /// <summary>
    /// Test code: a client as an autoplay scenario plays it. Each client implements it with its own controls, the way
    /// a player reaches them: a press goes through the button on the screen and a tap through the globe's input
    /// handling, and each fails when the control is missing, hidden or disabled. An engine client implements it
    /// inside the client; the web client's is driven from the test process through the browser.
    /// </summary>
    public interface IAutoplayClient
    {
        Task<AutoplayState> ReadStateAsync();

        Task PressAsync(AutoplayButton button);

        /// <summary>Press the arsenal tile of the warhead of <paramref name="megatons"/>.</summary>
        Task PressWarheadAsync(int megatons);

        /// <summary>Turn the globe to the city and tap it where the globe draws it.</summary>
        Task TapCityAsync(int cityId);

        /// <summary>Let the client run for <paramref name="seconds"/>.</summary>
        Task WaitAsync(double seconds);

        /// <summary>
        /// Save what the screen shows as the PNG file <paramref name="path"/>, whose directory exists. Does nothing
        /// in a client that does not render.
        /// </summary>
        Task CaptureAsync(string path);

        /// <summary>
        /// How many frames the recorded match has that the client shows in place of a live one (<c>megaton-replay</c>),
        /// or 0 while the client shows none or is still loading it.
        /// </summary>
        Task<int> ReadReplayFrameCountAsync();

        /// <summary>
        /// Show frame <paramref name="frame"/> of the recorded match, and return once the client has drawn it.
        /// Everything on the screen that moves with time is then at <paramref name="frame"/> / 60 seconds, however
        /// long the client took to draw it.
        /// </summary>
        Task ShowReplayFrameAsync(int frame);

        /// <summary>Write one line of the run's log (<see cref="AutoplayLog"/>) where the test process reads it.</summary>
        void WriteLogLine(string line);
    }
}
