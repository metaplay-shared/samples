using System;
using System.Collections.Generic;
using System.Linq;
using Game.Logic;
using Metaplay.Core;

namespace Game.ClientCore
{
    /// <summary>
    /// Creates the <see cref="SceneState"/> of a <see cref="MatchModel"/> for the globe renderer, with a
    /// <see cref="MatchGlobeLayout"/> to resolve nations and cities to world ids. <see cref="MatchSceneSource"/> calls
    /// it when a new scene is due.
    /// </summary>
    public static class MatchSceneMapper
    {
        /// <summary>
        /// <paramref name="armedWarhead"/> is the warhead the local player has armed, or null. While it is set, the
        /// scene marks as targetable the cities that <see cref="MatchModel.TryLaunch"/> accepts as its target.
        /// </summary>
        public static SceneState Build(MatchModel match, MatchGlobeLayout layout, EntityId selfNation, double currentTickFractional, WarheadType? armedWarhead)
        {
            // The scene lists only the cities of the match's nations. The renderer hides every city a scene does not
            // list.
            List<CityView> cities = new List<CityView>();
            foreach ((EntityId nationId, MatchNationState nation) in match.Nations)
            {
                for (int cityIndex = 0; cityIndex < nation.Cities.Count; cityIndex++)
                {
                    CityState city = nation.Cities[cityIndex];
                    cities.Add(new CityView
                    {
                        Id         = layout.GetCityId(nationId, cityIndex),
                        Alive      = !city.IsDestroyed,
                        Population = city.Population,
                        Targetable = armedWarhead is WarheadType warhead
                            && match.TryLaunch(selfNation, warhead, nationId, cityIndex, commit: false).IsSuccess,
                    });
                }
            }

            // The match resolves no impacts after the round ends, so a missile still in flight then never lands, and
            // the scene does not list it.
            List<MissileView> missiles = new List<MissileView>();
            foreach (InFlightMissile missile in match.Phase == MatchPhase.Ended ? Enumerable.Empty<InFlightMissile>() : match.Missiles)
            {
                missiles.Add(new MissileView
                {
                    Id          = missile.Id,
                    FromCityId  = layout.GetCityId(missile.Owner, missile.SourceCityIndex),
                    ToCityId    = layout.GetCityId(missile.TargetNation, missile.TargetCityIndex),
                    LaunchTick  = missile.LaunchTick,
                    ImpactTick  = missile.ImpactTick,
                    Megatons    = MatchModel.GetWarheadSpec(missile.Warhead).Megatons,
                });
            }

            int selfBlocId = match.Nations.ContainsKey(selfNation) ? layout.GetBlocId(selfNation) : -1;

            return new SceneState
            {
                CurrentTickFractional = currentTickFractional,
                SelfBlocId     = selfBlocId,
                Cities         = cities,
                Missiles       = missiles,
            };
        }
    }
}
