using Game.ClientCore;
using System;
using System.Linq;
using UnityEngine;

namespace Game.UnityClient.Globe
{
    /// <summary>
    /// The baked globe (<c>ClientAssets/Globe/world.bin</c>) as Unity assets: the blocs, the cities, and the meshes of
    /// the land fills, coastlines, frontiers and grid. <c>WorldDataImporter</c> makes it when Unity imports the file,
    /// so the client reads no globe data at run time.
    ///
    /// Positions are in Unity's left-handed space: the bake's right-handed x, y, z become x, y, -z.
    /// </summary>
    public sealed class GlobeAsset : ScriptableObject
    {
        /// <summary>A region of the globe that a nation plays on.</summary>
        [Serializable]
        public struct Bloc
        {
            public int    Id;
            public string Name;
            /// <summary>The bloc's colour, as "#rrggbb" (<see cref="ParseColor"/>).</summary>
            public string ColorHex;
        }

        /// <summary>A city on the globe's surface.</summary>
        [Serializable]
        public struct City
        {
            public int     Id;
            public int     BlocId;
            public string  Name;
            /// <summary>The city's position on the globe's surface, <see cref="WorldData.Radius"/> from its centre.</summary>
            public Vector3 Position;
        }

        [SerializeField] Bloc[] _blocs;
        [SerializeField] City[] _cities;
        [SerializeField] Mesh   _fills;
        [SerializeField] Mesh   _coastlines;
        [SerializeField] Mesh   _frontiers;
        [SerializeField] Mesh   _grid;

        /// <summary>The blocs, indexed by id.</summary>
        public Bloc[] Blocs => _blocs;

        /// <summary>The cities, indexed by id.</summary>
        public City[] Cities => _cities;

        /// <summary>The land, as triangles coloured by bloc.</summary>
        public Mesh Fills => _fills;

        /// <summary>The coastlines, as lines with a colour per vertex.</summary>
        public Mesh Coastlines => _coastlines;

        /// <summary>The borders between blocs, as lines.</summary>
        public Mesh Frontiers => _frontiers;

        /// <summary>The latitude and longitude grid, as lines.</summary>
        public Mesh Grid => _grid;

        /// <summary>The importer's way to fill a new asset.</summary>
        public void Initialize(Bloc[] blocs, City[] cities, Mesh fills, Mesh coastlines, Mesh frontiers, Mesh grid)
        {
            _blocs      = blocs;
            _cities     = cities;
            _fills      = fills;
            _coastlines = coastlines;
            _frontiers  = frontiers;
            _grid       = grid;
        }

        /// <summary>The blocs and the cities each one owns, for placing a match's nations (<see cref="MatchGlobeLayout"/>).</summary>
        public WorldTopology CreateTopology() =>
            WorldTopology.Create(
                _blocs.Select(bloc => (bloc.Id, bloc.Name, bloc.ColorHex)),
                _cities.Select(city => (city.Id, city.BlocId)));

        /// <summary>The colour of the bloc a city is in.</summary>
        public Color GetCityColor(int cityId) => ParseColor(_blocs[_cities[cityId].BlocId].ColorHex);

        /// <summary>A position or direction in the bake's right-handed space, in Unity's left-handed space.</summary>
        public static Vector3 ConvertToUnitySpace(float x, float y, float z) => new Vector3(x, y, -z);

        /// <summary>A colour from its "#rrggbb" form, as the baked globe and <see cref="MatchGlobeLayout.GetBlocColor"/> give it.</summary>
        public static Color ParseColor(string colorHex) =>
            ColorUtility.TryParseHtmlString(colorHex, out Color color) ? color : Color.magenta;
    }
}
