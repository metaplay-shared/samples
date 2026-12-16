using Game.Logic;
using Metaplay.Core;
using NUnit.Framework;
using WebClient.Components;

namespace WebClient.Tests;

/// <summary>What an island's window works out from the config and the chart (IslandWindowModel).</summary>
[TestFixture]
public class IslandWindowModelTests
{
    static readonly EnemyId  Bandit = EnemyId.FromString("bandit");
    static readonly EnemyId  Archer = EnemyId.FromString("archer");
    static readonly EnemyId  Brute  = EnemyId.FromString("brute");
    static readonly IslandId Stair  = IslandId.FromString("stair");
    static readonly IslandId Court  = IslandId.FromString("court");

    static EntityId Player(ulong value) => EntityId.Create(EntityKindCore.Player, value);
    static EntityId Battle(ulong value) => EntityId.Create(EntityKindGame.Battle, value);

    [Test]
    public void Foes_AreTheKindsInTheOrderTheyFirstCome_OverTheRoundsABattleHas()
    {
        List<List<WaveSpawn>> waves = new List<List<WaveSpawn>>
        {
            new List<WaveSpawn> { new WaveSpawn(Archer, 'a'), new WaveSpawn(Bandit, 'b') },
            new List<WaveSpawn> { new WaveSpawn(Bandit, 'a'), new WaveSpawn(Bandit, 'b'), new WaveSpawn(Archer, 'c') },
            // A wave past the round cap: no battle reaches it.
            new List<WaveSpawn> { new WaveSpawn(Brute, 'a') },
        };

        Assert.That(IslandWindowModel.Foes(round => waves[round - 1], waves.Count, roundCap: 2), Is.EqualTo(new[] { Archer, Bandit }));
    }

    [Test]
    public void Foes_OfAnIslandWithFewerWavesThanRounds_AreThoseOfItsWaves()
    {
        List<WaveSpawn> wave = new List<WaveSpawn> { new WaveSpawn(Brute, 'a') };

        Assert.That(IslandWindowModel.Foes(_ => wave, waveCount: 1, roundCap: 6), Is.EqualTo(new[] { Brute }));
        Assert.That(IslandWindowModel.Foes(_ => wave, waveCount: 0, roundCap: 6), Is.Empty);
    }

    [Test]
    public void WaitingAt_AreTheShipsSearchingAtTheIsland_LongestWaitingFirst()
    {
        EntityId me = Player(1);
        List<ChartShip> ships = new List<ChartShip>
        {
            Ship(Player(2), ShipState.Searching, endsAt: 30, Stair),
            Ship(me,        ShipState.Searching, endsAt: 5,  Stair),
            Ship(Player(3), ShipState.Port,      endsAt: 0,  null),
            Ship(Player(4), ShipState.Searching, endsAt: 10, null),
            Ship(Player(5), ShipState.Battle,    endsAt: 0,  null),
            Ship(Player(6), ShipState.Searching, endsAt: 20, Court),
        };

        List<ChartShip> waiting = IslandWindowModel.WaitingAt(ships, Stair);

        Assert.That(waiting.Select(ship => ship.PlayerId), Is.EqualTo(new[] { me, Player(2) }));
        Assert.That(IslandWindowModel.NextPartner(ships, me)?.PlayerId, Is.EqualTo(Player(4)), "the other player who has waited longest, at any island");
        Assert.That(IslandWindowModel.NextPartner(ships.Take(1), Player(2)), Is.Null);
    }

    [Test]
    public void BattlesOn_AreTheIslandsBattles()
    {
        List<ChartBattle> battles = new List<ChartBattle>
        {
            new ChartBattle { Id = Battle(2), Island = Stair },
            new ChartBattle { Id = Battle(1), Island = Court },
            new ChartBattle { Id = Battle(3), Island = Stair },
        };

        Assert.That(IslandWindowModel.BattlesOn(battles, Stair).Select(battle => battle.Id), Is.EquivalentTo(new[] { Battle(2), Battle(3) }));
        Assert.That(IslandWindowModel.BattlesOn(battles, IslandId.FromString("isle")), Is.Empty);
    }

    static ChartShip Ship(EntityId player, ShipState state, int endsAt, IslandId? island)
        => new ChartShip { PlayerId = player, State = state, SearchEndsAt = MetaTime.FromMillisecondsSinceEpoch(endsAt * 1000L), SearchIsland = island };
}
