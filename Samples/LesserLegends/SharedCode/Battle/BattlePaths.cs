using System.Collections.Generic;

namespace Game.Logic
{
    /// <summary>
    /// The cheapest way from one hex to every hex a figure can get to. Ties are broken by discovery order, and
    /// neighbors are always visited in the same order, so every host computes the same paths.
    /// </summary>
    public class PathMap
    {
        readonly Dictionary<Hex, int> _cost = new Dictionary<Hex, int>();
        readonly Dictionary<Hex, Hex> _prev = new Dictionary<Hex, Hex>();

        public Hex Start { get; }

        /// <summary>Every hex reached, in the order it was first reached.</summary>
        public List<Hex> Reached { get; } = new List<Hex>();

        PathMap(Hex start)
        {
            Start = start;
        }

        public bool TryGetCost(Hex hex, out int cost) => _cost.TryGetValue(hex, out cost);

        /// <summary>The hexes entered on the way to a reached hex, ending with it. Empty for the start hex.</summary>
        public List<Hex> PathTo(Hex hex)
        {
            List<Hex> path = new List<Hex>();
            Hex at = hex;
            while (at != Start)
            {
                path.Add(at);
                at = _prev[at];
            }
            path.Reverse();
            return path;
        }

        /// <summary>
        /// Flood outwards from a figure's hex. Without <paramref name="jump"/>, a move cannot enter ruins or
        /// trees, cannot pass a figure of the other side, and pays two points for water. With it, every hex of
        /// the map costs one.
        /// </summary>
        public static PathMap Flood(BattleModel battle, Figure mover, int maxCost, bool jump)
        {
            BattleMap map   = battle.Map;
            PathMap   paths = new PathMap(mover.Pos);
            paths._cost[mover.Pos] = 0;
            paths.Reached.Add(mover.Pos);

            HashSet<Hex> settled = new HashSet<Hex>();
            while (true)
            {
                // Pick the cheapest unsettled hex; the first reached wins a tie.
                bool found    = false;
                Hex  current  = default;
                int  bestCost = int.MaxValue;
                foreach (Hex hex in paths.Reached)
                {
                    if (settled.Contains(hex))
                        continue;
                    int cost = paths._cost[hex];
                    if (cost < bestCost)
                    {
                        bestCost = cost;
                        current  = hex;
                        found    = true;
                    }
                }
                if (!found)
                    break;
                settled.Add(current);

                for (int direction = 0; direction < 6; direction++)
                {
                    Hex     next    = current.Neighbor(direction);
                    Terrain terrain = map.TerrainAt(next);
                    if (terrain == Terrain.Void)
                        continue;

                    int stepCost = 1;
                    if (!jump)
                    {
                        if (terrain == Terrain.Rock || terrain == Terrain.Tree)
                            continue;
                        Figure occupant = battle.FigureAt(next);
                        if (occupant != null && occupant.IsHero != mover.IsHero)
                            continue;
                        if (terrain == Terrain.Water)
                            stepCost = 2;
                    }

                    int nextCost = bestCost + stepCost;
                    if (nextCost > maxCost)
                        continue;
                    if (paths._cost.TryGetValue(next, out int known))
                    {
                        if (nextCost >= known)
                            continue;
                    }
                    else
                        paths.Reached.Add(next);
                    paths._cost[next] = nextCost;
                    paths._prev[next] = current;
                }
            }
            return paths;
        }

        /// <summary>Whether a mover can end its move on a hex: it can be stood on and nobody else is there.</summary>
        public static bool CanStop(BattleModel battle, Figure mover, Hex hex)
        {
            if (!battle.Map.IsStandable(hex))
                return false;
            Figure occupant = battle.FigureAt(hex);
            return occupant == null || occupant == mover;
        }

        /// <summary>The hexes a figure can move to with a number of move points, in discovery order.</summary>
        public static List<Hex> Destinations(BattleModel battle, Figure mover, int points, bool jump)
        {
            PathMap   paths = Flood(battle, mover, points, jump);
            List<Hex> hexes = new List<Hex>();
            foreach (Hex hex in paths.Reached)
            {
                if (hex != mover.Pos && CanStop(battle, mover, hex))
                    hexes.Add(hex);
            }
            return hexes;
        }
    }
}
