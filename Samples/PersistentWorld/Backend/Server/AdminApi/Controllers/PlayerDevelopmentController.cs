using Game.Server.Player;
using Metaplay.Cloud.Application;
using Metaplay.Cloud.RuntimeOptions;
using Metaplay.Core;
using Metaplay.Server.AdminApi.Controllers;
using Metaplay.Server.WebApi;
using Microsoft.AspNetCore.Mvc;
using System.Threading.Tasks;

namespace Game.Server.AdminApi.Controllers
{
    /// <summary>
    /// The test hooks on a player's actor, for the E2E tests of custody's deliveries:
    /// <list type="bullet">
    /// <item>refusing the check-outs delivered to the player, as a player's actor that can't be reached would
    /// (<see cref="SetCheckOutRefusal"/>), so that a test can see a world deliver its check-out again;</item>
    /// <item>crashing the player's actor, with no final save (<see cref="Crash"/>), so that a test can see what a crash right after
    /// a delivery does.</item>
    /// </list>
    /// They take a permission of their own, and are refused where the environment's development features are off, as the world's test
    /// hooks are (<see cref="WorldDevelopmentController"/>).
    /// </summary>
    public class PlayerDevelopmentController : GameAdminApiController
    {
        /// <summary>How many of the next check-outs delivered to the player its actor should refuse (<see cref="SetCheckOutRefusal"/>).</summary>
        public class CheckOutRefusalRequest
        {
            public int Count { get; set; }
        }

        /// <summary>
        /// How many more check-outs the player's actor will refuse, and how many it has refused since it was last asked to
        /// (<see cref="InternalPlayerDevRefuseCheckOutsResponse"/>).
        /// </summary>
        public class CheckOutRefusalView
        {
            public int Remaining  { get; init; }
            public int NumRefused { get; init; }
        }

        /// <summary>
        /// For testing: the player's actor refuses the next <c>count</c> check-outs delivered to it, without deciding them, as a player's
        /// actor that can't be reached would.
        /// A world whose delivery is refused delivers its check-out again at its next periodic retry, so a test can see the retries.
        /// The request replaces any earlier one, and a count of 0 ends it.
        /// It keeps the player's actor running until it is ended, or for 5 minutes at most, when it lapses.
        /// Refused with 403 where the environment's development features are off.
        /// <code>
        /// Usage:  POST /api/players/{playerId}/development/checkOutRefusal
        /// Test:   curl -X POST http://localhost:5550/api/players/Player:0123456789/development/checkOutRefusal -H "Content-Type: application/json" -d '{"count":2}'
        /// </code>
        /// </summary>
        [HttpPost("players/{playerIdStr}/development/checkOutRefusal")]
        [RequirePermission(GamePermissions.ApiPlayersDevelopment)]
        public async Task<ActionResult<CheckOutRefusalView>> SetCheckOutRefusal(string playerIdStr, [FromBody] CheckOutRefusalRequest request)
        {
            if (request == null || request.Count < 0)
                throw new MetaplayHttpException(400, "Invalid count.", "Say how many check-outs to refuse, 0 or more: {\"count\":2}.");
            return await AskCheckOutRefusalAsync(playerIdStr, request.Count);
        }

        /// <summary>
        /// For testing: returns how many more check-outs the player's actor will refuse, and how many it has refused since it was last
        /// asked to (<see cref="SetCheckOutRefusal"/>).
        /// <code>
        /// Usage:  GET /api/players/{playerId}/development/checkOutRefusal
        /// </code>
        /// </summary>
        [HttpGet("players/{playerIdStr}/development/checkOutRefusal")]
        [RequirePermission(GamePermissions.ApiPlayersDevelopment)]
        public async Task<ActionResult<CheckOutRefusalView>> GetCheckOutRefusal(string playerIdStr) => await AskCheckOutRefusalAsync(playerIdStr, count: null);

        async Task<CheckOutRefusalView> AskCheckOutRefusalAsync(string playerIdStr, int? count)
        {
            RequireDevelopmentFeatures("Refusing a player's check-outs");
            EntityId playerId = await ParsePlayerIdStrAndCheckForExistenceAsync(playerIdStr);
            InternalPlayerDevRefuseCheckOutsResponse response = await EntityAskAsync(playerId, new InternalPlayerDevRefuseCheckOutsRequest(count));
            if (response.Refusal != null)
                throw new MetaplayHttpException(409, "Not changed.", response.Refusal);
            return new CheckOutRefusalView { Remaining = response.Remaining, NumRefused = response.NumRefused };
        }

        /// <summary>
        /// For testing: crashes the player's actor, as an unexpected error would, with no final save.
        /// The player's session ends, and the actor's next start, which the next message for it brings, is from its last save.
        /// The answer comes as the actor crashes, a moment before it has stopped.
        /// Refused with 403 where the environment's development features are off.
        /// <code>
        /// Usage:  POST /api/players/{playerId}/development/crash
        /// Test:   curl -X POST http://localhost:5550/api/players/Player:0123456789/development/crash
        /// </code>
        /// </summary>
        [HttpPost("players/{playerIdStr}/development/crash")]
        [RequirePermission(GamePermissions.ApiPlayersDevelopment)]
        public async Task<IActionResult> Crash(string playerIdStr)
        {
            RequireDevelopmentFeatures("Crashing a player's actor");
            EntityId playerId = await ParsePlayerIdStrAndCheckForExistenceAsync(playerIdStr);
            InternalPlayerDevCrashResponse response = await EntityAskAsync(playerId, new InternalPlayerDevCrashRequest());
            if (response.Refusal != null)
                throw new MetaplayHttpException(409, "Not crashed.", response.Refusal);
            return NoContent();
        }

        static void RequireDevelopmentFeatures(string what)
        {
            if (!RuntimeOptionsRegistry.Instance.GetCurrent<EnvironmentOptions>().EnableDevelopmentFeatures)
                throw new MetaplayHttpException(403, "Development features are off.", $"{what} is a development feature, and Environment:EnableDevelopmentFeatures is false in this environment.");
        }
    }
}
