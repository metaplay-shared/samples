using System.Collections.Generic;
using System.Linq;
using Game.Logic;
using Metaplay.Core;

namespace Game.ClientCore
{
    /// <summary>
    /// Where a match's nations and cities are on the baked globe. A match's cities carry no position of their own, so
    /// the layout gives each nation a bloc with at least <see cref="MatchModel.CitiesPerNation"/> cities, and each of
    /// the nation's cities a world city id of that bloc.
    ///
    /// The blocs are shuffled with a seed from the match id and the nations' ids. The same players therefore get
    /// different blocs in their next match, and every client builds the same layout for a match.
    /// </summary>
    public sealed class MatchGlobeLayout
    {
        private readonly Dictionary<EntityId, WorldTopology.BlocInfo> _blocOfNation = new Dictionary<EntityId, WorldTopology.BlocInfo>();
        private readonly Dictionary<int, (EntityId Nation, int CityIndex)> _cityOwner = new Dictionary<int, (EntityId, int)>();

        private MatchGlobeLayout() { }

        public int GetBlocId(EntityId nation) => _blocOfNation[nation].Id;

        public string GetBlocColor(EntityId nation) => _blocOfNation[nation].ColorHex;

        /// <summary> The name of the nation's bloc, such as "NORAM". </summary>
        public string GetBlocName(EntityId nation) => _blocOfNation[nation].Name;

        public int GetCityId(EntityId nation, int cityIndex) => _blocOfNation[nation].CityIds[cityIndex];

        /// <summary>
        /// The inverse of <see cref="GetCityId"/>: the nation and city index a world city id belongs to. Returns false for
        /// a city of no nation.
        /// </summary>
        public bool TryResolveCity(int worldCityId, out EntityId nation, out int cityIndex)
        {
            if (_cityOwner.TryGetValue(worldCityId, out (EntityId Nation, int CityIndex) owner))
            {
                nation = owner.Nation;
                cityIndex = owner.CityIndex;
                return true;
            }
            nation = EntityId.None;
            cityIndex = -1;
            return false;
        }

        public static MatchGlobeLayout Build(MatchModel match, WorldTopology topology)
        {
            MatchGlobeLayout layout = new MatchGlobeLayout();

            List<EntityId> nations = match.Nations.Keys.ToList();
            IReadOnlyList<WorldTopology.BlocInfo> playable = topology.GetPlayableBlocs(MatchModel.CitiesPerNation);

            ulong seed = match.EntityId.Value;
            foreach (EntityId nation in nations)
                seed ^= nation.Value;

            // Nations take the shuffled blocs in seat order. A bake with fewer playable blocs than the match has
            // nations fails below with an index out of range.
            WorldTopology.BlocInfo[] shuffled = playable.ToArray();
            RandomPCG.CreateFromSeed(seed).ShuffleInPlace(shuffled);

            for (int n = 0; n < nations.Count; n++)
            {
                EntityId nationId = nations[n];
                WorldTopology.BlocInfo bloc = shuffled[n];
                int cityCount = match.Nations[nationId].Cities.Count;

                for (int c = 0; c < cityCount; c++)
                    layout._cityOwner[bloc.CityIds[c]] = (nationId, c);

                layout._blocOfNation[nationId] = bloc;
            }

            return layout;
        }
    }
}
