using Game.Logic;
using Game.Logic.Tests;
using Metaplay.Core;

namespace Game.ClientCore.Tests;

/// <summary>Matches and the baked globe for the tests.</summary>
static class TestMatches
{
    /// <summary>A file of the baked globe the clients ship (ClientAssets/Globe), copied next to the test assembly.</summary>
    public static string GlobeFile(string name) => Path.Combine(TestContext.CurrentContext.TestDirectory, "Globe", name);

    /// <summary>The baked globe the clients ship, read the way a client reads it.</summary>
    public static readonly WorldData World = WorldData.Deserialize(File.ReadAllBytes(GlobeFile("world.bin")));

    public static readonly WorldTopology Topology = World.CreateTopology();

    public static EntityId Nation(ulong value) => EntityId.Create(EntityKindCore.Player, value);

    /// <summary>An active round with the given nations seated in order, each with full cities and nothing ready.</summary>
    public static MatchModel Active(params EntityId[] nations) => TestModels.CreateActiveMatch(MatchModel.RoundDurationTicks, nations);
}
