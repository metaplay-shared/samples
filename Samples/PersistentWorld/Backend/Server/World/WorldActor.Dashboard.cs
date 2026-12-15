using Game.Logic;
using Metaplay.Cloud.Entity;
using Metaplay.Core;
using Metaplay.Core.Math;
using Metaplay.Core.Model;
using Metaplay.Server.MultiplayerEntity.InternalMessages;
using System;
using System.Collections.Generic;

// What the LiveOps Dashboard's world page shows, as the running world answers it.

namespace Game.Server.World
{
    /// <summary>One stack of items on the ground, for the operators' map, with its expiry time worked out.</summary>
    [MetaSerializable]
    public class WorldMapStack
    {
        [MetaMember(1)] public int        Id        { get; private set; }
        [MetaMember(2)] public ItemTypeId Type      { get; private set; }
        [MetaMember(3)] public int        Count     { get; private set; }
        [MetaMember(4)] public IntVector2 Tile      { get; private set; }
        [MetaMember(5)] public EntityId   DroppedBy { get; private set; }

        /// <summary>
        /// When the stack expires (<see cref="GroundItemRules.ExpiresAt"/>),
        /// or null if it lies on an owned allotment, where it never expires.
        /// </summary>
        [MetaMember(6)] public MetaTime?  ExpiresAt { get; private set; }

        WorldMapStack() { }

        public WorldMapStack(GroundItem item, MetaTime? expiresAt)
        {
            Id        = item.Id;
            Type      = item.Type;
            Count     = item.Count;
            Tile      = item.Tile;
            DroppedBy = item.DroppedBy;
            ExpiresAt = expiresAt;
        }
    }

    /// <summary>One character, for the operators' map: whose it is and the tile it is on (<see cref="CharacterPose.Tile"/>).</summary>
    [MetaSerializable]
    public class WorldMapCharacter
    {
        [MetaMember(1)] public EntityId   PlayerId { get; private set; }
        [MetaMember(2)] public string     Name     { get; private set; }
        [MetaMember(3)] public IntVector2 Tile     { get; private set; }
        [MetaMember(4)] public bool       IsAway   { get; private set; }
        [MetaMember(5)] public bool       IsMoving { get; private set; }

        WorldMapCharacter() { }

        public WorldMapCharacter(EntityId playerId, string name, IntVector2 tile, bool isAway, bool isMoving)
        {
            PlayerId = playerId;
            Name     = name;
            Tile     = tile;
            IsAway   = isAway;
            IsMoving = isMoving;
        }
    }

    /// <summary>
    /// Info about a world's map state, for the LiveOps Dashboard:
    /// <list type="bullet">
    /// <item>the stacks on the ground that haven't expired;</item>
    /// <item>the crops;</item>
    /// <item>the characters, and where they are;</item>
    /// <item>who owns each allotment;</item>
    /// <item>the treasure, including its server-only part.</item>
    /// </list>
    /// The layout itself is game config, so it isn't here.
    /// </summary>
    [MetaSerializable]
    public class WorldMapState
    {
        [MetaMember(1)] public MapLayoutId                                     LayoutId        { get; private set; }

        /// <summary>The moment the state is of: the world's time when it answered.</summary>
        [MetaMember(2)] public MetaTime                                        At              { get; private set; }
        [MetaMember(5)] public List<WorldMapCharacter>                         Characters      { get; private set; }
        [MetaMember(7)] public TreasureStatus                                  Treasure        { get; private set; }

        // The stacks, the crops and the allotment owners have the same size limits as the model's collections (WorldModel.GroundItems,
        // Crops and AllotmentOwners).
        [MetaMember(3), MaxCollectionSize(MapLayoutParser.MaxMapTiles)] public List<WorldMapStack>                             GroundStacks    { get; private set; }
        [MetaMember(4), MaxCollectionSize(MapLayoutParser.MaxMapTiles)] public List<Crop>                                      Crops           { get; private set; }
        [MetaMember(6), MaxCollectionSize(MapLayoutParser.MaxMapTiles)] public MetaDictionary<AllotmentId, AllotmentOwnership> AllotmentOwners { get; private set; }

        WorldMapState() { }

        /// <summary>The map state of <paramref name="model"/> at its current time.</summary>
        public static WorldMapState Of(WorldModel model)
        {
            MetaTime      at    = model.CurrentTime;
            WorldMapState state = new WorldMapState
            {
                LayoutId        = model.LayoutId,
                At              = at,
                GroundStacks    = new List<WorldMapStack>(),
                Crops           = new List<Crop>(model.Crops.Values),
                Characters      = new List<WorldMapCharacter>(),
                AllotmentOwners = new MetaDictionary<AllotmentId, AllotmentOwnership>(model.AllotmentOwners),
                Treasure        = TreasureStatus.Of(model),
            };
            foreach (GroundItem item in model.GroundItems.Values)
            {
                if (!GroundItemRules.HasExpired(model, item, at))
                    state.GroundStacks.Add(new WorldMapStack(item, GroundItemRules.ExpiresAt(model, item)));
            }
            foreach ((EntityId playerId, WorldCharacter character) in model.Characters)
            {
                CharacterPose pose = model.GetPose(character, at);
                state.Characters.Add(new WorldMapCharacter(playerId, character.DisplayName, pose.Tile, character.IsAway, pose.IsMoving));
            }
            return state;
        }
    }

    /// <summary>
    /// Asks a world for what the LiveOps Dashboard's world page shows: what the world says about itself, its map state and its recent
    /// chat.
    /// The world answers with <see cref="InternalWorldDashboardResponse"/>.
    /// </summary>
    [MetaMessage(MessageCodes.InternalWorldDashboardRequest, MessageDirection.ServerInternal)]
    public class InternalWorldDashboardRequest : EntityAskRequest<InternalWorldDashboardResponse>
    {
    }

    /// <summary>The world's answer to <see cref="InternalWorldDashboardRequest"/>.</summary>
    [MetaMessage(MessageCodes.InternalWorldDashboardResponse, MessageDirection.ServerInternal)]
    public class InternalWorldDashboardResponse : EntityAskResponse
    {
        public string                 Name                { get; private set; }

        /// <summary>The most players that the world holds at once (<see cref="WorldModel.GetPlayerLimit"/>).</summary>
        public int                    PlayerLimit         { get; private set; }

        /// <summary>The world's own player limit, or 0 (<see cref="WorldModel.PlayerLimitOverride"/>).</summary>
        public int                    PlayerLimitOverride { get; private set; }

        /// <summary>When the world last saved since its actor started, or null if it hasn't saved yet.</summary>
        public MetaTime?              LastSavedAt         { get; private set; }

        public WorldMapState          Map                 { get; private set; }

        /// <summary>The world's recent chat messages, oldest first (<see cref="WorldModel.Chat"/>).</summary>
        public List<WorldChatMessage> ChatMessages        { get; private set; }

        /// <summary>How many chat messages the world keeps (<see cref="GlobalConfig.ChatRecentMessages"/> of its config).</summary>
        public int                    ChatRecentMessages  { get; private set; }

        InternalWorldDashboardResponse() { }

        public InternalWorldDashboardResponse(string name, int playerLimit, int playerLimitOverride, MetaTime? lastSavedAt, WorldMapState map,
            List<WorldChatMessage> chatMessages, int chatRecentMessages)
        {
            Name                = name;
            PlayerLimit         = playerLimit;
            PlayerLimitOverride = playerLimitOverride;
            LastSavedAt         = lastSavedAt;
            Map                 = map;
            ChatMessages        = chatMessages;
            ChatRecentMessages  = chatRecentMessages;
        }
    }

    public sealed partial class WorldActor
    {
        /// <summary>
        /// Answers with what the LiveOps Dashboard's world page shows: what the world says about itself, its map state and its recent
        /// chat.
        /// </summary>
        [EntityAskHandler]
        InternalWorldDashboardResponse HandleInternalWorldDashboardRequest(InternalWorldDashboardRequest _)
        {
            if (Model == null)
                throw new InternalEntityAskNotSetUpRefusal();
            return new InternalWorldDashboardResponse(
                Model.Name,
                Model.GetPlayerLimit(),
                Model.PlayerLimitOverride,
                _lastPersistedAt == DateTime.UnixEpoch ? null : MetaTime.FromDateTime(_lastPersistedAt),
                WorldMapState.Of(Model),
                new List<WorldChatMessage>(Model.Chat.Messages),
                Model.SharedConfig.Global.ChatRecentMessages);
        }
    }
}
