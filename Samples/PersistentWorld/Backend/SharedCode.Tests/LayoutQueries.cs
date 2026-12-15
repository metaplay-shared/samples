using Metaplay.Core.Math;
using System.Collections.Generic;

namespace Game.Logic.Tests
{
    /// <summary>
    /// Queries on a map layout that only the tests need.
    /// The server's unit tests, the config build's tests and the E2E tests compile this file in too.
    /// </summary>
    static class LayoutQueries
    {
        /// <summary>
        /// Returns the tiles of the allotment <paramref name="allotmentId"/>, row by row from the top.
        /// Returns none if the layout has no such allotment.
        /// </summary>
        public static List<IntVector2> GetAllotmentTiles(this MapLayoutInfo layout, AllotmentId allotmentId)
        {
            List<IntVector2> tiles = new List<IntVector2>();
            if (allotmentId == null)
                return tiles;

            for (int ndx = 0; ndx < layout.TileAllotments.Length; ndx++)
            {
                if (layout.TileAllotments[ndx] == allotmentId)
                    tiles.Add(new IntVector2(ndx % layout.Width, ndx / layout.Width));
            }
            return tiles;
        }
    }
}
