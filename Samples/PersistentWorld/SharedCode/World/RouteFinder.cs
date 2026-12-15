using Metaplay.Core.Math;
using Metaplay.Core.Model;
using System;
using System.Collections.Generic;

namespace Game.Logic
{
    /// <summary>
    /// A grid of walkable and blocked tiles that routes can be found over.
    /// A world's grid is its layout (<see cref="WorldModel.Layout"/>).
    /// </summary>
    public interface IRouteGrid
    {
        int  Width  { get; }
        int  Height { get; }

        /// <summary>Returns whether a character can stand on <paramref name="tile"/>. Everything outside the grid is blocked.</summary>
        bool IsWalkable(IntVector2 tile);
    }

    /// <summary>How a route search ended. Every outcome other than <see cref="Found"/> means that there is no route.</summary>
    [MetaSerializable]
    public enum RouteOutcome
    {
        Found = 0,

        /// <summary>The destination is outside the map.</summary>
        OutsideMap,

        /// <summary>The destination is a blocked tile.</summary>
        Blocked,

        /// <summary>No route leads to the destination.</summary>
        Unreachable,

        /// <summary>
        /// The search looked at too many tiles and gave up (<see cref="RouteFinder.MaxSearchedTiles"/>), or the route it found is
        /// longer than <see cref="RouteFinder.MaxRouteSteps"/>.
        /// </summary>
        TooFar,
    }

    /// <summary>
    /// The result of <see cref="RouteFinder.Find"/>: the outcome, and on success, every tile of the route, the start and the
    /// destination included.
    /// </summary>
    public readonly struct RouteSearchResult
    {
        public readonly RouteOutcome     Outcome;
        public readonly List<IntVector2> Tiles;

        public RouteSearchResult(RouteOutcome outcome, List<IntVector2> tiles)
        {
            Outcome = outcome;
            Tiles   = tiles;
        }
    }

    /// <summary>
    /// Finds walking routes over a tile grid with the A* search algorithm.
    /// Only the server searches: it runs the search once for each move (<see cref="WorldMoveCharacter.AugmentOnServer"/>), and the
    /// move action carries the route to every client.
    /// So no client spends time searching, and every client walks exactly the route that the server found.
    /// <list type="bullet">
    /// <item>A step goes to one of the 8 neighbouring tiles.
    /// A diagonal step is allowed only where both tiles beside it (the two straight neighbours it passes between) are walkable,
    /// so a route never cuts a corner.</item>
    /// <item>A straight step costs <see cref="StraightStepCost"/>, and a diagonal one <see cref="DiagonalStepCost"/>.
    /// A diagonal step takes longer to walk by the same ratio (<see cref="WalkTiming"/>), so the cheapest route is also the
    /// quickest.</item>
    /// </list>
    /// <para>
    /// The search is fully deterministic, so its results are reproducible, for example in tests: it uses integer costs, tries
    /// neighbours in a fixed order, and breaks ties between equally good tiles in a fixed order.
    /// </para>
    /// </summary>
    public static class RouteFinder
    {
        public const int StraightStepCost = 10;
        public const int DiagonalStepCost = 14;

        /// <summary>
        /// The most tiles that one search looks at before it gives up.
        /// It bounds the work that one move costs the server, which is the only copy of the world that searches.
        /// A map of 100 x 60 has 6,000 tiles, so all of it can always be searched.
        /// </summary>
        public const int MaxSearchedTiles = 10_000;

        /// <summary>The most steps a route can have. A route that wanders across a 100 x 60 map and back fits well within it.</summary>
        public const int MaxRouteSteps = 500;

        /// <summary>
        /// Returns whether a character on <paramref name="from"/> can step to its neighbour <paramref name="to"/>:
        /// <paramref name="to"/> must be walkable, and a diagonal step must not cut a corner.
        /// </summary>
        public static bool CanStep(IRouteGrid grid, IntVector2 from, IntVector2 to)
        {
            if (!grid.IsWalkable(to))
                return false;
            if (to.X != from.X && to.Y != from.Y)
                return grid.IsWalkable(new IntVector2(to.X, from.Y)) && grid.IsWalkable(new IntVector2(from.X, to.Y));
            return true;
        }

        /// <summary>
        /// Returns the estimated cost from <paramref name="from"/> to <paramref name="to"/>: the cost of the route if there were no
        /// obstacles, with as many diagonal steps as possible and straight steps for the rest.
        /// It never overestimates (it is an admissible heuristic), so A* finds a cheapest route.
        /// </summary>
        public static int EstimateCost(IntVector2 from, IntVector2 to)
        {
            int dx = Math.Abs(to.X - from.X);
            int dy = Math.Abs(to.Y - from.Y);
            return StraightStepCost * Math.Max(dx, dy) + (DiagonalStepCost - StraightStepCost) * Math.Min(dx, dy);
        }

        /// <summary>
        /// Finds the cheapest route from <paramref name="start"/> to <paramref name="destination"/>.
        /// The start tile itself doesn't have to be walkable, so a character on a tile that has become blocked can still walk off it.
        /// </summary>
        public static RouteSearchResult Find(IRouteGrid grid, IntVector2 start, IntVector2 destination, int maxSearchedTiles = MaxSearchedTiles, int maxRouteSteps = MaxRouteSteps)
        {
            int width  = grid.Width;
            int height = grid.Height;
            if (destination.X < 0 || destination.X >= width || destination.Y < 0 || destination.Y >= height)
                return new RouteSearchResult(RouteOutcome.OutsideMap, null);
            if (start == destination)
                return new RouteSearchResult(RouteOutcome.Found, new List<IntVector2> { start });
            if (!grid.IsWalkable(destination))
                return new RouteSearchResult(RouteOutcome.Blocked, null);
            if (start.X < 0 || start.X >= width || start.Y < 0 || start.Y >= height)
                return new RouteSearchResult(RouteOutcome.Unreachable, null);

            SearchState state = SearchState.Begin(width * height);
            int startNdx = start.Y * width + start.X;
            int destNdx  = destination.Y * width + destination.X;
            state.SetCost(startNdx, 0, cameFrom: -1);

            MinHeap open = state.Open;
            int startEstimate = EstimateCost(start, destination);
            open.Push(OpenKey(startEstimate, startEstimate, startNdx));

            int numSearched = 0;
            while (open.Count > 0)
            {
                int ndx = (int)(open.Pop() & IndexMask);
                if (state.IsSearched(ndx))
                    continue;
                if (ndx == destNdx)
                    return BuildRoute(state, destNdx, width, maxRouteSteps);

                state.MarkSearched(ndx);
                if (++numSearched > maxSearchedTiles)
                    return new RouteSearchResult(RouteOutcome.TooFar, null);

                IntVector2 tile = new IntVector2(ndx % width, ndx / width);
                foreach (IntVector2 offset in PositionRules.Neighbours)
                {
                    IntVector2 next = tile + offset;
                    if (!CanStep(grid, tile, next))
                        continue;
                    int nextNdx = next.Y * width + next.X;
                    if (state.IsSearched(nextNdx))
                        continue;

                    int cost = state.CostTo(ndx) + (offset.X != 0 && offset.Y != 0 ? DiagonalStepCost : StraightStepCost);
                    if (cost >= state.CostTo(nextNdx))
                        continue;

                    state.SetCost(nextNdx, cost, cameFrom: ndx);
                    int estimate = EstimateCost(next, destination);
                    open.Push(OpenKey(cost + estimate, estimate, nextNdx));
                }
            }

            return new RouteSearchResult(RouteOutcome.Unreachable, null);
        }

        /// <summary>
        /// Returns only the turning points of a route given tile by tile: the first tile, every tile where the direction changes, and
        /// the last tile.
        /// Consecutive turning points are then always in a straight or diagonal line.
        /// </summary>
        public static List<IntVector2> ToTurningPoints(IReadOnlyList<IntVector2> tiles)
        {
            List<IntVector2> points = new List<IntVector2>();
            if (tiles.Count == 0)
                return points;

            points.Add(tiles[0]);
            for (int ndx = 1; ndx < tiles.Count - 1; ndx++)
            {
                if (tiles[ndx] - tiles[ndx - 1] != tiles[ndx + 1] - tiles[ndx])
                    points.Add(tiles[ndx]);
            }
            if (tiles.Count > 1)
                points.Add(tiles[tiles.Count - 1]);
            return points;
        }

        /// <summary>Returns every tile of a route given by its turning points, which must be in straight or diagonal lines.</summary>
        public static List<IntVector2> ToTiles(IReadOnlyList<IntVector2> turningPoints)
        {
            List<IntVector2> tiles = new List<IntVector2> { turningPoints[0] };
            for (int ndx = 0; ndx + 1 < turningPoints.Count; ndx++)
            {
                IntVector2 tile = turningPoints[ndx];
                IntVector2 step = new IntVector2(Math.Sign(turningPoints[ndx + 1].X - tile.X), Math.Sign(turningPoints[ndx + 1].Y - tile.Y));
                while (tile != turningPoints[ndx + 1])
                {
                    tile += step;
                    tiles.Add(tile);
                }
            }
            return tiles;
        }

        static RouteSearchResult BuildRoute(SearchState state, int destNdx, int width, int maxRouteSteps)
        {
            List<IntVector2> tiles = new List<IntVector2>();
            for (int ndx = destNdx; ndx != -1; ndx = state.CameFrom(ndx))
                tiles.Add(new IntVector2(ndx % width, ndx / width));
            tiles.Reverse();

            if (tiles.Count - 1 > maxRouteSteps)
                return new RouteSearchResult(RouteOutcome.TooFar, null);
            return new RouteSearchResult(RouteOutcome.Found, tiles);
        }

        // Each tile waiting to be searched (an "open" tile) is one long key, which packs in the tie-break, so that ordering the
        // keys orders the tiles: by the estimated total cost, then by the estimate to the destination, then by the tile's index.
        // Each part fits in 21 bits on any map that a layout can have (MapLayoutParser.MaxMapSide).
        const int  PartBits  = 21;
        const long IndexMask = (1L << PartBits) - 1;

        static long OpenKey(int totalEstimate, int estimate, int ndx) => ((long)totalEstimate << (2 * PartBits)) | ((long)estimate << PartBits) | (long)ndx;

        /// <summary>
        /// The per-tile working state of a search.
        /// It is kept between searches, so that each search doesn't allocate arrays the size of the map.
        /// A tile's entries count only if they were written in the current search (the current "generation"), so nothing needs
        /// clearing between searches.
        /// <para>
        /// There is one per thread, because searches on different threads (world actors on the server) can run at the same time.
        /// A search itself never yields, so two searches never interleave on one thread.
        /// </para>
        /// </summary>
        sealed class SearchState
        {
            [ThreadStatic] static SearchState _threadState;

            int[] _costTo     = Array.Empty<int>();
            int[] _cameFrom   = Array.Empty<int>();
            int[] _generation = Array.Empty<int>();
            int[] _searched   = Array.Empty<int>();
            int   _current;

            public readonly MinHeap Open = new MinHeap();

            public static SearchState Begin(int numTiles)
            {
                SearchState state = _threadState ??= new SearchState();
                if (state._generation.Length < numTiles)
                {
                    state._costTo     = new int[numTiles];
                    state._cameFrom   = new int[numTiles];
                    state._generation = new int[numTiles];
                    state._searched   = new int[numTiles];
                    state._current    = 0;
                }
                if (state._current == int.MaxValue)
                {
                    Array.Clear(state._generation, 0, state._generation.Length);
                    Array.Clear(state._searched, 0, state._searched.Length);
                    state._current = 0;
                }
                state._current++;
                state.Open.Clear();
                return state;
            }

            public int  CostTo(int ndx)      => _generation[ndx] == _current ? _costTo[ndx] : int.MaxValue;
            public int  CameFrom(int ndx)    => _generation[ndx] == _current ? _cameFrom[ndx] : -1;
            public bool IsSearched(int ndx)  => _searched[ndx] == _current;
            public void MarkSearched(int ndx) => _searched[ndx] = _current;

            public void SetCost(int ndx, int cost, int cameFrom)
            {
                _generation[ndx] = _current;
                _costTo[ndx]     = cost;
                _cameFrom[ndx]   = cameFrom;
            }
        }

        /// <summary>
        /// A binary min-heap of keys.
        /// The keys are unique, because each holds its tile's index, and a tile is pushed again only at a lower cost.
        /// So the order that the heap gives is fully determined by the keys.
        /// </summary>
        sealed class MinHeap
        {
            readonly List<long> _items = new List<long>();

            public int Count => _items.Count;

            public void Clear() => _items.Clear();

            public void Push(long key)
            {
                _items.Add(key);
                int ndx = _items.Count - 1;
                while (ndx > 0)
                {
                    int parent = (ndx - 1) / 2;
                    if (_items[parent] <= key)
                        break;
                    _items[ndx] = _items[parent];
                    ndx = parent;
                }
                _items[ndx] = key;
            }

            public long Pop()
            {
                long top  = _items[0];
                long last = _items[_items.Count - 1];
                _items.RemoveAt(_items.Count - 1);
                if (_items.Count == 0)
                    return top;

                int ndx = 0;
                while (true)
                {
                    int child = 2 * ndx + 1;
                    if (child >= _items.Count)
                        break;
                    if (child + 1 < _items.Count && _items[child + 1] < _items[child])
                        child++;
                    if (_items[child] >= last)
                        break;
                    _items[ndx] = _items[child];
                    ndx = child;
                }
                _items[ndx] = last;
                return top;
            }
        }
    }
}
