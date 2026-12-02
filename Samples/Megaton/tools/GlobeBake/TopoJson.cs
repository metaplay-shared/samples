using System;
using System.Collections.Generic;
using System.Text.Json;

namespace Game.GlobeBake
{
    /// <summary>A country outline: its polygons, each an outer ring followed by its holes, as (longitude, latitude) points.</summary>
    internal sealed class Country
    {
        public string Name;
        public List<List<(double Lon, double Lat)[]>> Polygons = new List<List<(double Lon, double Lat)[]>>();
    }

    /// <summary>
    /// Reads the countries of a world-atlas TopoJSON file. TopoJSON stores each border once, as an arc of
    /// delta-encoded, quantized points, and a polygon's ring as a list of arcs, a negative index meaning the arc
    /// reversed. This decodes them the way topojson-client's <c>feature</c> does.
    /// </summary>
    internal static class TopoJson
    {
        public static List<Country> ReadCountries(string json)
        {
            using JsonDocument document = JsonDocument.Parse(json);
            JsonElement root = document.RootElement;

            JsonElement transform = root.GetProperty("transform");
            double scaleX = transform.GetProperty("scale")[0].GetDouble();
            double scaleY = transform.GetProperty("scale")[1].GetDouble();
            double translateX = transform.GetProperty("translate")[0].GetDouble();
            double translateY = transform.GetProperty("translate")[1].GetDouble();

            // Each arc's points are deltas from the previous point, in quantized units.
            List<(double Lon, double Lat)[]> arcs = new List<(double, double)[]>();
            foreach (JsonElement arc in root.GetProperty("arcs").EnumerateArray())
            {
                (double, double)[] points = new (double, double)[arc.GetArrayLength()];
                double x = 0, y = 0;
                int ndx = 0;
                foreach (JsonElement point in arc.EnumerateArray())
                {
                    x += point[0].GetDouble();
                    y += point[1].GetDouble();
                    points[ndx++] = (x * scaleX + translateX, y * scaleY + translateY);
                }
                arcs.Add(points);
            }

            List<Country> countries = new List<Country>();
            foreach (JsonElement geometry in root.GetProperty("objects").GetProperty("countries").GetProperty("geometries").EnumerateArray())
            {
                Country country = new Country();
                if (geometry.TryGetProperty("properties", out JsonElement properties) && properties.TryGetProperty("name", out JsonElement name))
                    country.Name = name.GetString();

                string type = geometry.GetProperty("type").GetString();
                if (type == "Polygon")
                    country.Polygons.Add(ReadPolygon(geometry.GetProperty("arcs"), arcs));
                else if (type == "MultiPolygon")
                {
                    foreach (JsonElement polygon in geometry.GetProperty("arcs").EnumerateArray())
                        country.Polygons.Add(ReadPolygon(polygon, arcs));
                }
                countries.Add(country);
            }
            return countries;
        }

        static List<(double Lon, double Lat)[]> ReadPolygon(JsonElement ringsOfArcs, List<(double Lon, double Lat)[]> arcs)
        {
            List<(double, double)[]> rings = new List<(double, double)[]>();
            foreach (JsonElement ringArcs in ringsOfArcs.EnumerateArray())
            {
                List<(double, double)> points = new List<(double, double)>();
                foreach (JsonElement arcIndex in ringArcs.EnumerateArray())
                {
                    int index = arcIndex.GetInt32();
                    (double, double)[] arc = arcs[index < 0 ? ~index : index];

                    // An arc starts where the previous one ended, so that point is listed once.
                    if (points.Count > 0)
                        points.RemoveAt(points.Count - 1);
                    int start = points.Count;
                    points.AddRange(arc);
                    if (index < 0)
                        points.Reverse(start, arc.Length);
                }
                // A ring has at least four points, the last repeating the first.
                while (points.Count < 4)
                    points.Add(points[0]);
                rings.Add(points.ToArray());
            }
            return rings;
        }
    }
}
