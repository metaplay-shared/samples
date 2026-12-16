using Metaplay.Core.Model;
using System;
using System.Collections.Generic;

namespace Game.Logic
{
    /// <summary>A hex in axial coordinates, with pointy-top hexes laid out in offset rows.</summary>
    [MetaSerializable]
    public struct Hex : IEquatable<Hex>
    {
        [MetaMember(1)] public int Q;
        [MetaMember(2)] public int R;

        public Hex(int q, int r)
        {
            Q = q;
            R = r;
        }

        public bool Equals(Hex other) => Q == other.Q && R == other.R;
        public override bool Equals(object obj) => obj is Hex other && Equals(other);
        public override int GetHashCode() => Q * 397 ^ R;
        public static bool operator ==(Hex a, Hex b) => a.Equals(b);
        public static bool operator !=(Hex a, Hex b) => !a.Equals(b);
        public override string ToString() => $"{Q},{R}";

        static readonly int[] NeighborQ = { 1, 1, 0, -1, -1, 0 };
        static readonly int[] NeighborR = { 0, -1, -1, 0, 1, 1 };

        /// <summary>The neighbor in one of the six directions, always in the same order.</summary>
        public Hex Neighbor(int direction) => new Hex(Q + NeighborQ[direction], R + NeighborR[direction]);

        /// <summary>
        /// The hex at a column and row of a map drawn as text rows (<see cref="BattleMap.Parse"/>). Each row
        /// is shifted half a hex from the one above, so every second row starts one column further left in q.
        /// </summary>
        public static Hex FromOffset(int column, int row) => new Hex(column - row / 2, row);

        public static int Distance(Hex a, Hex b)
        {
            int dq = a.Q - b.Q;
            int dr = a.R - b.R;
            return (Math.Abs(dq) + Math.Abs(dq + dr) + Math.Abs(dr)) / 2;
        }
    }

    public enum Terrain
    {
        /// <summary>No hex.</summary>
        Void  = 0,
        Floor = 1,
        /// <summary>A ruin or urns: blocks movement and line of sight.</summary>
        Rock  = 2,
        /// <summary>Olive trees: blocks movement and line of sight.</summary>
        Tree  = 3,
        /// <summary>Shallow water: costs two move points to enter.</summary>
        Water = 4,
    }

    /// <summary>
    /// The parsed map of an island. It is derived from config and never serialized. Lookups go through a
    /// dictionary, and everything that is iterated is a list in map order, so nothing depends on hash order.
    /// </summary>
    public class BattleMap
    {
        readonly Dictionary<Hex, Terrain> _terrain = new Dictionary<Hex, Terrain>();
        readonly Dictionary<char, Hex> _spawnPoints = new Dictionary<char, Hex>();

        /// <summary>Every hex of the map with its terrain, row by row.</summary>
        public List<(Hex Hex, Terrain Terrain)> Cells { get; } = new List<(Hex, Terrain)>();

        /// <summary>The start hexes of seat 0 and seat 1.</summary>
        public Hex[] HeroStarts { get; } = new Hex[2];

        public static BattleMap Parse(IReadOnlyList<string> rows)
        {
            BattleMap map = new BattleMap();
            for (int r = 0; r < rows.Count; r++)
            {
                string row = rows[r] ?? string.Empty;
                for (int column = 0; column < row.Length; column++)
                {
                    char ch = row[column];
                    if (ch == '_' || ch == ' ')
                        continue;
                    Hex     hex     = Hex.FromOffset(column, r);
                    Terrain terrain = ch == '#' ? Terrain.Rock : ch == 'T' ? Terrain.Tree : ch == '~' ? Terrain.Water : Terrain.Floor;
                    map._terrain[hex] = terrain;
                    map.Cells.Add((hex, terrain));
                    if (ch == '1')
                        map.HeroStarts[0] = hex;
                    else if (ch == '2')
                        map.HeroStarts[1] = hex;
                    else if (ch >= 'a' && ch <= 'z')
                        map._spawnPoints[ch] = hex;
                }
            }
            return map;
        }

        public Terrain TerrainAt(Hex hex) => _terrain.TryGetValue(hex, out Terrain terrain) ? terrain : Terrain.Void;

        /// <summary>Whether a figure can stand on the hex.</summary>
        public bool IsStandable(Hex hex)
        {
            Terrain terrain = TerrainAt(hex);
            return terrain == Terrain.Floor || terrain == Terrain.Water;
        }

        public bool BlocksSight(Hex hex)
        {
            Terrain terrain = TerrainAt(hex);
            return terrain == Terrain.Rock || terrain == Terrain.Tree;
        }

        public bool TryGetSpawnPoint(char name, out Hex hex) => _spawnPoints.TryGetValue(name, out hex);

        public bool HasSpawnPoint(char name) => _spawnPoints.ContainsKey(name);

        public IEnumerable<Hex> SpawnPoints => _spawnPoints.Values;

        /// <summary>
        /// Whether one hex sees another: no ruin or tree lies on the straight line between them. The line is
        /// sampled in whole-number arithmetic, so every host reaches the same answer.
        /// </summary>
        public bool HasLineOfSight(Hex from, Hex to)
        {
            int distance = Hex.Distance(from, to);
            if (distance <= 1)
                return true;

            // Cube coordinates scaled by the distance, so each sample point is a whole number over 'distance'.
            int ax = from.Q, az = from.R, ay = -ax - az;
            int bx = to.Q,   bz = to.R,   by = -bx - bz;
            for (int step = 1; step < distance; step++)
            {
                int x = ax * (distance - step) + bx * step;
                int y = ay * (distance - step) + by * step;
                int z = az * (distance - step) + bz * step;
                int rx = RoundDiv(x, distance);
                int ry = RoundDiv(y, distance);
                int rz = RoundDiv(z, distance);
                int dx = Math.Abs(rx * distance - x);
                int dy = Math.Abs(ry * distance - y);
                int dz = Math.Abs(rz * distance - z);
                if (dx > dy && dx > dz)
                    rx = -ry - rz;
                else if (dy > dz)
                    ry = -rx - rz;
                else
                    rz = -rx - ry;
                if (BlocksSight(new Hex(rx, rz)))
                    return false;
            }
            return true;
        }

        /// <summary>Divide and round half away from zero.</summary>
        static int RoundDiv(int value, int divisor)
        {
            int doubled = 2 * value + (value >= 0 ? divisor : -divisor);
            return doubled / (2 * divisor);
        }
    }
}
