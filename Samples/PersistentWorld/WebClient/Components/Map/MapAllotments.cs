using Game.Logic;
using Metaplay.Core.Math;

namespace WebClient.Components.Map;

/// <summary>
/// Works out where the map pans to for an allotment.
/// It takes the allotment's tiles from the layout (<see cref="MapLayoutInfo.TileAllotments"/>), which treats an allotment as a set
/// of tiles of any shape.
/// </summary>
public static class MapAllotments
{
    /// <summary>
    /// Returns the point, in tiles, that the view pans to in order to show an allotment, or null if the layout has no such
    /// allotment.
    /// The point is the middle of the allotment's tiles if that is on the allotment, as it is for a rectangle.
    /// Otherwise it is the centre of the allotment's tile nearest that middle, so that the view lands on the allotment whatever
    /// its shape.
    /// </summary>
    public static (double X, double Y)? TryGetFocus(MapLayoutInfo layout, AllotmentId allotment)
    {
        List<IntVector2> tiles = new List<IntVector2>();
        for (int y = 0; y < layout.Height; y++)
        {
            for (int x = 0; x < layout.Width; x++)
            {
                IntVector2 tile = new IntVector2(x, y);
                if (layout.TryGetAllotmentAt(tile) == allotment)
                    tiles.Add(tile);
            }
        }
        if (tiles.Count == 0)
            return null;

        double     meanX  = tiles.Average(tile => tile.X + 0.5);
        double     meanY  = tiles.Average(tile => tile.Y + 0.5);
        IntVector2 middle = new IntVector2((int)Math.Floor(meanX), (int)Math.Floor(meanY));
        if (layout.TryGetAllotmentAt(middle) == allotment)
            return (meanX, meanY);

        IntVector2 nearest = tiles.MinBy(tile => Square(tile.X + 0.5 - meanX) + Square(tile.Y + 0.5 - meanY));
        return (nearest.X + 0.5, nearest.Y + 0.5);
    }

    static double Square(double value) => value * value;
}
