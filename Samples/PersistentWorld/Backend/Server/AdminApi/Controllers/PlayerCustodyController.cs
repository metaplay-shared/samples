using Game.Server.Custody;
using Metaplay.Core;
using Metaplay.Core.AuditLog;
using Metaplay.Core.Model;
using Metaplay.Server.AdminApi.Controllers;
using Metaplay.Server.WebApi;
using Microsoft.AspNetCore.Mvc;
using System.Threading.Tasks;
using static System.FormattableString;

namespace Game.Server.AdminApi.Controllers
{
    /// <summary>
    /// An operator gave back the player's belongings that a world had in custody, because that world no longer exists
    /// (<see cref="Game.Logic.PlayerReleaseFromCustody"/>).
    /// What came back is the player's own copy of what the world had in custody.
    /// </summary>
    [MetaSerializableDerived(GameAuditLogEventCodes.PlayerReleasedFromCustody)]
    public class PlayerEventReleasedFromCustody : PlayerEventPayloadBase
    {
        /// <summary>The world that had the belongings in custody, which no longer exists.</summary>
        [MetaMember(1)] public EntityId WorldId  { get; private set; }

        /// <summary>The custody token, as text.</summary>
        [MetaMember(2)] public string   Token    { get; private set; }

        /// <summary>What came home, as the player's copy showed it.</summary>
        [MetaMember(3)] public string   Released { get; private set; }

        PlayerEventReleasedFromCustody() { }

        public PlayerEventReleasedFromCustody(EntityId worldId, string token, string released)
        {
            WorldId  = worldId;
            Token    = token;
            Released = released;
        }

        public override string EventTitle => "Belongings in custody released";
        public override string EventDescription => Invariant($"Gave back the player's belongings that {WorldId}, which no longer exists, had in custody ({Token}): {Released}.");
    }

    /// <summary>
    /// The operators' custody tools on a player's dashboard page.
    /// <para>
    /// Under "custody", a world has a player's belongings in custody while they are in it, and gives them back as they leave, or as the
    /// world starts.
    /// A world that no longer exists, because its row is gone, never can.
    /// An operator's "release" then gives the player back what its "mirror" shows: the player's own copy of what the world had in custody,
    /// as of the world's last save (<see cref="Game.Logic.PlayerCustody.BelongingsMirror"/>).
    /// The release is refused while the world exists.
    /// </para>
    /// <para>
    /// The release is meant for abnormal situations only.
    /// Worlds aren't normally removed, so normally a world always gives the belongings back itself.
    /// </para>
    /// <para>
    /// This is a custom endpoint rather than a player dashboard action, because it is the player's actor that looks up whether the
    /// world exists.
    /// </para>
    /// </summary>
    public class PlayerCustodyController : GameAdminApiController
    {
        /// <summary>What a release gave back.</summary>
        public class ReleaseResult
        {
            public string WorldId  { get; init; }
            public string Released { get; init; }
        }

        /// <summary>
        /// Gives back the player's belongings that a world which no longer exists had in custody.
        /// Refused with 409 and the reason, for example while no world has the belongings in custody, while the check-in is still
        /// unanswered, and while the world exists.
        /// <code>
        /// Usage:  POST /api/players/{playerId}/custody/release
        /// Test:   curl -X POST http://localhost:5550/api/players/Player:0123456789/custody/release
        /// </code>
        /// </summary>
        [HttpPost("players/{playerIdStr}/custody/release")]
        [RequirePermission(GamePermissions.ApiPlayersReleaseCustody)]
        public async Task<ActionResult<ReleaseResult>> Release(string playerIdStr)
        {
            EntityId playerId = await ParsePlayerIdStrAndCheckForExistenceAsync(playerIdStr);
            InternalPlayerReleaseFromCustodyResponse response = await EntityAskAsync(playerId, new InternalPlayerReleaseFromCustodyRequest());
            if (response.Refusal != null)
                throw new MetaplayHttpException(409, "Nothing was given back.", response.Refusal);

            await WriteAuditLogEventAsync(new PlayerEventBuilder(playerId, new PlayerEventReleasedFromCustody(response.WorldId, response.Token?.ToString(), response.Released)));
            return new ReleaseResult { WorldId = response.WorldId.ToString(), Released = response.Released };
        }
    }
}
