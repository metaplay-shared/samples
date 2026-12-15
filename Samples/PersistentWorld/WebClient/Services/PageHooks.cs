using System.Text.Json;
using Metaplay.Core;
using Microsoft.JSInterop;
using WebClient.Testing;

namespace WebClient.Services;

/// <summary>
/// For testing: what the page's script can ask of the client, beyond what its UI offers.
/// A join is a player action that any client could send, so it lets the script do nothing that the server wouldn't allow anyway.
/// The test state only reads.
/// </summary>
public static class PageHooks
{
    static MetaplayClientService? _service;

    /// <summary>Sets the client service that the hooks act through. The service attaches itself when it is created.</summary>
    public static void Attach(MetaplayClientService service) => _service = service;

    /// <summary>
    /// Joins the world with the given id at once, as the clearing list's rows do from the home view, but from wherever the page is.
    /// Tests use it where the UI offers no join:
    /// <list type="bullet">
    /// <item>offline, where the UI has no clearing list;</item>
    /// <item>from inside a clearing, where the action refuses the join because the player's belongings are away
    /// (<c>WorldJoinFailure.BelongingsAway</c>).</item>
    /// </list>
    /// The page's script calls it with <c>DotNet.invokeMethodAsync('WebClient', 'JoinWorldFromPage', 'World:0123456789')</c>.
    /// </summary>
    [JSInvokable]
    public static void JoinWorldFromPage(string worldId) => _service?.JoinWorld(EntityId.ParseFromString(worldId));

    /// <summary>
    /// Returns the client's state as <see cref="TestState"/> JSON, for the browser tests, or null before the client service exists.
    /// The tests call it with <c>DotNet.invokeMethodAsync('WebClient', 'TryGetTestState')</c> (WebClient.Tests'
    /// <c>GamePageTest.TestStateAsync</c>).
    /// </summary>
    [JSInvokable]
    public static string? TryGetTestState()
    {
        MetaplayClientService? client = _service;
        if (client == null)
            return null;

        TestState state = new TestState(
            ConnectionStatus: client.ConnectionStatus.ToString(),
            PlayerId:         client.PlayerId?.ToString(),
            PlayerName:       client.PlayerModel?.PlayerName,
            TotalLogins:      client.PlayerModel?.Stats.TotalLogins,
            WorldActivations: client.WorldClient.ActivationCount,
            CustodyDrifts:  client.WorldClient.CustodyDrifts,
            WorldJoinFailure: client.LastWorldJoinFailure?.Reason.ToString(),
            WorldToRejoin:    client.PlayerModel?.WorldToRejoin?.WorldId.ToString(),
            Rejoining:        client.Rejoining?.WorldId.ToString());
        return JsonSerializer.Serialize(state, TestStateJson.Default.TestState);
    }
}
