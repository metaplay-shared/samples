using Game.ClientCore;

namespace WebClient.Globe;

/// <summary>
/// Loads the baked globe, <c>globe/world.bin</c>. <see cref="WorldData.Deserialize"/> uses the SDK's serializer, so a
/// load must wait until the client service has started the SDK. The globe renderer keeps the geometry, so this class
/// keeps only the topology, and the loaded globe only until the first globe view takes it.
/// </summary>
public static class WorldDataLoader
{
    /// <summary>The load that no globe view has taken yet, shared by the callers that ask meanwhile, or null.</summary>
    static Task<WorldData>? s_untaken;

    /// <summary>The topology of the globe, from its first load.</summary>
    static WorldTopology? s_topology;

    /// <summary>The topology of the baked globe, loaded on first use and kept for the page.</summary>
    public static async Task<WorldTopology> LoadTopologyAsync(HttpClient http)
    {
        if (s_topology == null)
            await AwaitLoadAsync(http);
        return s_topology!;
    }

    /// <summary>
    /// The baked globe for the renderer, which takes it once per page. It is the load that
    /// <see cref="LoadTopologyAsync"/> started, if any, and is not kept after this.
    /// </summary>
    public static async Task<WorldData> TakeWorldAsync(HttpClient http)
    {
        WorldData world = await AwaitLoadAsync(http);
        s_untaken = null;
        return world;
    }

    static async Task<WorldData> AwaitLoadAsync(HttpClient http)
    {
        Task<WorldData> loading = s_untaken ??= LoadUncachedAsync(http);
        try
        {
            return await loading;
        }
        catch
        {
            // A failed load is forgotten, so the next call tries again.
            if (s_untaken == loading)
                s_untaken = null;
            throw;
        }
    }

    static async Task<WorldData> LoadUncachedAsync(HttpClient http)
    {
        byte[]    bytes = await http.GetByteArrayAsync("globe/world.bin");
        WorldData world = WorldData.Deserialize(bytes);
        s_topology ??= world.CreateTopology();
        return world;
    }
}
