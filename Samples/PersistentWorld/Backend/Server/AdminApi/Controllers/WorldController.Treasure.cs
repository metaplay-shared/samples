using Game.Logic;
using Game.Server.World;
using Metaplay.Cloud.Entity;
using Metaplay.Cloud.Persistence;
using Metaplay.Core;
using Metaplay.Core.Math;
using Metaplay.Core.Model;
using Metaplay.Server.AdminApi.AuditLog;
using Metaplay.Server.AdminApi.Controllers;
using Metaplay.Server.WebApi;
using Microsoft.AspNetCore.Mvc;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using static System.FormattableString;

namespace Game.Server.AdminApi.Controllers
{
    /// <summary>
    /// An operator buried a treasure in a world from the dashboard.
    /// The event doesn't say where, because where it is is what players look for.
    /// </summary>
    [MetaSerializableDerived(GameAuditLogEventCodes.WorldTreasureBuried)]
    public class WorldEventTreasureBuried : WorldEventPayloadBase
    {
        [MetaMember(1)] public int  TreasureId { get; private set; }

        /// <summary>Whether the operator asked for it near a given tile, rather than anywhere.</summary>
        [MetaMember(3)] public bool NearATile  { get; private set; }

        WorldEventTreasureBuried() { }

        public WorldEventTreasureBuried(int treasureId, bool nearATile)
        {
            TreasureId = treasureId;
            NearATile  = nearATile;
        }

        public override string EventTitle => "Treasure buried";
        public override string EventDescription => NearATile
            ? Invariant($"Buried treasure {TreasureId} near a given tile.")
            : Invariant($"Buried treasure {TreasureId}.");
    }

    /// <summary>An operator removed a treasure nobody had found from a world, from the dashboard.</summary>
    [MetaSerializableDerived(GameAuditLogEventCodes.WorldTreasureRemoved)]
    public class WorldEventTreasureRemoved : WorldEventPayloadBase
    {
        [MetaMember(1)] public int TreasureId { get; private set; }

        WorldEventTreasureRemoved() { }

        public WorldEventTreasureRemoved(int treasureId)
        {
            TreasureId = treasureId;
        }

        public override string EventTitle => "Treasure removed";
        public override string EventDescription => Invariant($"Removed treasure {TreasureId}, which nobody had found.");
    }

    /// <summary>An operator set or cleared a world's own treasure interval, from the dashboard.</summary>
    [MetaSerializableDerived(GameAuditLogEventCodes.WorldTreasureIntervalChanged)]
    public class WorldEventTreasureIntervalChanged : WorldEventPayloadBase
    {
        /// <summary>The interval, or null when it was cleared.</summary>
        [MetaMember(1)] public MetaDuration? Interval { get; private set; }

        WorldEventTreasureIntervalChanged() { }

        public WorldEventTreasureIntervalChanged(MetaDuration? interval)
        {
            Interval = interval;
        }

        public override string EventTitle => "Treasure interval changed";
        public override string EventDescription => Interval is MetaDuration interval
            ? $"Set this world's treasure interval to {interval}."
            : "Cleared this world's treasure interval: it uses the one in game config.";
    }

    /// <summary>
    /// The operators' treasure controls, on a world's dashboard page: burying a treasure now, removing one that nobody has found, and
    /// the world's own interval.
    /// Each change is asked of the world, which starts it if it isn't running.
    /// The page reads where the treasure is and what it holds, and when the next one is buried, with the rest of the world's page
    /// (<see cref="WorldDetails.Treasure"/>).
    /// </summary>
    public partial class WorldController
    {
        /// <summary>A tile of the world's map.</summary>
        public class TileItem
        {
            public int X { get; init; }
            public int Y { get; init; }
        }

        /// <summary>One item type a treasure holds, and how many.</summary>
        public class ContentItem
        {
            public string ItemId { get; init; }
            public string Name   { get; init; }
            public string Icon   { get; init; }
            public int    Count  { get; init; }
        }

        /// <summary>A world's treasure, as the dashboard shows it, including what players never see, such as its tile.</summary>
        public class TreasureView
        {
            public bool              IsBuried                { get; init; }
            public int               TreasureId              { get; init; }
            public string            HintLabel               { get; init; }

            /// <summary>The hint as players read it, from the config's text for the label.</summary>
            public string            HintText                { get; init; }

            /// <summary>The part of the world it is in, such as <c>NorthWest</c>.</summary>
            public string            Region                  { get; init; }
            public DateTime?         BuriedAt                { get; init; }
            public TileItem          Tile                    { get; init; }
            public List<ContentItem> Contents                { get; init; }

            /// <summary>
            /// When the next treasure is buried, while none is waiting; null while one is, or before the first one is scheduled.
            /// </summary>
            public DateTime?         NextBurialAt            { get; init; }

            /// <summary>The world's own interval, or null when it uses the configured one.</summary>
            public MetaDuration?     IntervalOverride        { get; init; }

            /// <summary>The configured interval and its spread.</summary>
            public MetaDuration      Interval                { get; init; }
            public MetaDuration      Spread                  { get; init; }

            /// <summary>How many tiles of the world's map a treasure can be buried on.</summary>
            public int               NumCandidates           { get; init; }
        }

        public class BuryRequest
        {
            /// <summary>A tile to bury it as near to as the map allows; null for a random one.</summary>
            public TileItem Near { get; set; }
        }

        public class IntervalRequest
        {
            /// <summary>The world's own interval; null to use the configured one.</summary>
            public MetaDuration? Interval { get; set; }
        }

        /// <summary>
        /// Buries a treasure in the world now, whatever its timer says: at random, or as near to a given tile as the map allows.
        /// Refused while one is waiting to be found.
        /// <code>
        /// Usage:  POST /api/worlds/{worldId}/treasure/bury
        /// Test:   curl -X POST http://localhost:5550/api/worlds/World:0123456789/treasure/bury -H "Content-Type: application/json" -d '{}'
        /// </code>
        /// </summary>
        [HttpPost("worlds/{worldIdStr}/treasure/bury")]
        [RequirePermission(GamePermissions.ApiWorldsEdit)]
        public async Task<ActionResult<TreasureView>> BuryTreasure(string worldIdStr, [FromBody] BuryRequest request)
        {
            (EntityId worldId, PersistedWorld _) = await RequireWorldAsync(worldIdStr);
            IntVector2? near = request?.Near != null ? new IntVector2(request.Near.X, request.Near.Y) : null;
            TreasureStatus status = await AskAsync(worldId, new InternalWorldBuryTreasureRequest(near));
            await WriteAuditLogEventAsync(new WorldEventBuilder(worldId, new WorldEventTreasureBuried(status.TreasureId, nearATile: near != null)));
            return ToView(status);
        }

        /// <summary>
        /// Removes the treasure that nobody has found yet, and starts the timer for the next one.
        /// <code>
        /// Usage:  POST /api/worlds/{worldId}/treasure/remove
        /// </code>
        /// </summary>
        [HttpPost("worlds/{worldIdStr}/treasure/remove")]
        [RequirePermission(GamePermissions.ApiWorldsEdit)]
        public async Task<ActionResult<TreasureView>> RemoveTreasure(string worldIdStr)
        {
            (EntityId worldId, PersistedWorld _) = await RequireWorldAsync(worldIdStr);
            InternalWorldTreasureResponse before = await EntityAskAsync(worldId, new InternalWorldTreasureStatusRequest());
            TreasureStatus status = await AskAsync(worldId, new InternalWorldRemoveTreasureRequest());
            await WriteAuditLogEventAsync(new WorldEventBuilder(worldId, new WorldEventTreasureRemoved(before.Status.TreasureId)));
            return ToView(status);
        }

        /// <summary>
        /// Sets the world's own treasure interval, in place of the configured one, or clears it with null.
        /// The interval is a duration in the admin API's format, <c>d.hh:mm:ss.fffffff</c>.
        /// While no treasure is waiting, the next one is rescheduled from now with the new interval.
        /// <code>
        /// Usage:  POST /api/worlds/{worldId}/treasure/interval
        /// Test:   curl -X POST http://localhost:5550/api/worlds/World:0123456789/treasure/interval -H "Content-Type: application/json" -d '{"interval":"0.00:02:00.0000000"}'
        /// </code>
        /// </summary>
        [HttpPost("worlds/{worldIdStr}/treasure/interval")]
        [RequirePermission(GamePermissions.ApiWorldsEdit)]
        public async Task<ActionResult<TreasureView>> SetTreasureInterval(string worldIdStr, [FromBody] IntervalRequest request)
        {
            (EntityId worldId, PersistedWorld _) = await RequireWorldAsync(worldIdStr);
            MetaDuration  min      = TreasureConfigValidation.MinBurialInterval;
            MetaDuration  max      = TreasureConfigValidation.MaxBurialInterval;
            MetaDuration? interval = request?.Interval;
            // The request is null when its body is missing or isn't valid JSON for it, such as an interval in another format.
            if (request == null || interval < min || interval > max)
                throw new MetaplayHttpException(400, "Invalid interval.", $"The interval must be from {min} to {max}, or null to clear it.");
            TreasureStatus status = await AskAsync(worldId, new InternalWorldSetTreasureIntervalRequest(interval));
            await WriteAuditLogEventAsync(new WorldEventBuilder(worldId, new WorldEventTreasureIntervalChanged(interval)));
            return ToView(status);
        }

        /// <summary>Asks the world for a change, and fails the request with the world's reason if it refused.</summary>
        async Task<TreasureStatus> AskAsync(EntityId worldId, EntityAskRequest<InternalWorldTreasureResponse> request)
        {
            InternalWorldTreasureResponse response = await EntityAskAsync(worldId, request);
            if (response.Refusal != null)
                throw new MetaplayHttpException(409, "Not done.", response.Refusal);
            return response.Status;
        }

        static TreasureView ToView(TreasureStatus status)
        {
            SharedGameConfig config = GetActiveSharedConfig();
            return new TreasureView
            {
                IsBuried                = status.IsBuried,
                TreasureId              = status.TreasureId,
                HintLabel               = status.HintLabel?.Value,
                HintText                = status.HintLabel != null ? config.TreasureHints.GetValueOrDefault(status.HintLabel)?.Text : null,
                Region                  = status.IsBuried ? status.Region.ToString() : null,
                BuriedAt                = status.BuriedAt?.ToDateTime(),
                Tile                    = status.Tile is IntVector2 tile ? new TileItem { X = tile.X, Y = tile.Y } : null,
                Contents                = (status.Contents?.Items ?? new MetaDictionary<ItemTypeId, int>())
                    .Select(entry =>
                    {
                        (ItemTypeId type, int count) = entry;
                        ItemInfo info = config.Items.GetValueOrDefault(type);
                        return new ContentItem { ItemId = type.Value, Name = info?.DisplayName ?? type.Value, Icon = info?.Icon ?? "", Count = count };
                    })
                    .ToList(),
                NextBurialAt            = status.NextBurialAt?.ToDateTime(),
                IntervalOverride        = status.IntervalOverride,
                Interval                = config.Global.TreasureBurialInterval,
                Spread                  = config.Global.TreasureBurialSpread,
                NumCandidates           = status.NumCandidates,
            };
        }
    }
}
