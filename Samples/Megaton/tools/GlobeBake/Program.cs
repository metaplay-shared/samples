using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using Game.ClientCore;
using Metaplay.Core;

namespace Game.GlobeBake
{
    /// <summary>
    /// Bakes the globe every client draws into a <see cref="WorldData"/>: the bloc fills, the coastlines, the frontiers
    /// between blocs, the latitude/longitude grid, and each city's position on the sphere. The tool writes the result
    /// with the SDK's serializer to <c>ClientAssets/Globe/world.bin</c>, which is checked in, so that no client parses
    /// map data or triangulates at run time.
    ///
    /// Run from the sample's root whenever the blocs, the cities or the globe's look change:
    /// <code>dotnet run --project tools/GlobeBake</code>
    /// The first run downloads the world-atlas dataset and caches it next to this tool's sources.
    /// </summary>
    public static class GlobeBakeTool
    {
        const string DefaultOutputPath = "ClientAssets/Globe/world.bin";
        const string DataCachePath     = "tools/GlobeBake/countries-110m.json";
        const string DataUrl           = "https://unpkg.com/world-atlas@2.0.2/countries-110m.json";

        const double R       = WorldData.Radius;
        const double Deg     = Math.PI / 180;
        const double FillR   = R * 1.002;
        const double CoastR  = R * 1.004;
        const double FrontR  = R * 1.006;
        const double GridR   = R * 1.0015;
        /// <summary>A triangle is subdivided when its longest edge is over 6 degrees in the map plane.</summary>
        const double SubdivideThresholdSquared = 6 * 6;

        sealed class BlocSpec
        {
            public string Name;
            public string ColorHex;
            public double Lat;
            public double Lon;
            public BlocSpec(string name, string colorHex, double lat, double lon) { Name = name; ColorHex = colorHex; Lat = lat; Lon = lon; }
        }

        /// <summary>The blocs a nation can play on. Land belongs to the bloc whose seed, at (Lat, Lon), is nearest.</summary>
        static readonly BlocSpec[] SeededBlocs =
        {
            new BlocSpec("NORAM",   "#ff4d4d",  45, -100),
            new BlocSpec("SOUTHAM", "#ff8a3c", -15,  -60),
            new BlocSpec("EURO",    "#3a82ff",  50,   12),
            new BlocSpec("AFRIKA",  "#24d39a",   2,   20),
            new BlocSpec("EURASIA", "#b06bff",  62,   95),
            new BlocSpec("ASIA",    "#ffd23c",  22,  105),
            new BlocSpec("OCEANIA", "#2fd0e0", -25,  140),
        };

        // Antarctica is assigned by country name, not by the nearest seed: a seed at the south pole would also take
        // Tierra del Fuego, the Falklands and southern New Zealand. Antarctica has no cities, so no nation plays on it.
        static readonly BlocSpec Antarctica = new BlocSpec("ANTARCTICA", "#cfe9f5", 0, 0);
        static readonly BlocSpec[] AllBlocs = SeededBlocs.Append(Antarctica).ToArray();
        static readonly int AntarcticaId = SeededBlocs.Length;

        // Fictional cities, five per seeded bloc. A city's bloc is computed from its position, so each city must sit
        // on land of its bloc, away from the frontiers. A match uses the first MatchModel.CitiesPerNation cities of a
        // bloc in list order, so those cities must be far enough apart that their labels and tap targets do not
        // overlap. No name may evoke a real nuclear test or disaster site.
        static readonly (string Name, double Lat, double Lon)[] Cities =
        {
            // NORAM
            ("GLOWINGTON", 38.0, -122.0), ("BRINKPORT", 39.5, -75.8), ("KILOTOWN", 19.8, -99.5), ("SILOPOLIS", 51.5, -106.5),
            ("GULPWATER", 29.9, -93.5),
            // SOUTHAM
            ("KERFUFFLE", 10.0, -67.0), ("HOLDOUT", -12.0, -76.9), ("SUNNYBUNK", -22.9, -43.5), ("SABREMOUTH", -34.6, -58.6),
            ("WORRYWOOD", -3.2, -60.0),
            // EURO
            ("ALLCLEAR", 52.0, -2.0), ("MISSILETOE", 41.9, 12.6), ("RED BUTTON", 38.5, 31.0), ("FIZZLEMOOR", 61.0, 15.0),
            ("YELLOWCAKE", 40.0, -4.0),
            // AFRIKA
            ("GEIGER BAY", 6.6, 3.5), ("STOCKPILE", -1.3, 36.8), ("LAST RESORT", -33.7, 18.7), ("FUSEWICK", 12.6, -8.0),
            ("HUSH HAVEN", -19.0, 47.0),
            // EURASIA
            ("DOOMSDALE", 56.8, 60.6), ("COLD FEET", 52.3, 104.3), ("FALLBACK", 59.6, 150.8), ("SNOWGLOBE", 69.3, 88.2),
            ("DRILLBURY", 49.8, 73.5),
            // ASIA
            ("HOTSPOT", 31.2, 121.4), ("KLAXON BAY", 22.6, 88.4), ("OOPSVILLE", 19.1, 73.0), ("TINFOIL", 13.8, 100.5),
            ("DUDSWORTH", 30.6, 104.0),
            // OCEANIA
            ("HUNKERTON", -31.9, 115.9), ("T-MINUS", -12.6, 131.0), ("KABLOOEY", -33.8, 151.0), ("FRETFORD", -37.0, 175.0),
            ("BOOMSHIRE", -9.4, 147.3),
        };

        public static int Main(string[] args)
        {
            string outputPath = args.Length > 0 ? args[0] : DefaultOutputPath;
            if (!Directory.Exists("tools/GlobeBake"))
            {
                Console.Error.WriteLine("Run from the sample's root: dotnet run --project tools/GlobeBake");
                return 1;
            }

            MetaplayCore.InitializeForExternalApp("GlobeBake");

            WorldData world = Bake(TopoJson.ReadCountries(LoadCountriesJson()));
            byte[] bytes = world.Serialize();
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outputPath)));
            File.WriteAllBytes(outputPath, bytes);

            Console.WriteLine($"Baked globe -> {outputPath}");
            Console.WriteLine($"  blocs:          {world.Blocs.Count}");
            Console.WriteLine($"  cities:         {world.Cities.Count}");
            Console.WriteLine($"  fill triangles: {world.FillPositions.Length / 9}");
            Console.WriteLine($"  coastline segs: {world.CoastlinePositions.Length / 6}");
            Console.WriteLine($"  frontier segs:  {world.FrontierPositions.Length / 6}");
            Console.WriteLine($"  size:           {bytes.Length / 1024} KB");
            return 0;
        }

        static string LoadCountriesJson()
        {
            if (File.Exists(DataCachePath))
                return File.ReadAllText(DataCachePath);

            Console.WriteLine($"Fetching {DataUrl} (one time)");
            using HttpClient http = new HttpClient();
            string json = http.GetStringAsync(DataUrl).GetAwaiter().GetResult();
            File.WriteAllText(DataCachePath, json);
            return json;
        }

        #region Vector helpers

        static double[] LatLonToVec3(double lat, double lon, double radius = R)
        {
            double phi   = (90 - lat) * Deg;
            double theta = (lon + 180) * Deg;
            return new[]
            {
                -radius * Math.Sin(phi) * Math.Cos(theta),
                 radius * Math.Cos(phi),
                 radius * Math.Sin(phi) * Math.Sin(theta),
            };
        }

        static double[] Normalize(double[] v)
        {
            double length = Math.Sqrt(v[0] * v[0] + v[1] * v[1] + v[2] * v[2]);
            if (length == 0)
                length = 1;
            return new[] { v[0] / length, v[1] / length, v[2] / length };
        }

        static readonly double[][] SeedDirections = SeededBlocs.Select(bloc => Normalize(LatLonToVec3(bloc.Lat, bloc.Lon, 1))).ToArray();

        /// <summary>The seeded bloc whose seed is nearest to a direction from the globe's centre.</summary>
        static int ComputeBlocOfDirection(double[] direction)
        {
            int best = 0;
            double bestDot = -2;
            for (int ndx = 0; ndx < SeedDirections.Length; ndx++)
            {
                double dot = direction[0] * SeedDirections[ndx][0] + direction[1] * SeedDirections[ndx][1] + direction[2] * SeedDirections[ndx][2];
                if (dot > bestDot)
                {
                    bestDot = dot;
                    best = ndx;
                }
            }
            return best;
        }

        static int ComputeBlocAt(double lat, double lon) => ComputeBlocOfDirection(Normalize(LatLonToVec3(lat, lon, 1)));

        static double[] HexToRgb(string hex)
        {
            int value = int.Parse(hex.Substring(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            return new[] { ((value >> 16) & 255) / 255.0, ((value >> 8) & 255) / 255.0, (value & 255) / 255.0 };
        }

        #endregion

        #region Polygon helpers

        /// <summary>The ring without its closing point, which repeats the first.</summary>
        static (double Lon, double Lat)[] StripClosingPoint((double Lon, double Lat)[] ring)
        {
            if (ring.Length > 1 && ring[0] == ring[ring.Length - 1])
                return ring.Take(ring.Length - 1).ToArray();
            return ring;
        }

        /// <summary>
        /// Adds 360 degrees to the negative longitudes of a polygon that straddles the antimeridian, so that its points
        /// lie next to each other in the map plane. Returns any other polygon unchanged.
        /// </summary>
        static List<(double Lon, double Lat)[]> UnwrapAntimeridian(List<(double Lon, double Lat)[]> rings)
        {
            double min = double.PositiveInfinity, max = double.NegativeInfinity;
            foreach ((double lon, _) in rings[0])
            {
                if (lon < min) min = lon;
                if (lon > max) max = lon;
            }
            if (max - min <= 180)
                return rings;
            return rings.Select(ring => ring.Select(point => (point.Lon < 0 ? point.Lon + 360 : point.Lon, point.Lat)).ToArray()).ToList();
        }

        /// <summary>
        /// Splits a triangle in a 2D map plane until no edge is over the subdivision threshold, then appends each
        /// piece's corners, mapped to the sphere by <paramref name="toSphere"/>, to <paramref name="output"/>. A large
        /// triangle is flat between its corners, so it would dip under the ocean sphere and show as a hole.
        /// </summary>
        static void EmitTriangle((double X, double Y) a, (double X, double Y) b, (double X, double Y) c, Func<(double X, double Y), double[]> toSphere, List<double> output, int depth)
        {
            double dab = (a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y);
            double dbc = (b.X - c.X) * (b.X - c.X) + (b.Y - c.Y) * (b.Y - c.Y);
            double dca = (c.X - a.X) * (c.X - a.X) + (c.Y - a.Y) * (c.Y - a.Y);
            if (depth < 6 && Math.Max(dab, Math.Max(dbc, dca)) > SubdivideThresholdSquared)
            {
                (double, double) ab = ((a.X + b.X) / 2, (a.Y + b.Y) / 2);
                (double, double) bc = ((b.X + c.X) / 2, (b.Y + c.Y) / 2);
                (double, double) ca = ((c.X + a.X) / 2, (c.Y + a.Y) / 2);
                EmitTriangle(a, ab, ca, toSphere, output, depth + 1);
                EmitTriangle(ab, b, bc, toSphere, output, depth + 1);
                EmitTriangle(ca, bc, c, toSphere, output, depth + 1);
                EmitTriangle(ab, bc, ca, toSphere, output, depth + 1);
                return;
            }
            output.AddRange(toSphere(a));
            output.AddRange(toSphere(b));
            output.AddRange(toSphere(c));
        }

        /// <summary>Triangulates a flat x0, y0, x1, y1, ... polygon and emits each face through <see cref="EmitTriangle"/>.</summary>
        static void EmitPolygon(double[] coordinates, int[] holeIndices, Func<(double X, double Y), double[]> toSphere, List<double> output)
        {
            List<int> faces = Earcut.Triangulate(coordinates, holeIndices, 2);
            for (int ndx = 0; ndx < faces.Count; ndx += 3)
            {
                int ia = faces[ndx] * 2, ib = faces[ndx + 1] * 2, ic = faces[ndx + 2] * 2;
                EmitTriangle(
                    (coordinates[ia], coordinates[ia + 1]),
                    (coordinates[ib], coordinates[ib + 1]),
                    (coordinates[ic], coordinates[ic + 1]),
                    toSphere, output, 0);
            }
        }

        /// <summary>
        /// The total signed longitude swept while walking a ring: about 0 for an ordinary ring, and about 360 degrees
        /// either way for a ring that encloses a pole, as Antarctica's coastline does. The pole is inside such a ring
        /// but is not one of its vertices, so a triangulation in lon/lat fills the ring inside out.
        /// </summary>
        static double ComputeLongitudeWinding((double Lon, double Lat)[] ring)
        {
            double winding = 0;
            for (int ndx = 0; ndx < ring.Length; ndx++)
            {
                double delta = ring[(ndx + 1) % ring.Length].Lon - ring[ndx].Lon;
                if (delta > 180) delta -= 360;
                else if (delta < -180) delta += 360;
                winding += delta;
            }
            return winding;
        }

        /// <summary>
        /// Fills a ring that encloses a pole. The ring is projected azimuthally about the pole, which makes it an
        /// ordinary planar polygon with the pole inside it. The faces are subdivided in that plane too. The projection
        /// is continuous across the antimeridian, so the ring needs no <see cref="UnwrapAntimeridian"/>.
        /// </summary>
        static void TriangulatePoleCap((double Lon, double Lat)[] ring, List<double> output)
        {
            (double Lon, double Lat)[] points = StripClosingPoint(ring);
            if (points.Length < 3)
                return;
            double latSum = 0;
            foreach ((_, double lat) in points)
                latSum += lat;
            int poleSign = latSum < 0 ? -1 : 1;

            // In the projection plane, a point's distance from the origin (rho) is its angular distance from the
            // enclosed pole in degrees, and its angle is its longitude.
            double[] coordinates = new double[points.Length * 2];
            for (int ndx = 0; ndx < points.Length; ndx++)
            {
                double rho   = poleSign < 0 ? points[ndx].Lat + 90 : 90 - points[ndx].Lat;
                double theta = points[ndx].Lon * Deg;
                coordinates[ndx * 2]     = rho * Math.Cos(theta);
                coordinates[ndx * 2 + 1] = rho * Math.Sin(theta);
            }

            EmitPolygon(coordinates, null, point =>
            {
                double rho = Math.Sqrt(point.X * point.X + point.Y * point.Y);
                double lat = poleSign < 0 ? rho - 90 : 90 - rho;
                double lon = Math.Atan2(point.Y, point.X) / Deg;
                return LatLonToVec3(lat, lon, FillR);
            }, output);
        }

        /// <summary>Triangulates one polygon, an outer ring and its holes, in lon/lat and appends its faces' sphere positions.</summary>
        static void TriangulatePolygon(List<(double Lon, double Lat)[]> rings, List<double> output)
        {
            List<(double Lon, double Lat)[]> stripped = rings.Select(StripClosingPoint).ToList();
            if (stripped[0].Length < 3)
                return;

            // Holes are ignored for a pole cap. The only such land mass, Antarctica, has none in this dataset.
            if (Math.Abs(ComputeLongitudeWinding(stripped[0])) > 180)
            {
                TriangulatePoleCap(stripped[0], output);
                return;
            }

            List<(double Lon, double Lat)[]> unwrapped = UnwrapAntimeridian(stripped);
            List<double> coordinates = new List<double>();
            List<int> holeIndices = new List<int>();
            for (int ringNdx = 0; ringNdx < unwrapped.Count; ringNdx++)
            {
                if (ringNdx > 0)
                    holeIndices.Add(coordinates.Count / 2);
                foreach ((double lon, double lat) in unwrapped[ringNdx])
                {
                    coordinates.Add(lon);
                    coordinates.Add(lat);
                }
            }

            EmitPolygon(coordinates.ToArray(), holeIndices.Count > 0 ? holeIndices.ToArray() : null, point => LatLonToVec3(point.Y, point.X, FillR), output);
        }

        sealed class Edge
        {
            public (double Lon, double Lat) A;
            public (double Lon, double Lat) B;
            public int Count;
            public int Bloc;
            public bool BetweenBlocs;
        }

        /// <summary>Counts each border segment of a polygon, and notes whether polygons of different blocs share it.</summary>
        static void RegisterEdges(List<(double Lon, double Lat)[]> rings, int bloc, Dictionary<string, Edge> edgesByKey, List<Edge> edges)
        {
            // Unwrapped the same way as the fills, so a polygon that crosses the antimeridian (Russia, Fiji) does not
            // emit a coastline or frontier chord straight across the globe.
            foreach ((double Lon, double Lat)[] ring in UnwrapAntimeridian(rings.Select(StripClosingPoint).ToList()))
            {
                for (int ndx = 0; ndx < ring.Length; ndx++)
                {
                    (double Lon, double Lat) a = ring[ndx], b = ring[(ndx + 1) % ring.Length];
                    string ka = FormattableString.Invariant($"{a.Lon:F4},{a.Lat:F4}");
                    string kb = FormattableString.Invariant($"{b.Lon:F4},{b.Lat:F4}");
                    string key = string.CompareOrdinal(ka, kb) < 0 ? ka + "|" + kb : kb + "|" + ka;
                    if (!edgesByKey.TryGetValue(key, out Edge edge))
                    {
                        edge = new Edge { A = a, B = b, Count = 1, Bloc = bloc };
                        edgesByKey.Add(key, edge);
                        edges.Add(edge);
                    }
                    else
                    {
                        edge.Count++;
                        if (bloc != edge.Bloc)
                            edge.BetweenBlocs = true;
                    }
                }
            }
        }

        #endregion

        static WorldData Bake(List<Country> countries)
        {
            List<double>[] fillsByBloc = AllBlocs.Select(_ => new List<double>()).ToArray();
            Dictionary<string, Edge> edgesByKey = new Dictionary<string, Edge>();
            List<Edge> edges = new List<Edge>();

            foreach (Country country in countries)
            {
                bool isAntarctica = country.Name == "Antarctica";
                foreach (List<(double Lon, double Lat)[]> polygon in country.Polygons)
                {
                    // The bloc is the nearest seed to this polygon's 3D centroid, not the whole country's, so a
                    // country's far-flung territories land in their own region: French Guiana joins SOUTHAM instead
                    // of inheriting EURO from mainland France.
                    double[] centroid = { 0, 0, 0 };
                    foreach ((double lon, double lat) in polygon[0])
                    {
                        double[] v = LatLonToVec3(lat, lon, 1);
                        centroid[0] += v[0];
                        centroid[1] += v[1];
                        centroid[2] += v[2];
                    }
                    int bloc = isAntarctica ? AntarcticaId : ComputeBlocOfDirection(Normalize(centroid));

                    TriangulatePolygon(polygon, fillsByBloc[bloc]);
                    RegisterEdges(polygon, bloc, edgesByKey, edges);
                }
            }

            // The fills of all blocs in one position buffer, split into one contiguous group per bloc. A client
            // colours each group with a single material, so the fills carry no per-vertex colour.
            List<double> fillPositions = new List<double>();
            List<WorldFillGroup> fillGroups = new List<WorldFillGroup>();
            for (int bloc = 0; bloc < fillsByBloc.Length; bloc++)
            {
                if (fillsByBloc[bloc].Count == 0)
                    continue;
                fillGroups.Add(new WorldFillGroup(bloc, startVertex: fillPositions.Count / 3, vertexCount: fillsByBloc[bloc].Count / 3));
                fillPositions.AddRange(fillsByBloc[bloc]);
            }

            // An edge of a single polygon is coastline, tinted with its bloc's colour. An edge shared by polygons of
            // different blocs is a frontier. An edge shared within one bloc is dropped.
            List<double> coastPositions = new List<double>(), coastColors = new List<double>(), frontierPositions = new List<double>();
            foreach (Edge edge in edges)
            {
                if (edge.Count == 1)
                {
                    double[] rgb = HexToRgb(AllBlocs[edge.Bloc].ColorHex).Select(channel => channel * 0.85).ToArray();
                    coastPositions.AddRange(LatLonToVec3(edge.A.Lat, edge.A.Lon, CoastR));
                    coastPositions.AddRange(LatLonToVec3(edge.B.Lat, edge.B.Lon, CoastR));
                    coastColors.AddRange(rgb);
                    coastColors.AddRange(rgb);
                }
                else if (edge.BetweenBlocs)
                {
                    frontierPositions.AddRange(LatLonToVec3(edge.A.Lat, edge.A.Lon, FrontR));
                    frontierPositions.AddRange(LatLonToVec3(edge.B.Lat, edge.B.Lon, FrontR));
                }
            }

            // The grid: parallels and meridians every 20 degrees, in 6 degree segments.
            List<double> gridPositions = new List<double>();
            void AddGridSegment(double lat0, double lon0, double lat1, double lon1)
            {
                gridPositions.AddRange(LatLonToVec3(lat0, lon0, GridR));
                gridPositions.AddRange(LatLonToVec3(lat1, lon1, GridR));
            }
            for (int lat = -80; lat <= 80; lat += 20)
                for (int lon = -180; lon < 180; lon += 6)
                    AddGridSegment(lat, lon, lat, lon + 6);
            for (int lon = -180; lon < 180; lon += 20)
                for (int lat = -84; lat < 84; lat += 6)
                    AddGridSegment(lat, lon, lat + 6, lon);

            // Clients refer to blocs and cities by id. A bloc's id is its index in AllBlocs, and a city's its index
            // in Cities.
            List<WorldBloc> blocs = AllBlocs.Select((bloc, id) => new WorldBloc(id, bloc.Name, bloc.ColorHex)).ToList();
            List<WorldCity> cities = Cities.Select((city, id) =>
            {
                double[] position = LatLonToVec3(city.Lat, city.Lon);
                return new WorldCity(id, ComputeBlocAt(city.Lat, city.Lon), city.Name, (float)position[0], (float)position[1], (float)position[2]);
            }).ToList();

            return new WorldData(blocs, cities, Round(fillPositions), fillGroups, Round(frontierPositions), Round(coastPositions), Round(coastColors), Round(gridPositions));
        }

        /// <summary>The values to three decimals, which is finer than a client can show and keeps the file small once compressed.</summary>
        static float[] Round(List<double> values) => values.Select(value => (float)(Math.Floor(value * 1000 + 0.5) / 1000)).ToArray();
    }
}
