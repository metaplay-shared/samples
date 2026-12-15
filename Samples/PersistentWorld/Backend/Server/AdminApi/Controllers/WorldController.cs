using Game.Logic;
using Game.Server.World;
using Metaplay.Cloud.Persistence;
using Metaplay.Core;
using Metaplay.Core.AuditLog;
using Metaplay.Core.Model;
using Metaplay.Server.AdminApi.AuditLog;
using Metaplay.Server.AdminApi.Controllers;
using Metaplay.Server.WebApi;
using Microsoft.AspNetCore.Mvc;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Game.Server.AdminApi.Controllers
{
    /// <summary>Base class for the audit log events about one world, which the world's page lists.</summary>
    public abstract class WorldEventPayloadBase : EventPayloadBase
    {
    }

    public class WorldEventBuilder : EventBuilder
    {
        public WorldEventBuilder(EntityId worldId, WorldEventPayloadBase payload) : base(payload, EventTarget.FromEntityId(worldId))
        {
            if (!worldId.IsOfKind(EntityKindGame.World))
                throw new ArgumentException("Entity kind must be World");
        }
    }

    /// <summary>A world was created from the dashboard.</summary>
    [MetaSerializableDerived(GameAuditLogEventCodes.WorldCreated)]
    public class WorldEventCreated : WorldEventPayloadBase
    {
        [MetaMember(1)] public string Name     { get; private set; }
        [MetaMember(2)] public string LayoutId { get; private set; }

        WorldEventCreated() { }

        public WorldEventCreated(string name, string layoutId)
        {
            Name     = name;
            LayoutId = layoutId;
        }

        public override string EventTitle => "World created";
        public override string EventDescription => $"Created world '{Name}' with layout {LayoutId}.";
    }

    /// <summary>An operator renamed a world from the dashboard.</summary>
    [MetaSerializableDerived(GameAuditLogEventCodes.WorldRenamed)]
    public class WorldEventRenamed : WorldEventPayloadBase
    {
        [MetaMember(1)] public string OldName { get; private set; }
        [MetaMember(2)] public string NewName { get; private set; }

        WorldEventRenamed() { }

        public WorldEventRenamed(string oldName, string newName)
        {
            OldName = oldName;
            NewName = newName;
        }

        public override string EventTitle => "World renamed";
        public override string EventDescription => $"Renamed the world from '{OldName}' to '{NewName}'.";
    }

    /// <summary>
    /// The operators' tools for worlds, behind the dashboard's worlds pages:
    /// <list type="bullet">
    /// <item>the world list, and creating and renaming a world (this file);</item>
    /// <item>what a world's page shows: its layout, and everything else, which the world is asked for (<c>WorldController.Page.cs</c>);</item>
    /// <item>the treasure's controls (<c>WorldController.Treasure.cs</c>).</item>
    /// </list>
    /// The development tools for a world are in <see cref="WorldDevelopmentController"/>, because they take a permission of their own.
    /// <para>
    /// This doesn't derive from the SDK's <c>MultiplayerEntityControllerBase</c>, whose list searches worlds by id and reads each one's
    /// saved state.
    /// Here, the list is read from the worlds table's summary columns (<see cref="WorldDatabase"/>), with the same query that the players'
    /// world list uses, so it is as fresh as each world's last save.
    /// The SDK's dashboard actions exist only for players, so the changes to a world are custom endpoints too.
    /// </para>
    /// </summary>
    public partial class WorldController : WorldControllerBase
    {
        /// <summary>The most worlds the list returns: the ones with the most vacant allotments.</summary>
        public const int MaxListedWorlds = 1000;

        /// <summary>One world in the list, from its row.</summary>
        public class WorldListItem
        {
            public string   WorldId             { get; init; }
            public string   Name                { get; init; }
            public string   LayoutId            { get; init; }

            /// <summary>How many players are in the world as of its row; none if the world isn't running.</summary>
            public int      PlayersOnline       { get; init; }
            public int      PlayerLimit         { get; init; }

            /// <summary>The world's own player limit, or 0 if it uses the configured one.</summary>
            public int      PlayerLimitOverride { get; init; }
            public int      AllotmentCount      { get; init; }
            public int      VacantAllotments    { get; init; }

            /// <summary>
            /// Whether the world is running, judged from how recently it wrote its row (<see cref="WorldList.IsRunning"/>).
            /// </summary>
            public bool     IsRunning           { get; init; }

            /// <summary>When the world last wrote its row.</summary>
            public DateTime LastUpdatedAt       { get; init; }
        }

        /// <summary>
        /// What to create a world with.
        /// A world created here always has the configured player limit, because a limit for one world alone is a development tool, set
        /// only by the development-only player action.
        /// </summary>
        public class CreateWorldRequest
        {
            /// <summary>The world's name, optional; a name is generated when this is empty.</summary>
            public string Name     { get; set; }

            /// <summary>
            /// The id of the map layout the world gets, optional; one is picked at random from game config when this is empty.
            /// An id the config doesn't have is refused (<see cref="CreateWorldRules.LayoutIds"/> lists them).
            /// </summary>
            public string LayoutId { get; set; }
        }

        public class CreateWorldResponse
        {
            public string WorldId  { get; init; }
            public string Name     { get; init; }

            /// <summary>The id of the map layout the world got: the one asked for, or the one picked at random.</summary>
            public string LayoutId { get; init; }
        }

        /// <summary>What to rename a world to, or, for the check as the operator types, the name to check.</summary>
        public class RenameWorldRequest
        {
            /// <summary>The new name. It is trimmed and checked as the name given to a new world is, and it mustn't be empty.</summary>
            public string Name { get; set; }
        }

        /// <summary>Whether a name can be a world's new name, and why not.</summary>
        public class ValidateWorldNameResponse
        {
            public bool   NameWasValid { get; init; }

            /// <summary>Why the name can't be the world's new name, such as that it is too long, or null when it can.</summary>
            public string Reason       { get; init; }
        }

        public class RenameWorldResponse
        {
            public string WorldId { get; init; }

            /// <summary>The world's name before the rename.</summary>
            public string OldName { get; init; }

            /// <summary>The world's name now: the name that was asked for, trimmed.</summary>
            public string Name    { get; init; }
        }

        /// <summary>The rules for what an operator can create a world with, for the dashboard's form.</summary>
        public class CreateWorldRules
        {
            public int          MaxNameLength { get; init; }

            /// <summary>The ids of the map layouts in game config, in its order, which a world can be created with.</summary>
            public List<string> LayoutIds     { get; init; }
        }

        /// <summary>
        /// Returns the worlds, most vacant allotments first.
        /// There is no paging: past <see cref="MaxListedWorlds"/>, the worlds with the fewest vacant allotments are left out.
        /// <code>
        /// Usage:  GET /api/worlds
        /// Test:   curl http://localhost:5550/api/worlds
        /// </code>
        /// </summary>
        [HttpGet("worlds")]
        [RequirePermission(GamePermissions.ApiWorldsView)]
        public async Task<ActionResult<IEnumerable<WorldListItem>>> GetWorlds()
        {
            List<WorldSummary> summaries          = await MetaDatabase.Get(QueryPriority.Normal).QueryWorldsByVacantAllotmentsAsync(MaxListedWorlds);
            int                defaultPlayerLimit = GetActiveSharedConfig().Global.MaxPlayersPerWorld;
            MetaTime           now                = MetaTime.Now;
            return summaries.Select(summary => ToListItem(summary, defaultPlayerLimit, now)).ToList();
        }

        /// <summary>
        /// Returns the rules for creating a world: the most characters its name can have, so that the dashboard's form checks the same
        /// limit, and the map layouts that a world can be created with.
        /// <code>
        /// Usage:  GET /api/worlds/createRules
        /// </code>
        /// </summary>
        [HttpGet("worlds/createRules")]
        [RequirePermission(GamePermissions.ApiWorldsCreate)]
        public ActionResult<CreateWorldRules> GetCreateWorldRules()
            => new CreateWorldRules
            {
                MaxNameLength = WorldNameGenerator.MaxNameLength,
                LayoutIds     = GetActiveSharedConfig().MapLayouts.Keys.Select(layoutId => layoutId.Value).ToList(),
            };

        /// <summary>
        /// Creates a world, with a generated name unless one is given, and with the map layout asked for, or one picked at random from
        /// the game config.
        /// A given name is trimmed and its length checked (<see cref="WorldNameGenerator.TryTrimGivenName"/>).
        /// A layout that the config doesn't have is refused.
        /// <code>
        /// Usage:  POST /api/worlds
        /// Test:   curl -X POST http://localhost:5550/api/worlds -H "Content-Type: application/json" -d '{"name":"Fernhollow","layoutId":"Meadow"}'
        /// </code>
        /// </summary>
        [HttpPost("worlds")]
        [RequirePermission(GamePermissions.ApiWorldsCreate)]
        public async Task<ActionResult<CreateWorldResponse>> CreateWorld([FromBody] CreateWorldRequest request)
        {
            string name = WorldNameGenerator.TryTrimGivenName(request?.Name, out string nameError);
            if (nameError != null)
                throw new MetaplayHttpException(400, "Invalid name.", nameError);

            // The layout id is matched by its string rather than parsed, so that whatever is sent is only ever compared to the config's
            // ids.
            SharedGameConfig config         = GetActiveSharedConfig();
            string           layoutIdString = request?.LayoutId?.Trim();
            MapLayoutId      layoutId       = null;
            if (!string.IsNullOrEmpty(layoutIdString))
            {
                layoutId = config.MapLayouts.Keys.FirstOrDefault(id => id.Value == layoutIdString);
                if (layoutId == null)
                    throw new MetaplayHttpException(400, "Unknown layout.", $"There is no map layout '{layoutIdString}' in the game config. The layouts are: {string.Join(", ", config.MapLayouts.Keys)}.");
            }

            CreatedWorld created = await WorldCreation.CreateWorldAsync(this, config, name: name, layoutId: layoutId);

            // The world exists from here on.
            // If the audit log write fails, the request fails with it although the world was made, so an operator who retries makes a
            // second world.
            await WriteAuditLogEventAsync(new WorldEventBuilder(created.WorldId, new WorldEventCreated(created.Name, created.LayoutId.Value)));

            return new CreateWorldResponse { WorldId = created.WorldId.ToString(), Name = created.Name, LayoutId = created.LayoutId.Value };
        }

        /// <summary>
        /// Renames a world.
        /// The new name is trimmed and checked by <see cref="TryTrimNewName"/>, as <see cref="ValidateWorldName"/> checks it.
        /// <para>
        /// The world is asked to rename itself, which starts it if it isn't running.
        /// It answers once it has saved the new name, so when this returns, the world's row has the new name, and the world lists, which
        /// are read from the rows, show it from their next read.
        /// The players in the world see the new name at once.
        /// The copies of the name that players keep, for the text shown while their belongings come back and while they rejoin the
        /// world, catch up at their next check-in.
        /// </para>
        /// <para>
        /// A name that the world already has changes nothing, and writes no audit log event.
        /// </para>
        /// <code>
        /// Usage:  POST /api/worlds/{worldId}/name
        /// Test:   curl -X POST http://localhost:5550/api/worlds/World:0123456789/name -H "Content-Type: application/json" -d '{"name":"Mossvale"}'
        /// </code>
        /// </summary>
        [HttpPost("worlds/{worldIdStr}/name")]
        [RequirePermission(GamePermissions.ApiWorldsEdit)]
        public async Task<ActionResult<RenameWorldResponse>> RenameWorld(string worldIdStr, [FromBody] RenameWorldRequest request)
        {
            (EntityId worldId, PersistedWorld _) = await RequireWorldAsync(worldIdStr);

            string name = TryTrimNewName(request?.Name, out string nameError);
            if (nameError != null)
                throw new MetaplayHttpException(400, "Invalid name.", nameError);

            InternalWorldRenameResponse response = await EntityAskAsync(worldId, new InternalWorldRenameRequest(name));
            if (response.Refusal != null)
                throw new MetaplayHttpException(400, "Invalid name.", response.Refusal);
            if (response.OldName != name)
                await WriteAuditLogEventAsync(new WorldEventBuilder(worldId, new WorldEventRenamed(response.OldName, name)));

            return new RenameWorldResponse { WorldId = worldId.ToString(), OldName = response.OldName, Name = name };
        }

        /// <summary>
        /// Checks a new name for a world, with the same check as the rename, without renaming the world.
        /// The dashboard's rename checks the name with this as the operator types it.
        /// <code>
        /// Usage:  POST /api/worlds/{worldId}/validateName
        /// Test:   curl -X POST http://localhost:5550/api/worlds/World:0123456789/validateName -H "Content-Type: application/json" -d '{"name":"Mossvale"}'
        /// </code>
        /// </summary>
        [HttpPost("worlds/{worldIdStr}/validateName")]
        [RequirePermission(GamePermissions.ApiWorldsEdit)]
        public async Task<ActionResult<ValidateWorldNameResponse>> ValidateWorldName(string worldIdStr, [FromBody] RenameWorldRequest request)
        {
            await RequireWorldAsync(worldIdStr);
            TryTrimNewName(request?.Name, out string nameError);
            return new ValidateWorldNameResponse { NameWasValid = nameError == null, Reason = nameError };
        }

        /// <summary>
        /// Trims a world's new name and checks it, for the rename and for its check as the operator types.
        /// The name follows the same rules as a name given to a new world (<see cref="WorldNameGenerator.TryTrimGivenName"/>), and it
        /// can't be empty.
        /// Returns the trimmed name, or null with <paramref name="error"/> set to say why the name is refused.
        /// </summary>
        static string TryTrimNewName(string input, out string error)
        {
            string name = WorldNameGenerator.TryTrimGivenName(input, out error);
            // A new world without a name gets a generated one, but a world that is renamed must be given one.
            if (error == null && name == null)
                error = "A world must have a name.";
            return name;
        }

        static WorldListItem ToListItem(WorldSummary summary, int defaultPlayerLimit, MetaTime now) => new WorldListItem
        {
            WorldId             = summary.WorldId.ToString(),
            Name                = summary.Name,
            LayoutId            = summary.LayoutId.Value,
            PlayersOnline       = WorldList.GetPlayersOnline(summary, now),
            PlayerLimit         = WorldList.GetPlayerLimit(summary, defaultPlayerLimit),
            PlayerLimitOverride = summary.PlayerLimitOverride,
            AllotmentCount      = summary.AllotmentCount,
            VacantAllotments    = summary.VacantAllotments,
            IsRunning           = WorldList.IsRunning(summary, now),
            LastUpdatedAt       = summary.WrittenAt.ToDateTime(),
        };
    }
}
