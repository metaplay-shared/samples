using System.Numerics;
using Game.Logic;

namespace Game.ClientCore.Tests;

/// <summary>
/// The baked globe the clients ship (ClientAssets/Globe/world.bin), read the way a client reads it. A match is placed
/// on its blocs and cities, and every client builds its meshes from its geometry.
/// </summary>
[TestFixture]
public class WorldDataTests
{
    static readonly WorldData World = TestMatches.World;

    [Test]
    public void TheBakedFileIsWhatSerializingItsGlobeWrites()
    {
        // tools/GlobeBake writes world.bin with Serialize, so a globe read from it writes the same bytes back.
        byte[] bytes = File.ReadAllBytes(TestMatches.GlobeFile("world.bin"));
        Assert.That(WorldData.Deserialize(bytes).Serialize(), Is.EqualTo(bytes));
    }

    [Test]
    public void TheFillGroupsCoverTheFillsAsWholeTriangles()
    {
        int nextVertex = 0;
        foreach (WorldFillGroup group in World.FillGroups)
        {
            Assert.That(group.StartVertex, Is.EqualTo(nextVertex));
            Assert.That(group.VertexCount % 3, Is.EqualTo(0));
            Assert.That(World.Blocs.Select(bloc => bloc.Id), Does.Contain(group.BlocId));
            nextVertex += group.VertexCount;
        }
        Assert.That(nextVertex * 3, Is.EqualTo(World.FillPositions.Length));
        Assert.That(World.FillGroups.Select(group => group.BlocId), Is.Unique);
    }

    [Test]
    public void TheLinesAreWholeSegmentsAndEachCoastlineVertexHasAColour()
    {
        Assert.That(World.FrontierPositions.Length % 6, Is.EqualTo(0));
        Assert.That(World.CoastlinePositions.Length % 6, Is.EqualTo(0));
        Assert.That(World.GridPositions.Length % 6, Is.EqualTo(0));
        Assert.That(World.CoastlineColors, Has.Length.EqualTo(World.CoastlinePositions.Length));
        Assert.That(World.CoastlineColors, Is.All.InRange(0f, 1f));
    }

    [Test]
    public void TheGeometryLiesJustAboveTheGlobesSurface()
    {
        foreach (float[] positions in new[] { World.FillPositions, World.FrontierPositions, World.CoastlinePositions, World.GridPositions })
        {
            Assert.That(positions, Is.Not.Empty);
            for (int ndx = 0; ndx < positions.Length; ndx += 3)
            {
                double distance = Math.Sqrt(positions[ndx] * positions[ndx] + positions[ndx + 1] * positions[ndx + 1] + positions[ndx + 2] * positions[ndx + 2]);
                Assert.That(distance, Is.InRange(WorldData.Radius, WorldData.Radius * 1.01));
            }
        }
    }

    [Test]
    public void TheCitiesAreOnTheSurfaceInBlocsThatExist()
    {
        Assert.That(World.Cities.Select(city => city.Id), Is.EqualTo(Enumerable.Range(0, World.Cities.Count)), "a city's id is its index");
        Assert.That(World.Cities.Select(city => city.Name), Is.Unique);
        foreach (WorldCity city in World.Cities)
        {
            Assert.That(Math.Sqrt(city.X * city.X + city.Y * city.Y + city.Z * city.Z), Is.EqualTo(WorldData.Radius).Within(1e-3), city.Name);
            Assert.That(World.Blocs.Select(bloc => bloc.Id), Does.Contain(city.BlocId), city.Name);
        }
    }

    [Test]
    public void ThereAreEnoughPlayableBlocsForAFullMatch()
    {
        Assert.That(World.Blocs.Select(bloc => bloc.Id), Is.EqualTo(Enumerable.Range(0, World.Blocs.Count)), "a bloc's id is its index");
        Assert.That(World.Blocs.Select(bloc => bloc.ColorHex), Is.All.Match("^#[0-9a-f]{6}$"));

        // Each nation of a match gets a bloc of its own, with a world city for each of its cities.
        Assert.That(World.CreateTopology().GetPlayableBlocs(MatchModel.CitiesPerNation), Has.Count.GreaterThanOrEqualTo(MatchModel.NationsPerMatch));
    }

    [Test]
    public void TheTopologyGroupsTheCitiesByBloc()
    {
        WorldTopology topology = World.CreateTopology();

        Assert.That(topology.Blocs.Select(bloc => (bloc.Id, bloc.Name, bloc.ColorHex)), Is.EqualTo(World.Blocs.Select(bloc => (bloc.Id, bloc.Name, bloc.ColorHex))));
        foreach (WorldTopology.BlocInfo bloc in topology.Blocs)
            Assert.That(bloc.CityIds, Is.EqualTo(World.Cities.Where(city => city.BlocId == bloc.Id).Select(city => city.Id).OrderBy(id => id)), bloc.Name);
    }

    [Test]
    public void ALatitudeAndLongitudePointWhereTheBakePlacesThem()
    {
        // The latitudes and longitudes are the ones tools/GlobeBake places these two cities at.
        foreach ((string name, float lat, float lon) in new[] { ("GLOWINGTON", 38.0f, -122.0f), ("SABREMOUTH", -34.6f, -58.6f) })
        {
            WorldCity city      = World.Cities.Single(c => c.Name == name);
            Vector3   direction = WorldData.ComputeDirection(lat, lon);
            Assert.That(direction.Length(), Is.EqualTo(1f).Within(1e-5f), name);
            Assert.That(Vector3.Distance(direction * WorldData.Radius, new Vector3(city.X, city.Y, city.Z)), Is.LessThan(1e-3f), name);
        }

        Assert.That(Vector3.Distance(WorldData.ComputeDirection(90f, 0f), Vector3.UnitY), Is.LessThan(1e-6f), "north pole");
        Assert.That(Vector3.Distance(WorldData.ComputeDirection(0f, 0f), Vector3.UnitX), Is.LessThan(1e-6f), "0 N, 0 E");
    }

    [Test]
    public void TryParseLatLonReadsTwoNumbersInDegrees()
    {
        Assert.That(WorldData.TryParseLatLon("23,-30", out float lat, out float lon), Is.True);
        Assert.That((lat, lon), Is.EqualTo((23f, -30f)));
        Assert.That(WorldData.TryParseLatLon(" -7.5 , 10.25 ", out lat, out lon), Is.True);
        Assert.That((lat, lon), Is.EqualTo((-7.5f, 10.25f)));

        foreach (string? text in new[] { null, "", "23", "23,-30,1", "a,b", "91,0", "-90.5,0", "NaN,0", "0,Infinity" })
            Assert.That(WorldData.TryParseLatLon(text!, out _, out _), Is.False, text ?? "null");
    }
}
