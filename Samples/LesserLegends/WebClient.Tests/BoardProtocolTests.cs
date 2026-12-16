#nullable disable

using Game.Logic;
using Metaplay.Core.Config;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using WebClient.Services;

namespace WebClient.Tests;

/// <summary>
/// The contract between the web client and the 3D board. The client sends the board state, the island's map and the
/// sea chart as JSON, which the board reads by the types in board/types.ts and board/scene.ts and looks names up in
/// its tables. This writes a sample of each, with every name the client can send and every standee art the game config
/// names, into board/protocol-contract.gen.ts. The board's type check holds the sample to its types, and its test
/// (board/protocol.test.ts) runs every name through its tables.
/// </summary>
public class BoardProtocolTests
{
    const string ContractPath = "board/protocol-contract.gen.ts";

    [Test]
    public void TheCommittedContractIsWhatTheClientSends()
    {
        string root      = RepoRoot();
        string path      = Path.Combine(root, ContractPath);
        string expected  = Contract(root);
        string committed = File.Exists(path) ? File.ReadAllText(path).ReplaceLineEndings("\n") : null;
        if (committed == expected)
            return;
        File.WriteAllText(path, expected);
        Assert.Fail($"{ContractPath} was not what the client sends, and is written again now. Run vp check and vp test, which hold the board to it, and commit it.");
    }

    /// <summary>The contract file: the samples, as TypeScript the board's type check holds to its types.</summary>
    static string Contract(string root)
    {
        (List<string> heroes, List<string> enemyArt) = ArtOfConfig(root);
        StringBuilder text = new StringBuilder();
        text.Append("// Written by WebClient.Tests/BoardProtocolTests.cs from what the web client sends the board, with every name it\n");
        text.Append("// can send. Do not edit: run that test again. board/protocol.test.ts checks every name against the board's tables.\n");
        text.Append("import type { BoardState, ChartState } from './scene.ts';\n");
        text.Append("import type { TerrainCell } from './types.ts';\n\n");
        text.Append($"export const board = {Indented(JsonSerializer.Serialize(SampleBoard(heroes, enemyArt), BoardStateJson.Default.BoardState))} satisfies BoardState;\n\n");
        text.Append($"export const terrain = {Indented(JsonSerializer.Serialize(SampleTerrain(), InteropJson))} satisfies TerrainCell[];\n\n");
        text.Append($"export const chart = {Indented(JsonSerializer.Serialize(SampleChart(heroes), SeaChartViewJson.Default.SeaChartViewState))} satisfies ChartState;\n");
        return text.ToString();
    }

    /// <summary>How Blazor's JS interop writes an argument, as the map reaches the board: properties in camelCase.</summary>
    static readonly JsonSerializerOptions InteropJson = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    static readonly JsonSerializerOptions IndentedJson = new JsonSerializerOptions { WriteIndented = true };

    static string Indented(string json) => JsonNode.Parse(json)!.ToJsonString(IndentedJson).ReplaceLineEndings("\n");

    /// <summary>A board with every hero and enemy art, every highlight kind, every kind of effect and every float style.</summary>
    static BoardState SampleBoard(List<string> heroes, List<string> enemyArt)
    {
        BoardState state = new BoardState { ActiveId = 0, ControlledId = 0, ShakeTick = 1, Pointer = new BoardPointer(1, 1, heroes[0]) };
        int id = 0;
        foreach (string hero in heroes)
            state.Figs.Add(new BoardFigure { Id = id++, Side = FigureSide.Hero, Art = hero, Hp = 10, MaxHp = 10, Alive = true, Aura = true });
        foreach (string art in enemyArt)
        {
            state.Figs.Add(new BoardFigure
            {
                Id = id++, Side = FigureSide.Enemy, Art = art, Q = 1, Hp = 3, MaxHp = 4, Alive = true, HitFlash = true,
                Lunge = new BoardPoint(0.37, 0), Scale = 1.4, Rim = "#ffc83d", Drop = true,
            });
        }
        // A highlight for each op a player picks a hex for, through the mapping the battle screen uses.
        foreach (StepOp op in Enum.GetValues<StepOp>().Where(op => new ActionStep(op, amount: 1).IsPicked))
            state.Highlights.Add(new BoardHighlight(0, state.Highlights.Count, BoardHighlight.KindOf(op)));
        Assert.That(state.Highlights.Select(h => h.Kind), Is.EquivalentTo(Enum.GetValues<HighlightKind>()), "every highlight kind is some picked op's");
        foreach (FloatStyle style in Enum.GetValues<FloatStyle>())
            state.Fx.Add(BoardFx.Float(new BoardPoint(0, 0.5), style.ToString(), style));
        state.Fx.Add(BoardFx.Slash(new BoardPoint(1, 0)));
        state.Fx.Add(BoardFx.Proj(new BoardPoint(0, 0), new BoardPoint(2, 0)));
        state.Fx.Add(BoardFx.Ping(new BoardPoint(1, 1), "Here!", heroes[0], 0));
        for (int fx = 0; fx < state.Fx.Count; fx++)
            state.Fx[fx].Id = fx + 1;

        Assert.That(state.Fx.Select(fx => fx.Type).Distinct(), Is.EquivalentTo(Enum.GetValues<FxType>()), "the sample has an effect of every kind");
        return state;
    }

    /// <summary>A hex of every terrain.</summary>
    static List<BoardCell> SampleTerrain()
        => Enum.GetValues<Terrain>().Select((terrain, index) => new BoardCell(index, 0, terrain, Spawn: index == 1)).ToList();

    /// <summary>A chart with a ship in every state and every pennant, of every hero, and a battle at every tier.</summary>
    static SeaChartViewState SampleChart(List<string> heroes)
    {
        List<SeaChartShipView> ships     = new List<SeaChartShipView>();
        List<LegendTier?>      pennants  = Enum.GetValues<LegendTier>().Where(tier => tier != LegendTier.None).Select(tier => (LegendTier?)tier).Append(null).ToList();
        ShipState[]            states    = Enum.GetValues<ShipState>();
        int count = Math.Max(heroes.Count, Math.Max(pennants.Count, states.Length));
        for (int index = 0; index < count; index++)
        {
            ShipState state = states[index % states.Length];
            ships.Add(new SeaChartShipView(
                Id:         $"ship{index}",
                Name:       $"Ship {index}",
                Hero:       heroes[index % heroes.Count],
                Level:      1,
                State:      state,
                Battle:     state == ShipState.Battle ? "battle0" : null,
                SearchLeft: state == ShipState.Searching ? 20 : null,
                SearchWait: state == ShipState.Searching ? 20 : null,
                Island:     state == ShipState.Searching && index % 2 == 0 ? "stair" : null,
                Pennant:    pennants[index % pennants.Count]));
        }
        List<SeaChartBattleView> battles = Enum.GetValues<LegendTier>()
            .Select((tier, index) => new SeaChartBattleView(
                Id:     $"battle{index}",
                Island: "island",
                Round:  1,
                Score:  0,
                Kills:  0,
                Tier:   tier,
                Down:   new List<bool> { false, true },
                Boss:   index == 0,
                Ended:  false,
                Won:    false,
                Party:  new List<SeaChartPartyView>
                {
                    new SeaChartPartyView(Name: "Ship 0", Hero: heroes[0], Sidekick: false, Ship: "ship0"),
                    new SeaChartPartyView(Name: "Sidekick", Hero: heroes[^1], Sidekick: true, Ship: null),
                }))
            .ToList();
        return new SeaChartViewState(
            Me:      "ship0",
            Islands: new List<SeaChartIslandView> { new SeaChartIslandView("island", "Island", Level: 2, Locked: true) },
            Ships:   ships,
            Battles: battles,
            Search:  new SeaChartSearchView(Island: "island", Partner: "ship1"),
            Enter:   "island",
            Back:    "island");
    }

    /// <summary>The standee art the game config names: each hero's, and each enemy's, from the sheets the config is built from.</summary>
    static (List<string> Heroes, List<string> EnemyArt) ArtOfConfig(string root)
    {
        List<string> heroes = Sheet(root, "Heroes").Select(row => row["Id #key"]).ToList();
        List<string> enemies = Sheet(root, "Enemies")
            .Select(row => BoardFigure.ArtOf(row["ArtKey"], row["Id #key"]))
            .Distinct()
            .ToList();
        Assert.That(heroes, Is.Not.Empty, "the config names heroes");
        Assert.That(enemies, Is.Not.Empty, "the config names enemies");
        return (heroes, enemies);
    }

    /// <summary>
    /// The rows of a sheet in GameConfigSource/, each by its header's column names, read by the SDK's parser as the
    /// config build reads them: comment rows and columns are left out.
    /// </summary>
    static List<Dictionary<string, string>> Sheet(string root, string name)
    {
        string path = Path.Combine(root, "GameConfigSource", $"{name}.csv");
        List<List<SpreadsheetCell>> rows = SpreadsheetContent.ParseCsv(path, File.ReadAllBytes(path)).Cells;
        List<string> header = rows[0].Select(cell => cell.Value).ToList();
        return rows.Skip(1)
            .Where(row => row.Count > 0 && !string.IsNullOrWhiteSpace(row[0].Value))
            .Select(row => header.Select((column, index) => (column, value: index < row.Count ? row[index].Value : "")).ToDictionary(cell => cell.column, cell => cell.value))
            .ToList();
    }

    /// <summary>The project's root, the directory that holds WebClient/, found by walking up from this test assembly.</summary>
    static string RepoRoot()
        => ClientUnderTest.FindProjectRoot()?.FullName ?? throw new InvalidOperationException("No WebClient/WebClient.csproj above the test's directory.");
}
