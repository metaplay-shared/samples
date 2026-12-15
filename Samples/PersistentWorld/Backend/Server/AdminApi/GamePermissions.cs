using Metaplay.Core;
using Metaplay.Server.AdminApi;

namespace Game.Server.AdminApi
{
    /// <summary>
    /// The game's own LiveOps Dashboard permissions.
    /// The roles in each <c>[Permission]</c> are the defaults, which a deployment's runtime options can change
    /// (<c>AdminApi:Permissions</c>).
    /// </summary>
    [AdminApiPermissionGroup("Game-specific permissions")]
    public static class GamePermissions
    {
        [MetaDescription("View the worlds: the list and each world's details.")]
        [Permission(DefaultRole.GameAdmin, DefaultRole.GameViewer, DefaultRole.CustomerSupportSenior, DefaultRole.CustomerSupportAgent)]
        public const string ApiWorldsView = "api.worlds.view";

        [MetaDescription("Create worlds.")]
        [Permission(DefaultRole.GameAdmin)]
        public const string ApiWorldsCreate = "api.worlds.create";

        [MetaDescription("Edit worlds, for example rename a world, or bury a treasure in it now.")]
        [Permission(DefaultRole.GameAdmin)]
        public const string ApiWorldsEdit = "api.worlds.edit";

        [MetaDescription("Give back a player's belongings that a world had in custody, when that world no longer exists, from the player's copy of them. Refused while the world exists. This is for abnormal situations only: worlds aren't normally removed.")]
        [Permission(DefaultRole.GameAdmin, DefaultRole.CustomerSupportSenior, DefaultRole.CustomerSupportAgent)]
        public const string ApiPlayersReleaseCustody = "api.players.release_custody";

        [MetaDescription("Development only: the test hooks on a world's actor, which make it hold its check-outs back, refuse the check-ins delivered to it, remove its row or crash. Refused where the environment's development features are off.")]
        [Permission(DefaultRole.GameAdmin)]
        public const string ApiWorldsDevelopment = "api.worlds.development";

        [MetaDescription("Development only: the test hooks on a player's actor, which make it refuse the check-outs delivered to it, or crash it. Refused where the environment's development features are off.")]
        [Permission(DefaultRole.GameAdmin)]
        public const string ApiPlayersDevelopment = "api.players.development";
    }
}
