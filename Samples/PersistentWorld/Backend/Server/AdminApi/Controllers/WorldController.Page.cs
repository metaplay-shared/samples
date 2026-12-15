using Game.Logic;
using Game.Server.World;
using Metaplay.Cloud.Entity;
using Metaplay.Cloud.Persistence;
using Metaplay.Core;
using Metaplay.Core.Math;
using Metaplay.Server.AdminApi.Controllers;
using Metaplay.Server.WebApi;
using Microsoft.AspNetCore.Mvc;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Game.Server.AdminApi.Controllers
{
    /// <summary>
    /// What a world's dashboard page shows (<see cref="GetWorld"/>), which the page polls: what the world itself says about itself, its
    /// map, its treasure and its chat.
    /// The page reads the world's layout from the game config, through the SDK's game data.
    /// </summary>
    public partial class WorldController
    {
        /// <summary>
        /// How long a request for a world's page keeps the world running after it.
        /// This is longer than the dashboard's 5 seconds between polls, so that an open page doesn't make the world stop and start again.
        /// The SDK keeps an entity awake for as long after a dashboard poll of its state.
        /// </summary>
        static readonly MetaDuration PagePollKeepAwake = MetaDuration.FromSeconds(15);

        /// <summary>One allotment of a world, and who owns it.</summary>
        public class WorldAllotmentItem
        {
            /// <summary>The allotment's label, as the layout writes it (case-sensitive), by which <see cref="MapLayoutInfo.TileAllotments"/> names it.</summary>
            public string    Label     { get; init; }
            public int       NumTiles  { get; init; }

            /// <summary>The owner's player id, or null while the allotment is vacant.</summary>
            public string    OwnerId   { get; init; }

            /// <summary>The owner's name as the world last saw it, or null while vacant.</summary>
            public string    OwnerName { get; init; }

            /// <summary>When the owner bought it, or null while vacant.</summary>
            public DateTime? BoughtAt  { get; init; }

            /// <summary>How many crops grow on it.</summary>
            public int       NumCrops  { get; init; }
        }

        /// <summary>A player's character in a world, and the tile it is on.</summary>
        public class WorldCharacterItem
        {
            public string PlayerId { get; init; }
            public string Name     { get; init; }
            public int    X        { get; init; }
            public int    Y        { get; init; }

            /// <summary>Whether the player's client is disconnected or paused.</summary>
            public bool   IsAway   { get; init; }
            public bool   IsMoving { get; init; }
        }

        /// <summary>A stack of items on the ground.</summary>
        public class GroundStackItem
        {
            public int       Id            { get; init; }
            public int       X             { get; init; }
            public int       Y             { get; init; }
            public string    ItemId        { get; init; }
            public string    Name          { get; init; }
            public string    Icon          { get; init; }
            public int       Count         { get; init; }
            public string    DroppedBy     { get; init; }

            /// <summary>
            /// The name of the player who dropped the stack, if the world knows it from a character present or an allotment the player
            /// owns; otherwise null.
            /// </summary>
            public string    DroppedByName { get; init; }

            /// <summary>When the stack expires, or null on an owned allotment, where it never does.</summary>
            public DateTime? ExpiresAt     { get; init; }
        }

        /// <summary>A crop growing on an allotment.</summary>
        public class CropItem
        {
            public int      X         { get; init; }
            public int      Y         { get; init; }
            public string   SeedId    { get; init; }

            /// <summary>
            /// What the crop is harvested into.
            /// The produce also names the crop: <see cref="Name"/> and <see cref="Icon"/> are the produce's.
            /// </summary>
            public string   ProduceId { get; init; }
            public string   Name      { get; init; }
            public string   Icon      { get; init; }

            /// <summary>
            /// The crop's growth stage (<see cref="Crop.StageAt"/>), from 0 up to <see cref="WorldDetails.RipeStage"/>, when it is ripe.
            /// </summary>
            public int      Stage     { get; init; }
            public bool     IsRipe    { get; init; }
            public string   PlantedBy { get; init; }
            public DateTime PlantedAt { get; init; }
            public DateTime RipeAt    { get; init; }
        }

        /// <summary>One chat message, as the dashboard shows it.</summary>
        public class ChatMessageItem
        {
            /// <summary>The message's number in the world's chat, from 1 each time the world starts.</summary>
            public int      Id           { get; init; }

            /// <summary>The sender's player id, or null for a line the world adds itself (<see cref="IsSystemLine"/>).</summary>
            public string   SenderId     { get; init; }

            /// <summary>The sender's name when they sent it, or null for a line the world adds itself.</summary>
            public string   SenderName   { get; init; }
            public string   Text         { get; init; }

            /// <summary>When the world took it.</summary>
            public DateTime SentAt       { get; init; }

            /// <summary>Whether the world added this line itself, such as who found a treasure, rather than a player sending it.</summary>
            public bool     IsSystemLine { get; init; }
        }

        /// <summary>
        /// A world's recent chat: the messages that the world keeps (<see cref="WorldModel.Chat"/>).
        /// Chat isn't saved, so it has none from before the world last started.
        /// </summary>
        public class WorldChat
        {
            /// <summary>How many of its most recent messages a world keeps.</summary>
            public int                   RecentMessages { get; init; }

            /// <summary>The messages, oldest first.</summary>
            public List<ChatMessageItem> Messages       { get; init; }
        }

        /// <summary>
        /// Everything that a world's page shows apart from its layout: what the world says about itself, its map, its treasure and its
        /// chat.
        /// Only the creation time, and the last save before the world started, come from its database row instead.
        /// </summary>
        public class WorldDetails
        {
            public string                   WorldId             { get; init; }
            public string                   Name                { get; init; }
            public string                   LayoutId            { get; init; }

            /// <summary>The most players that the world holds at once: its own limit, or the configured one.</summary>
            public int                      PlayerLimit         { get; init; }

            /// <summary>The world's own player limit, or 0 if it uses the configured one.</summary>
            public int                      PlayerLimitOverride { get; init; }

            /// <summary>When the world was created.</summary>
            public DateTime                 CreatedAt           { get; init; }

            /// <summary>
            /// When the world last saved: its own last save since it started, or, before that, the last save in its row.
            /// </summary>
            public DateTime                 LastSavedAt         { get; init; }

            /// <summary>Every allotment of the world's layout, in the layout's order, with its owner.</summary>
            public List<WorldAllotmentItem> Allotments          { get; init; }

            /// <summary>The characters in the world, by name.</summary>
            public List<WorldCharacterItem> Characters          { get; init; }

            /// <summary>The stacks on the ground that haven't expired.</summary>
            public List<GroundStackItem>    GroundStacks        { get; init; }
            public List<CropItem>           Crops               { get; init; }

            /// <summary>
            /// The stage of a ripe crop, which is also the number of growing stages (<see cref="GlobalConfig.CropGrowingStages"/>), from
            /// the active game config.
            /// </summary>
            public int                      RipeStage           { get; init; }
            public TreasureView             Treasure            { get; init; }
            public WorldChat                Chat                { get; init; }
        }

        /// <summary>
        /// Returns everything that the world's page shows apart from its layout: what the world says about itself, its map, its
        /// treasure and its chat.
        /// The world is asked, which starts it if it isn't running, and it keeps running for a while after (<see cref="PagePollKeepAwake"/>).
        /// A world that can't start fails the request.
        /// <code>
        /// Usage:  GET /api/worlds/{worldId}
        /// Test:   curl http://localhost:5550/api/worlds/World:0123456789
        /// </code>
        /// </summary>
        [HttpGet("worlds/{worldIdStr}")]
        [RequirePermission(GamePermissions.ApiWorldsView)]
        public async Task<ActionResult<WorldDetails>> GetWorld(string worldIdStr)
        {
            (EntityId worldId, PersistedWorld row) = await RequireWorldAsync(worldIdStr);
            InternalWorldDashboardResponse world = await EntityAskAsync(worldId, new InternalWorldDashboardRequest());
            ApiBridge.CastMessage(worldId, new EntityStayAwake(PagePollKeepAwake));

            SharedGameConfig config = GetActiveSharedConfig();
            WorldMapState    state  = world.Map;
            MapLayoutInfo    layout = RequireLayout(worldId, state.LayoutId, config);

            // Names for the players the world knows of, to name who dropped a stack.
            Dictionary<EntityId, string> knownNames = new Dictionary<EntityId, string>();
            foreach ((AllotmentId _, AllotmentOwnership ownership) in state.AllotmentOwners)
                knownNames[ownership.Owner] = ownership.OwnerName;
            foreach (WorldMapCharacter character in state.Characters)
                knownNames[character.PlayerId] = character.Name;

            return new WorldDetails
            {
                WorldId             = worldId.ToString(),
                Name                = world.Name,
                LayoutId            = state.LayoutId.Value,
                PlayerLimit         = world.PlayerLimit,
                PlayerLimitOverride = world.PlayerLimitOverride,
                CreatedAt           = DateTime.SpecifyKind(row.CreatedAt, DateTimeKind.Utc),
                LastSavedAt         = world.LastSavedAt?.ToDateTime() ?? DateTime.SpecifyKind(row.PersistedAt, DateTimeKind.Utc),
                Allotments          = ToAllotmentItems(state, layout),
                Characters          = state.Characters
                    .Select(character => new WorldCharacterItem
                    {
                        PlayerId = character.PlayerId.ToString(),
                        Name     = character.Name,
                        X        = character.Tile.X,
                        Y        = character.Tile.Y,
                        IsAway   = character.IsAway,
                        IsMoving = character.IsMoving,
                    })
                    .OrderBy(character => character.Name, StringComparer.OrdinalIgnoreCase)
                    .ToList(),
                GroundStacks        = state.GroundStacks
                    .Select(stack =>
                    {
                        ItemInfo info = config.Items.GetValueOrDefault(stack.Type);
                        return new GroundStackItem
                        {
                            Id            = stack.Id,
                            X             = stack.Tile.X,
                            Y             = stack.Tile.Y,
                            ItemId        = stack.Type.Value,
                            Name          = info?.DisplayName ?? stack.Type.Value,
                            Icon          = info?.Icon ?? "",
                            Count         = stack.Count,
                            DroppedBy     = stack.DroppedBy.ToString(),
                            DroppedByName = knownNames.GetValueOrDefault(stack.DroppedBy),
                            ExpiresAt     = stack.ExpiresAt?.ToDateTime(),
                        };
                    })
                    .ToList(),
                Crops               = state.Crops
                    .Select(crop =>
                    {
                        ItemInfo produce = config.Items.GetValueOrDefault(crop.Produce);
                        return new CropItem
                        {
                            X         = crop.Tile.X,
                            Y         = crop.Tile.Y,
                            SeedId    = crop.Seed.Value,
                            ProduceId = crop.Produce.Value,
                            Name      = produce?.DisplayName ?? crop.Produce.Value,
                            Icon      = produce?.Icon ?? "",
                            Stage     = crop.StageAt(config, state.At),
                            IsRipe    = crop.IsRipe(state.At),
                            PlantedBy = crop.PlantedBy.ToString(),
                            PlantedAt = crop.PlantedAt.ToDateTime(),
                            RipeAt    = crop.RipeAt.ToDateTime(),
                        };
                    })
                    .ToList(),
                RipeStage           = config.Global.CropGrowingStages,
                Treasure            = ToView(state.Treasure),
                Chat                = new WorldChat
                {
                    RecentMessages = world.ChatRecentMessages,
                    Messages       = world.ChatMessages.Select(ToChatItem).ToList(),
                },
            };
        }

        /// <summary>Returns the layout <paramref name="layoutId"/> from <paramref name="config"/>, or fails with 500 if the config doesn't have it.</summary>
        static MapLayoutInfo RequireLayout(EntityId worldId, MapLayoutId layoutId, SharedGameConfig config)
        {
            if (layoutId == null || !config.MapLayouts.TryGetValue(layoutId, out MapLayoutInfo layout))
                throw new MetaplayHttpException(500, "No layout.", $"World {worldId} has layout '{layoutId}', which the active game config doesn't have.");
            return layout;
        }

        /// <summary>
        /// Returns every allotment of <paramref name="layout"/>, in its order, with its owner and how many crops grow on it, from
        /// <paramref name="state"/>.
        /// </summary>
        static List<WorldAllotmentItem> ToAllotmentItems(WorldMapState state, MapLayoutInfo layout)
        {
            Dictionary<AllotmentId, int> cropCounts = new Dictionary<AllotmentId, int>();
            foreach (Crop crop in state.Crops)
            {
                AllotmentId allotment = layout.TryGetAllotmentAt(crop.Tile);
                if (allotment != null)
                    cropCounts[allotment] = cropCounts.GetValueOrDefault(allotment) + 1;
            }
            return layout.AllotmentIds
                .Select(allotmentId =>
                {
                    AllotmentOwnership ownership = state.AllotmentOwners.TryGetValue(allotmentId, out AllotmentOwnership found) ? found : null;
                    return new WorldAllotmentItem
                    {
                        Label     = allotmentId.Value,
                        NumTiles  = layout.CountAllotmentTiles(allotmentId),
                        OwnerId   = ownership?.Owner.ToString(),
                        OwnerName = ownership?.OwnerName,
                        BoughtAt  = ownership?.BoughtAt.ToDateTime(),
                        NumCrops  = cropCounts.GetValueOrDefault(allotmentId),
                    };
                })
                .ToList();
        }

        static ChatMessageItem ToChatItem(WorldChatMessage message) => new ChatMessageItem
        {
            Id           = message.Id,
            SenderId     = message.IsSystemLine ? null : message.Sender.ToString(),
            SenderName   = message.IsSystemLine ? null : message.SenderName,
            Text         = message.Text,
            SentAt       = message.SentAt.ToDateTime(),
            IsSystemLine = message.IsSystemLine,
        };
    }
}
