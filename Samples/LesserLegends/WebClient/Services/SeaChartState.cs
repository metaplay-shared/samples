// The web client builds without nullable annotations. WebClient.Tests, which compiles this file in, builds with them.
#nullable disable

using Game.Logic;
using Metaplay.Core;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace WebClient.Services;

/// <summary>
/// An island of the chart: the chart places it by its id, and its name plate and the chart's notice of a waiting player
/// name it. The plate's seal shows the level it needs, with a padlock while the selected hero's level is below it.
/// </summary>
/// <param name="Level">The hero level the island needs.</param>
/// <param name="Locked">The selected hero's level is below <paramref name="Level"/>.</param>
public record SeaChartIslandView(
    [property: JsonPropertyName("id")]     string Id,
    [property: JsonPropertyName("name")]   string Name,
    [property: JsonPropertyName("level")]  int    Level,
    [property: JsonPropertyName("locked")] bool   Locked);

/// <summary>A ship as the 3D chart draws it (board/chart-types.ts, ChartShip).</summary>
/// <param name="Hero">The hero's standee art key: the hero's id.</param>
/// <param name="State">In port, searching or in a battle, named in camelCase.</param>
/// <param name="SearchLeft">Whole seconds until the sidekick joins, while searching, else null.</param>
/// <param name="SearchWait">The whole wait for a partner in seconds, while searching, else null.</param>
/// <param name="Island">The island the ship waits at for a partner, while searching for a battle on one island, else null.</param>
/// <param name="Pennant">The tier of the pennant flown, or null for none.</param>
public record SeaChartShipView(
    [property: JsonPropertyName("id")]         string Id,
    [property: JsonPropertyName("name")]       string Name,
    [property: JsonPropertyName("hero")]       string Hero,
    [property: JsonPropertyName("level")]      int    Level,
    [property: JsonPropertyName("state"), JsonConverter(typeof(CamelCaseEnumConverter<ShipState>))] ShipState State,
    [property: JsonPropertyName("battle")]     string Battle,
    [property: JsonPropertyName("searchLeft")] int?   SearchLeft,
    [property: JsonPropertyName("searchWait")] int?   SearchWait,
    [property: JsonPropertyName("island")]     string Island,
    [property: JsonPropertyName("pennant"), JsonConverter(typeof(EnumNameConverter<LegendTier>))] LegendTier? Pennant);

/// <summary>A member of a battle's party as the chart draws it (ChartPartyMember).</summary>
/// <param name="Ship">The member's ship id while that player has a ship on the chart, else null.</param>
public record SeaChartPartyView(
    [property: JsonPropertyName("name")]     string Name,
    [property: JsonPropertyName("hero")]     string Hero,
    [property: JsonPropertyName("sidekick")] bool   Sidekick,
    [property: JsonPropertyName("ship")]     string Ship);

/// <summary>A battle as the chart draws it (ChartBattle).</summary>
/// <param name="Down">Per party member, whether that hero is down.</param>
/// <param name="Won">Whether the battle has ended in a win (<see cref="ChartBattleProgress.Won"/>).</param>
public record SeaChartBattleView(
    [property: JsonPropertyName("id")]     string                  Id,
    [property: JsonPropertyName("island")] string                  Island,
    [property: JsonPropertyName("round")]  int                     Round,
    [property: JsonPropertyName("score")]  int                     Score,
    [property: JsonPropertyName("kills")]  int                     Kills,
    [property: JsonPropertyName("tier"), JsonConverter(typeof(EnumNameConverter<LegendTier>))] LegendTier Tier,
    [property: JsonPropertyName("down")]   List<bool>              Down,
    [property: JsonPropertyName("boss")]   bool                    Boss,
    [property: JsonPropertyName("ended")]  bool                    Ended,
    [property: JsonPropertyName("won")]    bool                    Won,
    [property: JsonPropertyName("party")]  List<SeaChartPartyView> Party);

/// <summary>The player's own search as this client knows it, ahead of the chart (ChartSearch).</summary>
/// <param name="Island">The island the search asks for, or null for any.</param>
/// <param name="Partner">The ship of the partner the search found, while it is shown, else null.</param>
public record SeaChartSearchView(
    [property: JsonPropertyName("island")]  string Island,
    [property: JsonPropertyName("partner")] string Partner);

/// <summary>What the 3D chart draws (board/chart-types.ts, ChartState).</summary>
/// <param name="Me">The player's own ship id, or null.</param>
/// <param name="Search">The player's own search, from the press of Play until the battle takes the screen, else null.</param>
/// <param name="Enter">The island the camera flies in to as the battle on it opens, else null.</param>
/// <param name="Back">The island of the battle the player came back from, which the camera pulls back out from, else null.</param>
public record SeaChartViewState(
    [property: JsonPropertyName("me")]      string                   Me,
    [property: JsonPropertyName("islands")] List<SeaChartIslandView> Islands,
    [property: JsonPropertyName("ships")]   List<SeaChartShipView>   Ships,
    [property: JsonPropertyName("battles")] List<SeaChartBattleView> Battles,
    [property: JsonPropertyName("search")]  SeaChartSearchView       Search = null,
    [property: JsonPropertyName("enter")]   string                   Enter = null,
    [property: JsonPropertyName("back")]    string                   Back = null);

/// <summary>
/// The battle the player's search found, as this client has it from the battle itself, before the chart reports it:
/// its id, its island and its two seats, as the chart's party members.
/// </summary>
public record SeaChartMeeting(string Battle, string Island, SeaChartPartyView Seat0, SeaChartPartyView Seat1);

/// <summary>
/// What this client knows of the player's own way into a battle, which the chart learns of only later or never.
/// </summary>
/// <param name="Searching">Whether the player's search, or the battle it found, is on show.</param>
/// <param name="SearchIsland">The island the search asks for, or null for any.</param>
/// <param name="Meeting">The battle the search found, once its island is known, else null.</param>
/// <param name="Enter">The island the camera flies in to as the battle opens, else null.</param>
/// <param name="Back">The island the camera pulls back out from as the home screen opens after a battle, else null.</param>
/// <param name="Level">The selected hero's level, which the islands' name plates show locked islands for.</param>
public record SeaChartOwn(bool Searching, string SearchIsland, SeaChartMeeting Meeting, string Enter, string Back, int Level = int.MaxValue);

[JsonSerializable(typeof(SeaChartViewState))]
internal partial class SeaChartViewJson : JsonSerializerContext { }

/// <summary>
/// Turns the replicated <see cref="SeaChartModel"/> into the state the 3D chart draws. Ships and battles are in id
/// order, so the same chart always gives the same JSON, and the view sends the chart only a state that changed.
/// </summary>
public static class SeaChartState
{
    /// <summary>
    /// The chart's state, or an empty sea with only the islands when <paramref name="chart"/> is null, as in offline
    /// mode. <paramref name="now"/> is the chart's clock, which the search countdowns are measured against.
    /// </summary>
    /// <remarks>
    /// <paramref name="own"/> is what this client knows ahead of the chart. A battle its search found that the chart
    /// does not show yet is shown as if just reported, with its ships in it, so they sail to meet at once. The chart's
    /// own report of it later puts it in the same place, since the battle has the same id.
    /// </remarks>
    public static SeaChartViewState Build(SeaChartModel chart, EntityId? me, SharedGameConfig config, MetaTime now, SeaChartOwn own = null)
    {
        int level = own?.Level ?? int.MaxValue;
        List<SeaChartIslandView> islands = config.Islands.Values
            .Select(island => new SeaChartIslandView(
                Id:     island.Id.ToString(),
                Name:   island.Name,
                Level:  island.RequiredLevel,
                Locked: !island.IsOpenAt(level)))
            .ToList();
        string anyHero = config.Heroes.Values.Select(info => info.Id.ToString()).FirstOrDefault() ?? "";
        SeaChartSearchView search = own is { Searching: true } ? new SeaChartSearchView(own.SearchIsland, null) : null;
        if (chart == null)
            return new SeaChartViewState(null, islands, new List<SeaChartShipView>(), new List<SeaChartBattleView>(), search, own?.Enter, own?.Back);

        List<SeaChartShipView> ships = chart.Ships.Values
            .Select(ship => new SeaChartShipView(
                Id:         ship.PlayerId.ToString(),
                Name:       ship.Name ?? "",
                Hero:       ship.Hero?.ToString() ?? anyHero,
                Level:      ship.Level,
                State:      ship.State,
                Battle:     ship.State == ShipState.Battle && ship.Battle != EntityId.None ? ship.Battle.ToString() : null,
                SearchLeft: ship.State == ShipState.Searching ? SecondsLeft(ship.SearchEndsAt, now) : null,
                SearchWait: ship.State == ShipState.Searching ? (int)Math.Ceiling(ship.SearchWait.ToSecondsDouble()) : null,
                Island:     ship.State == ShipState.Searching ? ship.SearchIsland?.ToString() : null,
                Pennant:    ship.Pennant == LegendTier.None ? null : ship.Pennant))
            .OrderBy(ship => ship.Id, StringComparer.Ordinal)
            .ToList();

        List<SeaChartBattleView> battles = chart.Battles.Values
            .Select(battle => new SeaChartBattleView(
                Id:     battle.Id.ToString(),
                Island: battle.Island?.ToString() ?? "",
                Round:  battle.Progress.Round,
                Score:  battle.Progress.Score,
                Kills:  battle.Progress.Kills,
                Tier:   battle.Progress.Tier,
                Down:   battle.Party.Select((_, index) => (battle.Progress.DownMask & (1 << index)) != 0).ToList(),
                Boss:   battle.Progress.Boss,
                Ended:  battle.Progress.Ended,
                Won:    battle.Progress.Won,
                Party:  battle.Party.Select(member => new SeaChartPartyView(
                    Name:     member.Name ?? "",
                    Hero:     member.Hero?.ToString() ?? anyHero,
                    Sidekick: !member.PlayerId.IsValid,
                    Ship:     member.PlayerId.IsValid && chart.Ships.ContainsKey(member.PlayerId) ? member.PlayerId.ToString() : null)).ToList()))
            .OrderBy(battle => battle.Id, StringComparer.Ordinal)
            .ToList();

        string myShip = me?.ToString();
        if (own?.Meeting is SeaChartMeeting meeting)
        {
            string partner = AddMeeting(ships, battles, meeting, myShip);
            if (search != null)
                search = search with { Partner = partner };
        }

        return new SeaChartViewState(myShip, islands, ships, battles, search, own?.Enter, own?.Back);
    }

    /// <summary>
    /// Show the battle <paramref name="meeting"/> the player's search found, if the chart does not show it yet: as if
    /// just reported, with its party's ships in it. Returns the partner's ship id, or null when the partner has no ship
    /// on the chart, as the sidekick has none.
    /// </summary>
    public static string AddMeeting(List<SeaChartShipView> ships, List<SeaChartBattleView> battles, SeaChartMeeting meeting, string myShip)
    {
        List<SeaChartPartyView> party = new List<SeaChartPartyView> { meeting.Seat0, meeting.Seat1 }
            .Select(member => member.Ship != null && ships.Any(ship => ship.Id == member.Ship) ? member : member with { Ship = null })
            .ToList();
        if (!battles.Any(battle => battle.Id == meeting.Battle))
        {
            battles.Add(new SeaChartBattleView(meeting.Battle, meeting.Island, Round: 1, Score: 0, Kills: 0, LegendTier.None,
                party.Select(_ => false).ToList(), Boss: false, Ended: false, Won: false, party));
            battles.Sort((a, b) => StringComparer.Ordinal.Compare(a.Id, b.Id));
            for (int index = 0; index < ships.Count; index++)
            {
                if (party.Any(member => member.Ship == ships[index].Id))
                    ships[index] = ships[index] with { State = ShipState.Battle, Battle = meeting.Battle, SearchLeft = null, SearchWait = null, Island = null };
            }
        }
        return party.Select(member => member.Ship).FirstOrDefault(ship => ship != null && ship != myShip);
    }

    /// <summary>The battle <paramref name="battle"/> as the chart would show it once reported, or null while its island is not known (<see cref="IslandOf"/>).</summary>
    public static SeaChartMeeting MeetingOf(BattleModel battle)
    {
        IslandId island = IslandOf(battle);
        if (island == null || battle.Seats.Count != 2)
            return null;
        List<SeaChartPartyView> party = battle.Seats
            .Select(seat => new SeaChartPartyView(
                Name:     seat.Name ?? "",
                Hero:     seat.Hero?.ToString() ?? "",
                Sidekick: seat.Kind == SeatKind.Sidekick,
                Ship:     seat.Kind == SeatKind.Sidekick || !seat.PlayerId.IsValid ? null : seat.PlayerId.ToString()))
            .ToList();
        return new SeaChartMeeting(battle.EntityId.ToString(), island.ToString(), party[0], party[1]);
    }

    /// <summary>
    /// The island of <paramref name="battle"/>, or null while it is not known. The muster settles it as it ends; before
    /// that it is known when the seats' votes leave only one island, and otherwise the muster draws it.
    /// </summary>
    public static IslandId IslandOf(BattleModel battle)
    {
        if (battle.Island != null)
            return battle.Island;
        List<IslandId> votes = battle.Seats.Select(seat => seat.IslandVote).Where(vote => vote != null).Distinct().ToList();
        return votes.Count == 1 ? votes[0] : null;
    }

    /// <summary>Whether some ship is searching, so its countdown needs the state rebuilt as the seconds pass.</summary>
    public static bool AnySearching(SeaChartModel chart)
        => chart != null && chart.Ships.Values.Any(ship => ship.State == ShipState.Searching);

    /// <summary>Whole seconds from <paramref name="now"/> to <paramref name="endsAt"/>, rounded up, and never below zero.</summary>
    public static int SecondsLeft(MetaTime endsAt, MetaTime now)
        => (int)Math.Max(0, Math.Ceiling((endsAt - now).ToSecondsDouble()));

    public static string ToJson(SeaChartViewState state) => JsonSerializer.Serialize(state, SeaChartViewJson.Default.SeaChartViewState);
}
