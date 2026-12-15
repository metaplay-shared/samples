using Metaplay.Core;
using Metaplay.Core.Math;
using System;

namespace Game.Logic
{
    /// <summary>
    /// The rules that depend on where characters are, such as whether two characters are close enough to trade.
    /// Each rule takes the moment to judge at; in an action, that is the world's current time
    /// (<see cref="Metaplay.Core.MultiplayerEntity.MultiplayerModelBase{TModel}.CurrentTime"/>).
    /// </summary>
    public static class PositionRules
    {
        /// <summary>Returns the tile that the character is on at <paramref name="at"/> (<see cref="CharacterPose.Tile"/>).</summary>
        public static IntVector2 TileOf(WorldModel world, WorldCharacter character, MetaTime at)
            => CharacterMotion.PoseAt(character, world.GetWalkTiming(), at).Tile;

        /// <summary>
        /// The offsets of a tile's eight neighbours, in the order that rules try them: the four straight ones, then the four diagonal
        /// ones.
        /// A rule that picks one neighbour, such as the allotment to offer or the tile to plant on, takes the first that fits, so every
        /// copy of the world picks the same one.
        /// The route finder tries its steps in this order too.
        /// </summary>
        public static readonly IntVector2[] Neighbours = new IntVector2[]
        {
            new IntVector2( 0, -1), // north
            new IntVector2( 1,  0), // east
            new IntVector2( 0,  1), // south
            new IntVector2(-1,  0), // west
            new IntVector2( 1, -1), // north-east
            new IntVector2( 1,  1), // south-east
            new IntVector2(-1,  1), // south-west
            new IntVector2(-1, -1), // north-west
        };

        /// <summary>Returns whether two tiles are the same tile or next to each other, diagonals included.</summary>
        public static bool AreTilesAdjacent(IntVector2 a, IntVector2 b)
            => Math.Abs(a.X - b.X) <= 1 && Math.Abs(a.Y - b.Y) <= 1;

        /// <summary>
        /// Returns whether two characters are close enough to trade: on the same tile, or on neighbouring tiles, diagonals included.
        /// </summary>
        public static bool IsWithinTradingReach(WorldModel world, WorldCharacter a, WorldCharacter b, MetaTime at)
            => AreTilesAdjacent(TileOf(world, a, at), TileOf(world, b, at));

        /// <summary>
        /// Returns whether the character is near the merchant: on a tile next to any of the merchant's tiles, diagonals included
        /// (<see cref="MapLayoutInfo.IsNearMerchant"/>).
        /// The merchant's own tiles are blocked, so no character stands on them.
        /// </summary>
        public static bool IsNearMerchant(WorldModel world, WorldCharacter character, MetaTime at)
            => world.Layout.IsNearMerchant(TileOf(world, character, at));

        /// <summary>
        /// Returns the tile that an item the character drops lands on.
        /// That is the tile the character stands on, or, in the middle of a step, the tile it is stepping onto.
        /// </summary>
        public static IntVector2 DropTileOf(WorldModel world, WorldCharacter character, MetaTime at)
            => CharacterMotion.PoseAt(character, world.GetWalkTiming(), at).StepTo;

        /// <summary>
        /// Returns whether the character can pick up from <paramref name="tile"/>: the tile it is on, or one next to it, diagonals
        /// included.
        /// </summary>
        public static bool IsWithinPickUpReach(WorldModel world, WorldCharacter character, IntVector2 tile, MetaTime at)
            => AreTilesAdjacent(TileOf(world, character, at), tile);
    }
}
