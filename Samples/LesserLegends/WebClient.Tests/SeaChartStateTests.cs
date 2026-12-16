using Game.Logic;
using WebClient.Services;

namespace WebClient.Tests;

/// <summary>
/// What the client tells the 3D chart ahead of the chart's own reports (<c>Services/SeaChartState.cs</c>): the island of
/// the battle the player's search found, and that battle shown on the chart before the chart reports it.
/// </summary>
[TestFixture]
public class SeaChartStateTests
{
    const string Me      = "Player:me";
    const string Partner = "Player:partner";
    const string Battle  = "Battle:found";

    static BattleSeat Seat(string? vote, SeatKind kind = SeatKind.Human)
        => new BattleSeat { Kind = kind, IslandVote = vote == null ? null : IslandId.FromString(vote) };

    static string? IslandOf(BattleSeat first, BattleSeat second, string? settled = null)
        => SeaChartState.IslandOf(new BattleModel { Seats = new List<BattleSeat> { first, second }, Island = settled == null ? null : IslandId.FromString(settled) })?.ToString();

    static SeaChartShipView Ship(string id, ShipState state)
        => new SeaChartShipView(id, id, "thessa", 1, state, null, state == ShipState.Searching ? 12 : null, state == ShipState.Searching ? 20 : null, state == ShipState.Searching ? "stair" : null, null);

    static SeaChartPartyView Member(string? ship, bool sidekick = false) => new SeaChartPartyView(ship ?? "Sidekick", "evadne", sidekick, ship);

    [Test]
    public void TheFoundBattlesIsland_IsKnownOnceTheVotesLeaveOne()
    {
        Assert.That(IslandOf(Seat("stair"), Seat("stair")), Is.EqualTo("stair"), "the second player joins at the first one's island");
        Assert.That(IslandOf(Seat("agora"), Seat(null, SeatKind.Sidekick)), Is.EqualTo("agora"), "the sidekick casts no vote");
        Assert.That(IslandOf(Seat("agora"), Seat("stair")), Is.Null, "the muster draws between two islands");
        Assert.That(IslandOf(Seat(null), Seat(null)), Is.Null, "the muster draws any island");
        Assert.That(IslandOf(Seat("agora"), Seat("stair"), settled: "stair"), Is.EqualTo("stair"), "the muster has settled it");
    }

    [Test]
    public void AFoundBattleTheChartHasNotReported_TakesItsShipsAtOnce()
    {
        List<SeaChartShipView>   ships   = new List<SeaChartShipView> { Ship(Me, ShipState.Port), Ship(Partner, ShipState.Searching) };
        List<SeaChartBattleView> battles = new List<SeaChartBattleView>();

        string partner = SeaChartState.AddMeeting(ships, battles, new SeaChartMeeting(Battle, "stair", Member(Partner), Member(Me)), Me);

        Assert.That(partner, Is.EqualTo(Partner));
        Assert.That(battles.Select(battle => (battle.Id, battle.Island)), Is.EqualTo(new[] { (Battle, "stair") }));
        Assert.That(battles[0].Party.Select(member => member.Ship), Is.EqualTo(new[] { Partner, Me }), "in seat order, as the chart's report has them");
        Assert.That(ships.Select(ship => (ship.State, ship.Battle, ship.SearchLeft, ship.Island)), Is.All.EqualTo((ShipState.Battle, Battle, (int?)null, (string?)null)));
    }

    [Test]
    public void AFoundBattleTheChartShows_IsLeftAsTheChartHasIt()
    {
        SeaChartShipView         inBattle = Ship(Me, ShipState.Battle) with { Battle = Battle };
        List<SeaChartShipView>   ships    = new List<SeaChartShipView> { inBattle };
        SeaChartBattleView       shown    = new SeaChartBattleView(Battle, "stair", 3, 40, 2, LegendTier.None, new List<bool> { false, false }, false, false, false, new List<SeaChartPartyView>());
        List<SeaChartBattleView> battles  = new List<SeaChartBattleView> { shown };

        string partner = SeaChartState.AddMeeting(ships, battles, new SeaChartMeeting(Battle, "stair", Member(Me), Member(null, sidekick: true)), Me);

        Assert.That(partner, Is.Null, "the sidekick has no ship");
        Assert.That(battles, Is.EqualTo(new[] { shown }));
        Assert.That(ships, Is.EqualTo(new[] { inBattle }));
    }

    [Test]
    public void APartnerWithNoShipOnTheChart_IsShownWithout()
    {
        List<SeaChartShipView>   ships   = new List<SeaChartShipView> { Ship(Me, ShipState.Searching) };
        List<SeaChartBattleView> battles = new List<SeaChartBattleView>();

        string partner = SeaChartState.AddMeeting(ships, battles, new SeaChartMeeting(Battle, "stair", Member(Me), Member(Partner)), Me);

        Assert.That(partner, Is.Null);
        Assert.That(battles[0].Party.Select(member => member.Ship), Is.EqualTo(new[] { Me, null }), "drawn as a plain ship");
    }
}
