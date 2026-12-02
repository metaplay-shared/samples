using Game.ClientCore;
using Game.Logic;
using Game.UnityClient.Globe;
using NUnit.Framework;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Game.UnityClient.Tests
{
    /// <summary>
    /// The baked globe as the client imports it (<c>WorldDataImporter</c>): the same blocs, cities and geometry as the
    /// file, read under Unity's Mono the way the web client reads it, in Unity's left-handed space.
    /// </summary>
    public class GlobeImportTests
    {
        const string WorldPath = "Packages/io.metaplay.samples.megaton.clientassets/Globe/world.bin";

        static GlobeAsset LoadGlobe() => AssetDatabase.LoadAssetAtPath<GlobeAsset>(WorldPath);

        static WorldData ReadWorld() => WorldData.Deserialize(File.ReadAllBytes(Path.GetFullPath(WorldPath)));

        [Test]
        public void TheGlobeImportsAsAGlobeAsset()
        {
            Assert.That(LoadGlobe(), Is.Not.Null, $"{WorldPath} should import with WorldDataImporter");
        }

        [Test]
        public void TheImportedBlocsAndCitiesAreTheBakedOnes()
        {
            GlobeAsset globe = LoadGlobe();
            WorldData  world = ReadWorld();

            Assert.That(globe.Blocs.Select(bloc => (bloc.Id, bloc.Name, bloc.ColorHex)),
                Is.EqualTo(world.Blocs.Select(bloc => (bloc.Id, bloc.Name, bloc.ColorHex))));
            Assert.That(globe.Cities, Has.Length.EqualTo(world.Cities.Count));
            foreach (WorldCity city in world.Cities)
            {
                GlobeAsset.City imported = globe.Cities[city.Id];
                Assert.That((imported.Id, imported.BlocId, imported.Name), Is.EqualTo((city.Id, city.BlocId, city.Name)));
                Assert.That(Vector3.Distance(imported.Position, new Vector3(city.X, city.Y, -city.Z)), Is.LessThan(1e-3f), city.Name);
            }
        }

        [Test]
        public void TheMeshesHoldEveryBakedVertex()
        {
            GlobeAsset globe = LoadGlobe();
            WorldData  world = ReadWorld();

            Assert.That(globe.Fills.vertexCount, Is.EqualTo(world.FillPositions.Length / 3));
            Assert.That(globe.Fills.GetTopology(0), Is.EqualTo(MeshTopology.Triangles));
            Assert.That(globe.Coastlines.vertexCount, Is.EqualTo(world.CoastlinePositions.Length / 3));
            Assert.That(globe.Frontiers.vertexCount, Is.EqualTo(world.FrontierPositions.Length / 3));
            Assert.That(globe.Grid.vertexCount, Is.EqualTo(world.GridPositions.Length / 3));
            foreach (Mesh lines in new[] { globe.Coastlines, globe.Frontiers, globe.Grid })
                Assert.That(lines.GetTopology(0), Is.EqualTo(MeshTopology.Lines), lines.name);
        }

        [Test]
        public void TheGlobeHasABlocForEveryNationOfAFullMatch()
        {
            WorldTopology topology = LoadGlobe().CreateTopology();

            Assert.That(topology.GetPlayableBlocs(MatchModel.CitiesPerNation), Has.Count.GreaterThanOrEqualTo(MatchModel.NationsPerMatch));
        }
    }
}
