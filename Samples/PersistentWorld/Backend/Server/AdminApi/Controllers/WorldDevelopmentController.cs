using Game.Server.World;
using Metaplay.Cloud.Application;
using Metaplay.Cloud.Persistence;
using Metaplay.Cloud.RuntimeOptions;
using Metaplay.Core;
using Metaplay.Server.AdminApi.Controllers;
using Metaplay.Server.WebApi;
using Microsoft.AspNetCore.Mvc;
using System;
using System.Threading.Tasks;

namespace Game.Server.AdminApi.Controllers
{
    /// <summary>
    /// The development tools for a world, which take a permission of their own.
    /// The test hooks hold a world's check-outs back (<see cref="SetCheckOutHold"/>), refuse the check-ins delivered to a world
    /// (<see cref="SetCheckInRefusal"/>), remove a world's row along with the players' belongings that it has in custody
    /// (<see cref="RemoveRow"/>), and crash a world's actor (<see cref="Crash"/>).
    /// They are refused where the environment's development features are off.
    /// The runtime option that turns them on, <c>Environment:EnableDevelopmentFeatures</c>, is on in local and development environments,
    /// and the game keeps it on in Develop.
    /// </summary>
    public class WorldDevelopmentController : WorldControllerBase
    {
        /// <summary>Whether to hold the world's check-outs back (true) or let them go again (false).</summary>
        public class CheckOutHoldRequest
        {
            public bool Hold { get; set; }
        }

        /// <summary>
        /// Whether the world's check-outs are held back, and how many it has held back since they were last held
        /// (<see cref="InternalWorldDevCheckOutHoldResponse"/>).
        /// </summary>
        public class CheckOutHoldView
        {
            public bool IsHeld      { get; init; }
            public int  NumHeldBack { get; init; }
        }

        /// <summary>
        /// For testing: holds the world's check-outs back, or lets them go again.
        /// While the check-outs are held, the world gives no player's belongings back, just like a world that can't start, so that a test
        /// can see what such a player sees.
        /// Letting them go gives back at once the belongings in custody of players who aren't there.
        /// The hold lasts until it is let go or the world's actor stops, and it keeps the actor from stopping for 5 minutes at most.
        /// The world is started if it isn't running.
        /// Refused with 403 where the environment's development features are off.
        /// <code>
        /// Usage:  POST /api/worlds/{worldId}/development/checkOutHold
        /// Test:   curl -X POST http://localhost:5550/api/worlds/World:0123456789/development/checkOutHold -H "Content-Type: application/json" -d '{"hold":true}'
        /// </code>
        /// </summary>
        [HttpPost("worlds/{worldIdStr}/development/checkOutHold")]
        [RequirePermission(GamePermissions.ApiWorldsDevelopment)]
        public async Task<ActionResult<CheckOutHoldView>> SetCheckOutHold(string worldIdStr, [FromBody] CheckOutHoldRequest request)
        {
            if (request == null)
                throw new MetaplayHttpException(400, "Missing body.", "Say whether to hold the world's check-outs: {\"hold\":true} or {\"hold\":false}.");
            return await AskCheckOutHoldAsync(worldIdStr, request.Hold);
        }

        /// <summary>
        /// For testing: returns whether the world's check-outs are held back, and how many it has held back since they were last held
        /// (<see cref="SetCheckOutHold"/>).
        /// <code>
        /// Usage:  GET /api/worlds/{worldId}/development/checkOutHold
        /// </code>
        /// </summary>
        [HttpGet("worlds/{worldIdStr}/development/checkOutHold")]
        [RequirePermission(GamePermissions.ApiWorldsDevelopment)]
        public async Task<ActionResult<CheckOutHoldView>> GetCheckOutHold(string worldIdStr) => await AskCheckOutHoldAsync(worldIdStr, hold: null);

        async Task<CheckOutHoldView> AskCheckOutHoldAsync(string worldIdStr, bool? hold)
        {
            if (!DevelopmentFeaturesEnabled)
                throw new MetaplayHttpException(403, "Development features are off.", "Holding a world's check-outs is a development feature, and Environment:EnableDevelopmentFeatures is false in this environment.");
            (EntityId worldId, PersistedWorld _) = await RequireWorldAsync(worldIdStr);
            InternalWorldDevCheckOutHoldResponse response = await EntityAskAsync(worldId, new InternalWorldDevCheckOutHoldRequest(hold));
            if (response.Refusal != null)
                throw new MetaplayHttpException(409, "Not changed.", response.Refusal);
            return new CheckOutHoldView { IsHeld = response.IsHeld, NumHeldBack = response.NumHeldBack };
        }

        /// <summary>How many of the next check-ins delivered to the world it should refuse (<see cref="SetCheckInRefusal"/>).</summary>
        public class CheckInRefusalRequest
        {
            public int Count { get; set; }
        }

        /// <summary>
        /// How many more check-ins the world will refuse, and how many it has refused since it was last asked to
        /// (<see cref="InternalWorldDevRefuseCheckInsResponse"/>).
        /// </summary>
        public class CheckInRefusalView
        {
            public int Remaining  { get; init; }
            public int NumRefused { get; init; }
        }

        /// <summary>
        /// For testing: the world refuses the next <c>count</c> check-ins delivered to it, without deciding them, as a world that can't be
        /// reached would.
        /// A player's actor whose delivery is refused delivers its check-in again at its next periodic retry, so a test can see the retries.
        /// The request replaces any earlier one, and a count of 0 ends it.
        /// It keeps the world running until it is ended, or for 5 minutes at most, when it lapses.
        /// The world is started if it isn't running.
        /// Refused with 403 where the environment's development features are off.
        /// <code>
        /// Usage:  POST /api/worlds/{worldId}/development/checkInRefusal
        /// Test:   curl -X POST http://localhost:5550/api/worlds/World:0123456789/development/checkInRefusal -H "Content-Type: application/json" -d '{"count":2}'
        /// </code>
        /// </summary>
        [HttpPost("worlds/{worldIdStr}/development/checkInRefusal")]
        [RequirePermission(GamePermissions.ApiWorldsDevelopment)]
        public async Task<ActionResult<CheckInRefusalView>> SetCheckInRefusal(string worldIdStr, [FromBody] CheckInRefusalRequest request)
        {
            if (request == null || request.Count < 0)
                throw new MetaplayHttpException(400, "Invalid count.", "Say how many check-ins to refuse, 0 or more: {\"count\":2}.");
            return await AskCheckInRefusalAsync(worldIdStr, request.Count);
        }

        /// <summary>
        /// For testing: returns how many more check-ins the world will refuse, and how many it has refused since it was last asked to
        /// (<see cref="SetCheckInRefusal"/>).
        /// <code>
        /// Usage:  GET /api/worlds/{worldId}/development/checkInRefusal
        /// </code>
        /// </summary>
        [HttpGet("worlds/{worldIdStr}/development/checkInRefusal")]
        [RequirePermission(GamePermissions.ApiWorldsDevelopment)]
        public async Task<ActionResult<CheckInRefusalView>> GetCheckInRefusal(string worldIdStr) => await AskCheckInRefusalAsync(worldIdStr, count: null);

        async Task<CheckInRefusalView> AskCheckInRefusalAsync(string worldIdStr, int? count)
        {
            if (!DevelopmentFeaturesEnabled)
                throw new MetaplayHttpException(403, "Development features are off.", "Refusing a world's check-ins is a development feature, and Environment:EnableDevelopmentFeatures is false in this environment.");
            (EntityId worldId, PersistedWorld _) = await RequireWorldAsync(worldIdStr);
            InternalWorldDevRefuseCheckInsResponse response = await EntityAskAsync(worldId, new InternalWorldDevRefuseCheckInsRequest(count));
            if (response.Refusal != null)
                throw new MetaplayHttpException(409, "Not changed.", response.Refusal);
            return new CheckInRefusalView { Remaining = response.Remaining, NumRefused = response.NumRefused };
        }

        /// <summary>What went with a world's row (<see cref="RemoveRow"/>): how many players' belongings it had in custody.</summary>
        public class RemoveRowView
        {
            public int NumInCustody { get; init; }
        }

        /// <summary>How long <see cref="RemoveRow"/> waits for the world to stop and delete its row.</summary>
        static readonly TimeSpan RemoveRowTimeout = TimeSpan.FromSeconds(15);

        /// <summary>
        /// For testing: removes the world's database row, as if someone deleted it by hand, along with the players' belongings that it
        /// has in custody, which it doesn't give back.
        /// That lets a test see what a player sees whose belongings such a world has in custody: the leaving screen stays until the
        /// operator's release (<c>POST /api/players/{id}/custody/release</c>) gives them back.
        /// The world stops and deletes its row as it does, and the answer comes once the row is gone.
        /// Refused with 409 while players have sessions in the world, their characters there or still waiting for their check-ins, and
        /// with 403 where the environment's development features are off.
        /// <code>
        /// Usage:  POST /api/worlds/{worldId}/development/removeRow
        /// Test:   curl -X POST http://localhost:5550/api/worlds/World:0123456789/development/removeRow
        /// </code>
        /// </summary>
        [HttpPost("worlds/{worldIdStr}/development/removeRow")]
        [RequirePermission(GamePermissions.ApiWorldsDevelopment)]
        public async Task<ActionResult<RemoveRowView>> RemoveRow(string worldIdStr)
        {
            if (!DevelopmentFeaturesEnabled)
                throw new MetaplayHttpException(403, "Development features are off.", "Removing a world's row is a development feature, and Environment:EnableDevelopmentFeatures is false in this environment.");
            (EntityId worldId, PersistedWorld _) = await RequireWorldAsync(worldIdStr);
            InternalWorldDevRemoveRowResponse response = await EntityAskAsync(worldId, new InternalWorldDevRemoveRowRequest());
            if (response.Refusal != null)
                throw new MetaplayHttpException(409, "Not removed.", response.Refusal);

            DateTime giveUpAt = DateTime.UtcNow + RemoveRowTimeout;
            while (await MetaDatabase.Get(QueryPriority.Normal).TryGetAsync<PersistedWorld>(worldId.ToString()) != null)
            {
                if (DateTime.UtcNow > giveUpAt)
                    throw new MetaplayHttpException(504, "Not removed in time.", $"The world {worldId} is stopping, but its row was still there after {RemoveRowTimeout.TotalSeconds} seconds.");
                await Task.Delay(100);
            }
            return new RemoveRowView { NumInCustody = response.NumInCustody };
        }

        /// <summary>
        /// How many players had sessions in a crashed world, their characters there or still waiting for their check-ins, and how many
        /// players' belongings it had in custody (<see cref="Crash"/>), as its running model had them.
        /// </summary>
        public class CrashView
        {
            public int NumPlayers   { get; init; }
            public int NumInCustody { get; init; }
        }

        /// <summary>
        /// For testing: crashes the world's actor, as an unexpected error would, with no final save, so that a test can see what the
        /// players in it, and those whose belongings it has in custody, go through.
        /// The sessions in the world end, and the world's next start, which the next message for it brings, is from its last save.
        /// The answer comes as the world crashes, a moment before it has stopped.
        /// The world is started if it isn't running.
        /// Refused with 403 where the environment's development features are off.
        /// <code>
        /// Usage:  POST /api/worlds/{worldId}/development/crash
        /// Test:   curl -X POST http://localhost:5550/api/worlds/World:0123456789/development/crash
        /// </code>
        /// </summary>
        [HttpPost("worlds/{worldIdStr}/development/crash")]
        [RequirePermission(GamePermissions.ApiWorldsDevelopment)]
        public async Task<ActionResult<CrashView>> Crash(string worldIdStr)
        {
            if (!DevelopmentFeaturesEnabled)
                throw new MetaplayHttpException(403, "Development features are off.", "Crashing a world is a development feature, and Environment:EnableDevelopmentFeatures is false in this environment.");
            (EntityId worldId, PersistedWorld _) = await RequireWorldAsync(worldIdStr);
            InternalWorldDevCrashResponse response = await EntityAskAsync(worldId, new InternalWorldDevCrashRequest());
            if (response.Refusal != null)
                throw new MetaplayHttpException(409, "Not crashed.", response.Refusal);
            return new CrashView { NumPlayers = response.NumPlayers, NumInCustody = response.NumInCustody };
        }

        static bool DevelopmentFeaturesEnabled => RuntimeOptionsRegistry.Instance.GetCurrent<EnvironmentOptions>().EnableDevelopmentFeatures;
    }
}
