using Game.Logic;
using Game.Server.World;
using Metaplay.Cloud.Persistence;
using Metaplay.Core;
using Metaplay.Server;
using Metaplay.Server.AdminApi.Controllers;
using Metaplay.Server.WebApi;
using System.Threading.Tasks;

namespace Game.Server.AdminApi.Controllers
{
    /// <summary>
    /// What <see cref="WorldController"/> and <see cref="WorldDevelopmentController"/> share: a world's row from the id in the request,
    /// and the game config the server runs with.
    /// </summary>
    public abstract class WorldControllerBase : GameAdminApiController
    {
        /// <summary>
        /// Returns the world that <paramref name="worldIdStr"/> names, and its database row.
        /// Fails with 404 if there is no such world: no row, or a row that was created but never set up, which has no name.
        /// A rename never takes a world's name away, because an empty name is refused.
        /// </summary>
        protected async Task<(EntityId, PersistedWorld)> RequireWorldAsync(string worldIdStr)
        {
            EntityId       worldId = ParseEntityIdStr(worldIdStr, EntityKindGame.World);
            PersistedWorld row     = await MetaDatabase.Get(QueryPriority.Normal).TryGetAsync<PersistedWorld>(worldId.ToString());
            if (row?.Name == null)
                throw new MetaplayHttpException(404, "World not found.", $"There is no world with id {worldId}.");
            return (worldId, row);
        }

        /// <summary>The game config the server runs with, before any experiment.</summary>
        protected static SharedGameConfig GetActiveSharedConfig() => (SharedGameConfig)GlobalStateProxyActor.ActiveGameConfig.Get().BaselineGameConfig.SharedConfig;
    }
}
