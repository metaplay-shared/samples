// The web client builds without nullable annotations. WebClient.Tests, which compiles this file in, builds with them.
#nullable disable

using Game.Logic;
using Metaplay.Core;

namespace WebClient.Components;

/// <summary>
/// What an island's window (IslandWindow.razor) works out from the game config and the Sea Chart.
/// It needs no browser (IslandWindowModelTests).
/// </summary>
public static class IslandWindowModel
{
    /// <summary>
    /// The kinds of foe an island's waves bring, in the order they first come. Only the waves of the rounds a battle has
    /// count: a sheet may hold more waves than <paramref name="roundCap"/>. <paramref name="waveFor"/> gives a round's
    /// wave, as <see cref="IslandInfo.WaveFor"/> does.
    /// </summary>
    public static List<EnemyId> Foes(Func<int, List<WaveSpawn>> waveFor, int waveCount, int roundCap)
        => Enumerable.Range(1, Math.Min(waveCount, roundCap))
            .SelectMany(waveFor)
            .Select(spawn => spawn.Enemy)
            .Distinct()
            .ToList();

    /// <summary>
    /// The other player the queue pairs the player's next search for a partner with: the one who has waited longest, at
    /// any island. Null when nobody else waits.
    /// </summary>
    public static ChartShip NextPartner(IEnumerable<ChartShip> ships, EntityId me)
        => ships
            .Where(ship => ship.State == ShipState.Searching && ship.PlayerId != me)
            .OrderBy(ship => ship.SearchEndsAt)
            .ThenBy(ship => ship.PlayerId)
            .FirstOrDefault();

    /// <summary>The ships that wait at an island for a second player, the player's own among them, longest waiting first.</summary>
    public static List<ChartShip> WaitingAt(IEnumerable<ChartShip> ships, IslandId island)
        => ships
            .Where(ship => ship.State == ShipState.Searching && ship.SearchIsland == island)
            .OrderBy(ship => ship.SearchEndsAt)
            .ThenBy(ship => ship.PlayerId)
            .ToList();

    /// <summary>The battles on an island, running and just ended, in id order.</summary>
    public static List<ChartBattle> BattlesOn(IEnumerable<ChartBattle> battles, IslandId island)
        => battles
            .Where(battle => battle.Island == island)
            .OrderBy(battle => battle.Id)
            .ToList();
}
