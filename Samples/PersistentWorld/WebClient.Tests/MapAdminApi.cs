namespace WebClient.Tests;

/// <summary>
/// What lies, grows and stands on a world's map, as the game's admin API returns it with the rest of the world's details
/// (<see cref="AdminApi.GetWorldAsync"/>, <c>Backend/Server/AdminApi/Controllers/WorldController.Page.cs</c>), which are behind the
/// map card on the dashboard's world page.
/// The layout's tiles come from the game config (<see cref="E2EConfig.MapOfWorldAsync"/>), as the dashboard reads them.
/// </summary>
internal static class MapAdminApi
{
    public sealed record Stack(int Id, int X, int Y, string ItemId, string Name, string Icon, int Count, string DroppedBy, string? DroppedByName,
        DateTime? ExpiresAt);

    public sealed record Crop(int X, int Y, string SeedId, string ProduceId, string Name, string Icon, int Stage, bool IsRipe, string PlantedBy,
        DateTime PlantedAt, DateTime RipeAt);

    public sealed record Character(string PlayerId, string Name, int X, int Y, bool IsAway, bool IsMoving);
}
