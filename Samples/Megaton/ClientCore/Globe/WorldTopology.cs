using System;
using System.Collections.Generic;
using System.Linq;

namespace Game.ClientCore
{
    /// <summary>
    /// The baked globe's topology: the blocs and the cities each one owns. A match's nations are placed on it
    /// (<see cref="MatchGlobeLayout"/>). A client builds it from the baked globe it loads
    /// (<see cref="WorldData.CreateTopology"/>).
    /// </summary>
    public sealed class WorldTopology
    {
        /// <summary> One bloc and the world city ids it owns, in ascending id order. </summary>
        public sealed class BlocInfo
        {
            public int Id { get; }
            public string Name { get; }
            public string ColorHex { get; }
            public IReadOnlyList<int> CityIds { get; }

            public BlocInfo(int id, string name, string colorHex, IReadOnlyList<int> cityIds)
            {
                Id = id;
                Name = name;
                ColorHex = colorHex;
                CityIds = cityIds;
            }
        }

        /// <summary> All blocs, in ascending id order. </summary>
        public IReadOnlyList<BlocInfo> Blocs { get; }

        private WorldTopology(IReadOnlyList<BlocInfo> blocs)
        {
            Blocs = blocs;
        }

        /// <summary> Blocs with at least <paramref name="minCities"/> cities, in ascending id order. </summary>
        public IReadOnlyList<BlocInfo> GetPlayableBlocs(int minCities) =>
            Blocs.Where(b => b.CityIds.Count >= minCities).ToList();

        /// <summary>
        /// The topology of the given blocs and cities, each city naming the bloc that owns it. The order they are
        /// given in does not matter.
        /// </summary>
        public static WorldTopology Create(IEnumerable<(int Id, string Name, string ColorHex)> blocs, IEnumerable<(int Id, int BlocId)> cities)
        {
            Dictionary<int, int[]> cityIdsByBloc = cities
                .GroupBy(city => city.BlocId)
                .ToDictionary(group => group.Key, group => group.Select(city => city.Id).OrderBy(id => id).ToArray());

            BlocInfo[] infos = blocs
                .OrderBy(bloc => bloc.Id)
                .Select(bloc => new BlocInfo(
                    bloc.Id,
                    bloc.Name,
                    bloc.ColorHex,
                    cityIdsByBloc.TryGetValue(bloc.Id, out int[] ids) ? ids : Array.Empty<int>()))
                .ToArray();

            return new WorldTopology(infos);
        }
    }
}
