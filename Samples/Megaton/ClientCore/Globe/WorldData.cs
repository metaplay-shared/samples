using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using Metaplay.Core.Model;
using Metaplay.Core.Serialization;

namespace Game.ClientCore
{
    /// <summary>A region of the globe that a nation plays on, with its own colour.</summary>
    [MetaSerializable]
    public class WorldBloc
    {
        [MetaMember(1)] public int    Id       { get; private set; }
        [MetaMember(2)] public string Name     { get; private set; }
        /// <summary>The bloc's colour, as "#rrggbb".</summary>
        [MetaMember(3)] public string ColorHex { get; private set; }

        WorldBloc() { }
        public WorldBloc(int id, string name, string colorHex)
        {
            Id       = id;
            Name     = name;
            ColorHex = colorHex;
        }
    }

    /// <summary>A city on the globe, at a position on its surface.</summary>
    [MetaSerializable]
    public class WorldCity
    {
        [MetaMember(1)] public int    Id     { get; private set; }
        [MetaMember(2)] public int    BlocId { get; private set; }
        [MetaMember(3)] public string Name   { get; private set; }
        [MetaMember(4)] public float  X      { get; private set; }
        [MetaMember(5)] public float  Y      { get; private set; }
        [MetaMember(6)] public float  Z      { get; private set; }

        WorldCity() { }
        public WorldCity(int id, int blocId, string name, float x, float y, float z)
        {
            Id     = id;
            BlocId = blocId;
            Name   = name;
            X      = x;
            Y      = y;
            Z      = z;
        }
    }

    /// <summary>The vertices of one bloc's land in <see cref="WorldData.FillPositions"/>, which are all of one colour.</summary>
    [MetaSerializable]
    public class WorldFillGroup
    {
        [MetaMember(1)] public int BlocId      { get; private set; }
        [MetaMember(2)] public int StartVertex { get; private set; }
        [MetaMember(3)] public int VertexCount { get; private set; }

        WorldFillGroup() { }
        public WorldFillGroup(int blocId, int startVertex, int vertexCount)
        {
            BlocId      = blocId;
            StartVertex = startVertex;
            VertexCount = vertexCount;
        }
    }

    /// <summary>
    /// The baked globe every client draws: the blocs, the cities and the geometry. <c>tools/GlobeBake</c> builds it
    /// and writes it to <c>ClientAssets/Globe/world.bin</c>.
    ///
    /// Positions are x, y, z triples on a sphere of radius <see cref="Radius"/> around the origin. The layers sit
    /// slightly above each other, in the order grid, fills, coastlines, frontiers. Each geometry array exceeds the
    /// serializer's default collection size limit, so each one lifts the limit.
    /// </summary>
    [MetaSerializable]
    public class WorldData
    {
        /// <summary>The globe's radius, in the units of every position here.</summary>
        public const float Radius = 100f;

        [MetaMember(1)] public List<WorldBloc> Blocs  { get; private set; }
        [MetaMember(2)] public List<WorldCity> Cities { get; private set; }

        /// <summary>The land, as triangles: three vertices each, grouped by bloc in <see cref="FillGroups"/>.</summary>
        [MetaMember(3), MaxCollectionSize(int.MaxValue)] public float[] FillPositions { get; private set; }
        [MetaMember(4)] public List<WorldFillGroup> FillGroups { get; private set; }

        /// <summary>The borders between blocs, as line segments: two vertices each.</summary>
        [MetaMember(5), MaxCollectionSize(int.MaxValue)] public float[] FrontierPositions { get; private set; }

        /// <summary>The coastlines, as line segments: two vertices each.</summary>
        [MetaMember(6), MaxCollectionSize(int.MaxValue)] public float[] CoastlinePositions { get; private set; }

        /// <summary>An r, g, b triple from 0 to 1 for each vertex of <see cref="CoastlinePositions"/>.</summary>
        [MetaMember(7), MaxCollectionSize(int.MaxValue)] public float[] CoastlineColors { get; private set; }

        /// <summary>The latitude and longitude grid, as line segments: two vertices each.</summary>
        [MetaMember(8), MaxCollectionSize(int.MaxValue)] public float[] GridPositions { get; private set; }

        WorldData() { }
        public WorldData(List<WorldBloc> blocs, List<WorldCity> cities, float[] fillPositions, List<WorldFillGroup> fillGroups,
            float[] frontierPositions, float[] coastlinePositions, float[] coastlineColors, float[] gridPositions)
        {
            Blocs              = blocs;
            Cities             = cities;
            FillPositions      = fillPositions;
            FillGroups         = fillGroups;
            FrontierPositions  = frontierPositions;
            CoastlinePositions = coastlinePositions;
            CoastlineColors    = coastlineColors;
            GridPositions      = gridPositions;
        }

        /// <summary>Reads a baked globe from the bytes of <c>world.bin</c>. Needs the SDK initialized, for its serializer.</summary>
        public static WorldData Deserialize(byte[] bytes) =>
            MetaSerialization.DeserializeTagged<WorldData>(bytes, MetaSerializationFlags.IncludeAll, resolver: null, logicVersion: null);

        /// <summary>The bytes of <c>world.bin</c> for this globe, which <see cref="Deserialize"/> reads back.</summary>
        public byte[] Serialize() =>
            MetaSerialization.SerializeTagged(this, MetaSerializationFlags.IncludeAll, logicVersion: null);

        /// <summary>
        /// The unit direction from the globe's centre to a latitude and longitude in degrees, in the same frame as the
        /// baked positions (<c>tools/GlobeBake</c>): y is north, and longitude 0 lies on +x.
        /// </summary>
        public static Vector3 ComputeDirection(float latitude, float longitude)
        {
            double phi   = (90.0 - latitude) * Math.PI / 180.0;
            double theta = (longitude + 180.0) * Math.PI / 180.0;
            return new Vector3(
                (float)(-Math.Sin(phi) * Math.Cos(theta)),
                (float)Math.Cos(phi),
                (float)(Math.Sin(phi) * Math.Sin(theta)));
        }

        /// <summary>
        /// Reads "lat,lon" in degrees, such as "23,-30", as the clients' camera switches give it. Fails on anything
        /// else, or on a latitude outside -90..90.
        /// </summary>
        public static bool TryParseLatLon(string text, out float latitude, out float longitude)
        {
            latitude  = 0f;
            longitude = 0f;
            string[] parts = text?.Split(',');
            if (parts == null || parts.Length != 2)
                return false;
            if (!float.TryParse(parts[0].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out float lat)
             || !float.TryParse(parts[1].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out float lon))
                return false;
            if (!float.IsFinite(lat) || !float.IsFinite(lon) || lat < -90f || lat > 90f)
                return false;
            latitude  = lat;
            longitude = lon;
            return true;
        }

        /// <summary>The blocs and the cities each one owns, for placing a match's nations (<see cref="MatchGlobeLayout"/>).</summary>
        public WorldTopology CreateTopology() =>
            WorldTopology.Create(
                Blocs.Select(bloc => (bloc.Id, bloc.Name, bloc.ColorHex)),
                Cities.Select(city => (city.Id, city.BlocId)));
    }
}
