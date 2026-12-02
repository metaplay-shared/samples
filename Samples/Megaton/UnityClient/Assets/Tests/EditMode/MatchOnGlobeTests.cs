using Game.ClientCore;
using Game.Logic;
using Game.UnityClient.Globe;
using Metaplay.Core;
using Metaplay.Core.MultiplayerEntity;
using NUnit.Framework;
using System.Linq;
using UnityEditor;

namespace Game.UnityClient.Tests
{
    /// <summary>
    /// The client code every engine shares runs under Unity's Mono on the imported globe. <c>ClientCore.Tests</c> tests
    /// its rules under .NET; this only proves that they compile and run here.
    /// </summary>
    public class MatchOnGlobeTests
    {
        [Test]
        public void AMatchOnTheImportedGlobeLaunchesAtAnEnemyCity()
        {
            EntityId[] nations = Enumerable.Range(1, MatchModel.NationsPerMatch)
                .Select(value => EntityId.Create(EntityKindCore.Player, (ulong)value))
                .ToArray();
            MatchModel match = new MatchModel();
            ((IMultiplayerModel)match).ResetTime(MetaTime.Epoch);
            foreach (EntityId nation in nations)
                match.AddNation(nation, new MatchNationState($"Nation {nation.Value}", Enumerable.Repeat(MatchModel.PopulationPerCity, MatchModel.CitiesPerNation)));
            match.Phase        = MatchPhase.Active;
            match.RoundEndTick = MatchModel.RoundDurationTicks;
            EntityId self  = nations[0];
            EntityId rival = nations[1];
            match.Nations[self].ReadyWarheads.Add(WarheadType.Mt20);

            WorldTopology    topology = AssetDatabase.LoadAssetAtPath<GlobeAsset>("Packages/io.metaplay.samples.megaton.clientassets/Globe/world.bin").CreateTopology();
            MatchGlobeLayout layout   = MatchGlobeLayout.Build(match, topology);
            MatchHud         hud      = new MatchHud();
            hud.Update(match, self, currentTickFractional: 0, MetaTime.Epoch);
            Assert.That(hud.ToggleArmed(WarheadType.Mt20), Is.True);

            SceneState scene = MatchSceneMapper.Build(match, layout, self, currentTickFractional: 0, hud.ArmedWarhead);
            Assert.That(scene.Cities.Count(city => city.Targetable), Is.EqualTo((nations.Length - 1) * MatchModel.CitiesPerNation));

            Assert.That(hud.TryLaunch(layout, layout.GetCityId(rival, 2), MetaTime.Epoch, out MatchHudLaunch launch), Is.True);
            Assert.That((launch.Warhead, launch.TargetNation, launch.TargetCityIndex), Is.EqualTo((WarheadType.Mt20, rival, 2)));
        }
    }
}
