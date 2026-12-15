using Metaplay.Core.Player;

namespace Game.Logic
{
    /// <summary>Why a player name is refused, or <see cref="None"/> for a name that is accepted.</summary>
    public enum PlayerNameRefusal
    {
        None,
        TooShort,
        TooLong,
    }

    /// <summary>
    /// The rules for players' names.
    /// A name has no whitespace at either end, and has from <see cref="MinLength"/> to <see cref="MaxLength"/> characters, as .NET
    /// counts them (<c>string.Length</c>), so an emoji counts as two or more.
    /// Names need not be unique.
    /// <para>
    /// The client trims what the player typed and checks it with <see cref="Check"/>, to show the reason for a refusal.
    /// The server checks the name it is sent with the same rules (<see cref="GamePlayerRequirementsValidator"/>).
    /// </para>
    /// </summary>
    public static class PlayerNames
    {
        public const int MinLength = 2;
        public const int MaxLength = 20;

        /// <summary>
        /// Checks whether <paramref name="name"/>, with the whitespace at either end trimmed, may be a player's name.
        /// Returns <see cref="PlayerNameRefusal.None"/> if it may, and the reason if not.
        /// </summary>
        public static PlayerNameRefusal Check(string name)
        {
            // A real game would also check which characters the name has, normalize its Unicode form, and filter out profanity.
            int length = name?.Trim().Length ?? 0;
            if (length < MinLength)
                return PlayerNameRefusal.TooShort;
            if (length > MaxLength)
                return PlayerNameRefusal.TooLong;
            return PlayerNameRefusal.None;
        }
    }

    /// <summary>
    /// The SDK's player name validator, with the game's rules (<see cref="PlayerNames"/>).
    /// The SDK uses it for the player's own rename (<see cref="PlayerChangeOwnNameRequest"/>) and for a rename in the LiveOps Dashboard,
    /// so both are held to the same rules that the client checks.
    /// </summary>
    public class GamePlayerRequirementsValidator : PlayerRequirementsValidator
    {
        public override int MinPlayerNameLength => PlayerNames.MinLength;

        public override int MaxPlayerNameLength => PlayerNames.MaxLength;

        /// <summary>
        /// Returns whether <paramref name="playerName"/> may be a player's name.
        /// The SDK stores the name exactly as it is sent, so a name with whitespace at either end is refused rather than trimmed.
        /// </summary>
        public override bool ValidatePlayerName(string playerName)
            => playerName == playerName?.Trim() && PlayerNames.Check(playerName) == PlayerNameRefusal.None;
    }
}
