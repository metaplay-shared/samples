using Game.ClientCore;
using Game.UnityClient.Globe;
using Metaplay.Core;
using System.IO;
using System.Linq;
using UnityEditor.AssetImporters;
using UnityEngine;
using UnityEngine.Rendering;

namespace Game.UnityClient.Editor
{
    /// <summary>
    /// Imports the baked globe, <c>ClientAssets/Globe/world.bin</c>, a MetaSerialized <see cref="WorldData"/>, as a
    /// <see cref="GlobeAsset"/> with its meshes as sub-assets. It is an override importer for <c>.bin</c> files: the
    /// file's <c>.meta</c> selects it, so other <c>.bin</c> files keep Unity's default importer.
    ///
    /// Reading the file needs the SDK's serializer, which the Metaplay editor integration initializes when scripts load.
    /// </summary>
    [ScriptedImporter(version: 1, exts: null, overrideExts: new[] { "bin" })]
    public sealed class WorldDataImporter : ScriptedImporter
    {
        public override void OnImportAsset(AssetImportContext ctx)
        {
            if (!MetaplayCore.IsInitialized)
            {
                ctx.LogImportError("The Metaplay SDK is not initialized, so the globe cannot be read. Fix the SDK's initialization errors in the Console, then reimport.");
                return;
            }

            WorldData world = WorldData.Deserialize(File.ReadAllBytes(ctx.assetPath));
            GlobeAsset globe = CreateGlobe(world);

            ctx.AddObjectToAsset("globe", globe);
            ctx.SetMainObject(globe);
            foreach (Mesh mesh in new[] { globe.Fills, globe.Coastlines, globe.Frontiers, globe.Grid })
                ctx.AddObjectToAsset(mesh.name, mesh);
        }

        /// <summary>The globe asset of <paramref name="world"/>, with its meshes, not yet added to an import.</summary>
        static GlobeAsset CreateGlobe(WorldData world)
        {
            GlobeAsset.Bloc[] blocs = world.Blocs
                .OrderBy(bloc => bloc.Id)
                .Select(bloc => new GlobeAsset.Bloc { Id = bloc.Id, Name = bloc.Name, ColorHex = bloc.ColorHex })
                .ToArray();
            GlobeAsset.City[] cities = world.Cities
                .OrderBy(city => city.Id)
                .Select(city => new GlobeAsset.City { Id = city.Id, BlocId = city.BlocId, Name = city.Name, Position = GlobeAsset.ConvertToUnitySpace(city.X, city.Y, city.Z) })
                .ToArray();

            // The fills carry their bloc's colour per vertex, so the land draws with one material. Vertex colours reach the
            // shader as they are, so they are stored in linear space, like the coastlines' baked colours.
            Color[] fillColors = new Color[world.FillPositions.Length / 3];
            foreach (WorldFillGroup group in world.FillGroups)
            {
                Color color = GlobeAsset.ParseColor(blocs[group.BlocId].ColorHex).linear;
                for (int ndx = 0; ndx < group.VertexCount; ndx++)
                    fillColors[group.StartVertex + ndx] = color;
            }

            GlobeAsset globe = ScriptableObject.CreateInstance<GlobeAsset>();
            globe.name = "Globe";
            globe.Initialize(
                blocs,
                cities,
                fills:      CreateMesh("Fills", world.FillPositions, fillColors, MeshTopology.Triangles),
                coastlines: CreateMesh("Coastlines", world.CoastlinePositions, CreateColors(world.CoastlineColors), MeshTopology.Lines),
                frontiers:  CreateMesh("Frontiers", world.FrontierPositions, colors: null, MeshTopology.Lines),
                grid:       CreateMesh("Grid", world.GridPositions, colors: null, MeshTopology.Lines));
            return globe;
        }

        /// <summary>A mesh of baked positions, three floats per vertex, drawn in order as <paramref name="topology"/>.</summary>
        static Mesh CreateMesh(string name, float[] positions, Color[] colors, MeshTopology topology)
        {
            int       vertexCount = positions.Length / 3;
            Vector3[] vertices    = new Vector3[vertexCount];
            for (int ndx = 0; ndx < vertexCount; ndx++)
                vertices[ndx] = GlobeAsset.ConvertToUnitySpace(positions[ndx * 3], positions[ndx * 3 + 1], positions[ndx * 3 + 2]);

            Mesh mesh = new Mesh { name = name, indexFormat = IndexFormat.UInt32 };
            mesh.vertices = vertices;
            if (colors != null)
                mesh.colors = colors;
            mesh.SetIndices(Enumerable.Range(0, vertexCount).ToArray(), topology, submesh: 0);
            mesh.RecalculateBounds();
            mesh.UploadMeshData(markNoLongerReadable: true);
            return mesh;
        }

        /// <summary>Colours of r, g, b triples from 0 to 1.</summary>
        static Color[] CreateColors(float[] rgb)
        {
            Color[] colors = new Color[rgb.Length / 3];
            for (int ndx = 0; ndx < colors.Length; ndx++)
                colors[ndx] = new Color(rgb[ndx * 3], rgb[ndx * 3 + 1], rgb[ndx * 3 + 2]);
            return colors;
        }
    }
}
