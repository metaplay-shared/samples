using Game.Logic;
using Metaplay.Cloud.Entity;
using Metaplay.Cloud.Persistence;
using Metaplay.Core;
using Metaplay.Server.Database;
using Metaplay.Server.MultiplayerEntity.InternalMessages;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace Game.Server.World
{
    /// <summary>
    /// Creates worlds.
    /// Every way of creating one comes here: the development-only player action, and the LiveOps Dashboard (<c>WorldController</c>).
    /// </summary>
    public static class WorldCreation
    {
        /// <summary>
        /// Creates a world's database row, and sets the world up.
        /// Returns what the new world was set up with, and throws if either step fails.
        /// </summary>
        /// <param name="asker">The actor or controller doing the creating, which asks the new world to set itself up.</param>
        /// <param name="config">The game config to pick the layout and the name from.</param>
        /// <param name="playerLimitOverride">A player limit for this world only, or 0 for the configured one. For development.</param>
        /// <param name="name">
        /// The world's name, or null for a generated one.
        /// The caller trims and checks a given name (<see cref="WorldNameGenerator.TryTrimGivenName"/>).
        /// </param>
        /// <param name="layoutId">
        /// The world's map layout, which the caller picked from <paramref name="config"/>, or null for one picked at random from it.
        /// As the world is set up, it refuses a layout that the config doesn't have, which fails the setup (<see cref="WorldActor"/>).
        /// </param>
        public static async Task<CreatedWorld> CreateWorldAsync(IEntityAskApi asker, SharedGameConfig config, int playerLimitOverride = 0, string name = null, MapLayoutId layoutId = null)
        {
            RandomPCG random = RandomPCG.CreateNew();

            if (layoutId == null)
                layoutId = random.Choice(config.MapLayouts.Keys);

            // The name, generated or given, may be one that another world already has.
            // Names aren't identities, so that is harmless: it only makes the world list less clear.
            // A real game that wants unique names could keep them in a table keyed by the name, as the SDK keys its AuthEntries table:
            // the database then refuses a name that is taken (MetaDatabase.InsertAsync throws ItemAlreadyExistsException).
            if (name == null)
                name = WorldNameGenerator.Generate(config.WorldNames.Starts, config.WorldNames.Ends, random);

            EntityId worldId = await DatabaseEntityUtil.CreateNewEntityAsync<PersistedWorld>(EntityKindGame.World);
            _ = await asker.EntityAskAsync<InternalEntitySetupResponse>(worldId, new InternalEntitySetupRequest(new WorldSetupParams(name, layoutId, playerLimitOverride)));
            return new CreatedWorld(worldId, name, layoutId);
        }
    }

    /// <summary>A world just made by <see cref="WorldCreation.CreateWorldAsync"/>: its id, and the name and layout it got.</summary>
    public readonly record struct CreatedWorld(EntityId WorldId, string Name, MapLayoutId LayoutId);
}
