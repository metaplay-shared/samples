using System.Net.Http.Json;
using System.Text.Json;

namespace WebClient.Tests;

/// <summary>
/// Calls the game's admin API endpoints for a world's buried treasure
/// (<c>Backend/Server/AdminApi/Controllers/WorldController.Treasure.cs</c>), which are behind the treasure card on the dashboard's
/// world page.
/// The treasure as it is comes with the rest of the world's details (<see cref="AdminApi.GetWorldAsync"/>).
/// The calls go through <see cref="AdminApi"/>.
/// </summary>
internal static class TreasureAdminApi
{
    private static readonly JsonSerializerOptions Json = new JsonSerializerOptions(JsonSerializerDefaults.Web);

    public sealed record Tile(int X, int Y);

    public sealed record ContentItem(string ItemId, string Name, string Icon, int Count);

    public sealed record Treasure(
        bool               IsBuried,
        int                TreasureId,
        string?            HintLabel,
        string?            HintText,
        string?            Region,
        DateTime?          BuriedAt,
        Tile?              Tile,
        List<ContentItem>  Contents,
        DateTime?          NextBurialAt,
        TimeSpan?          IntervalOverride,
        TimeSpan           Interval,
        TimeSpan           Spread,
        int                NumCandidates);

    /// <summary>Bury a treasure now, as near to <paramref name="near"/> as the map allows, or anywhere if it is null.</summary>
    public static Task<Treasure> BuryAsync(string worldId, Tile? near = null) => SendAsync(HttpMethod.Post, $"worlds/{worldId}/treasure/bury", new { near });

    private static async Task<Treasure> SendAsync(HttpMethod method, string path, object? body = null)
    {
        using HttpResponseMessage response = await AdminApi.SendAsync(method, path, body);
        if (!response.IsSuccessStatusCode)
            throw new HttpRequestException($"{method} {path} failed with {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}", null, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<Treasure>(Json))!;
    }
}
