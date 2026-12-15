using System.Text.Json.Serialization;

namespace WebClient.Testing;

/// <summary>
/// What the browser tests read from the running client, without going through the UI.
/// To add something that a test needs and the player doesn't see, add a property here, and set it in
/// <c>PageHooks.TryGetTestState</c> (<c>WebClient/Services/PageHooks.cs</c>).
/// Use only plain types (strings, numbers, bools and lists of them), because WebClient.Tests compiles this file in too, without
/// the client.
/// </summary>
public record TestState(
    string  ConnectionStatus,
    string? PlayerId,
    // The player's name (PlayerModel.PlayerName), or null until the session has a player. The page shows it only on the world list
    // and in a world, so a test reads it here.
    string? PlayerName,
    // The player's login count, which tells a new player from an old one when both have the same id, as in offline mode.
    int?    TotalLogins,
    // How many times the client has entered a world (WorldClient.ActivationCount), including the same world again.
    // A test waits for it to change to see an entry happen.
    int     WorldActivations,
    // How often the debug check found the player's private copy of their belongings in custody differing from the world's copy
    // (WorldClient.CustodyDrifts). It is 0 unless something changed the world's copy without changing the player's.
    int     CustodyDrifts,
    // Why the last create or join that the client asked for didn't happen (WorldJoinFailed.Reason), or null.
    // It is what the server said, or BelongingsAway if the action itself refused the request.
    string? WorldJoinFailure,
    // The world the player's model names for the next session to take them back into (PlayerModel.WorldToRejoin), or null.
    string? WorldToRejoin,
    // The world this session is taking the player back into (MetaplayClientService.Rejoining), or null.
    string? Rejoining)
{
    /// <summary>
    /// The start of the console line that the client logs each time the debug check finds its private copy of the belongings in custody
    /// differing from the world's (<c>WorldClient</c>'s <c>OnCustodyDrift</c>).
    /// The browser tests fail a test whose pages logged one (<c>GamePageTest</c>). The lines also show the drifts of a client that has
    /// since reloaded, unlike <see cref="CustodyDrifts"/>, which starts again from 0 at each load.
    /// </summary>
    public const string CustodyDriftLog = "[WorldClient] The private copy of the belongings in custody drifted from the world's";
}

/// <summary>
/// The source-generated serializer for <see cref="TestState"/>, which a trimmed client can still run.
/// </summary>
[JsonSerializable(typeof(TestState))]
internal partial class TestStateJson : JsonSerializerContext { }
