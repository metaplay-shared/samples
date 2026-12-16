// The web client builds without nullable annotations. WebClient.Tests, which compiles this file in, builds with them.
#nullable disable

using Game.Logic;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace WebClient.Services;

// What the battle screen sends the 3D board, and the names it sends: board/types.ts and board/scene.ts read it.
// Every name the board looks up is an enum here, so the C# side can send no other. BoardProtocolTests writes a sample
// of every value into board/protocol-contract.gen.ts, where the board's own test checks it against the board's types
// and lookups (board/protocol.test.ts).

/// <summary>Writes an enum as its member's name in camelCase, such as <c>dmg</c>, and refuses a number.</summary>
public sealed class CamelCaseEnumConverter<TEnum> : JsonStringEnumConverter<TEnum> where TEnum : struct, Enum
{
    public CamelCaseEnumConverter() : base(JsonNamingPolicy.CamelCase, allowIntegerValues: false) { }
}

/// <summary>Writes an enum as its member's name as declared, such as <c>Water</c>, and refuses a number.</summary>
public sealed class EnumNameConverter<TEnum> : JsonStringEnumConverter<TEnum> where TEnum : struct, Enum
{
    public EnumNameConverter() : base(namingPolicy: null, allowIntegerValues: false) { }
}

/// <summary>Whose figure it is: a hero's or an enemy's.</summary>
[JsonConverter(typeof(CamelCaseEnumConverter<FigureSide>))]
public enum FigureSide
{
    Hero,
    Enemy,
}

/// <summary>The kind of a one-shot effect.</summary>
[JsonConverter(typeof(CamelCaseEnumConverter<FxType>))]
public enum FxType
{
    /// <summary>A word rising over a hex.</summary>
    Float,
    /// <summary>A hit's burst on a hex.</summary>
    Slash,
    /// <summary>A shot flying from one hex to another.</summary>
    Proj,
    /// <summary>A player's ping: rings spreading from a hex in the hero's color, under a word.</summary>
    Ping,
}

/// <summary>The color of a floating word.</summary>
[JsonConverter(typeof(CamelCaseEnumConverter<FloatStyle>))]
public enum FloatStyle
{
    /// <summary>Damage taken.</summary>
    Dmg,
    /// <summary>Health regained.</summary>
    Heal,
    /// <summary>Anything else worth reading, such as a shield gained or score won.</summary>
    Info,
    /// <summary>Something lost that is not health, such as score.</summary>
    Miss,
    /// <summary>The name of a card's step that resolves by itself.</summary>
    Step,
}

/// <summary>How the board marks a hex the player may pick: by the op of the step it is picked for.</summary>
[JsonConverter(typeof(CamelCaseEnumConverter<HighlightKind>))]
public enum HighlightKind
{
    Move,
    Attack,
    Heal,
}

/// <summary>
/// A position on the board in axial hex coordinates. Fractional values fall between hex centers; as an offset, one unit
/// of Q or R is one hex step.
/// </summary>
public readonly record struct BoardPoint(
    [property: JsonPropertyName("q")] double Q,
    [property: JsonPropertyName("r")] double R)
{
    public static BoardPoint Of(Hex hex) => new BoardPoint(hex.Q, hex.R);

    /// <summary>A point <paramref name="radii"/> hex radii north of the hex center: higher up the screen.</summary>
    public static BoardPoint Above(Hex hex, double radii) => new BoardPoint(hex.Q + radii / 3, hex.R - radii * 2 / 3);

    /// <summary>The offset from <paramref name="from"/> toward <paramref name="to"/>, <paramref name="steps"/> hex steps long.</summary>
    public static BoardPoint Toward(Hex from, Hex to, double steps)
    {
        double dq = to.Q - from.Q;
        double dr = to.R - from.R;
        double length = Math.Max(1e-6, Math.Sqrt(dq * dq + dq * dr + dr * dr));
        return new BoardPoint(dq / length * steps, dr / length * steps);
    }
}

/// <summary>A figure as the board draws it. The field names are the ones the 3D board reads (board/types.ts).</summary>
public class BoardFigure
{
    /// <summary>The figure's id in the battle. A hero's id is its seat.</summary>
    [JsonPropertyName("id")]       public int Id { get; set; }
    [JsonPropertyName("side")]     public FigureSide Side { get; set; }
    /// <summary>The standee art: the hero's id, or the enemy's (<see cref="ArtOf"/>).</summary>
    [JsonPropertyName("art")]      public string Art { get; set; }
    [JsonPropertyName("q")]        public int Q { get; set; }
    [JsonPropertyName("r")]        public int R { get; set; }
    [JsonPropertyName("hp")]       public int Hp { get; set; }
    [JsonPropertyName("maxHp")]    public int MaxHp { get; set; }
    [JsonPropertyName("alive")]    public bool Alive { get; set; }
    [JsonPropertyName("hitFlash")] public bool HitFlash { get; set; }
    /// <summary>How far the figure leans toward its target, in hexes, or null.</summary>
    [JsonPropertyName("lunge")]    public BoardPoint? Lunge { get; set; }
    [JsonPropertyName("scale")]    public double Scale { get; set; } = 1;
    [JsonPropertyName("rim")]      public string Rim { get; set; }
    /// <summary>The Four Winds circle the figure.</summary>
    [JsonPropertyName("aura")]     public bool Aura { get; set; }
    /// <summary>
    /// The board drops the figure onto its hex from above when it first draws it: an enemy that arrives with a wave. The
    /// board reads it only when it makes the piece, so a board that draws no frame during the spawn (a hidden tab) drops
    /// the enemy late, or not at all once the presenter has rebuilt the figure without it.
    /// </summary>
    [JsonPropertyName("drop")]     public bool Drop { get; set; }

    /// <summary>
    /// The standee art of an enemy: its config's art key, or its id when it has none. A hero's art is its id. The board
    /// has a picture for each (board/standee.ts, STANDEE).
    /// </summary>
    public static string ArtOf(string artKey, string id) => string.IsNullOrEmpty(artKey) ? id : artKey;
}

/// <summary>A one-shot effect. The board plays each id once. Made by <see cref="Float"/>, <see cref="Slash"/> or <see cref="Proj"/>.</summary>
public class BoardFx
{
    [JsonPropertyName("id")]   public int Id { get; set; }
    [JsonPropertyName("type")] public FxType Type { get; private init; }
    /// <summary>Where a float or a slash shows.</summary>
    [JsonPropertyName("at")]   public BoardPoint? At { get; private init; }
    /// <summary>Where a proj flies from and to.</summary>
    [JsonPropertyName("from")] public BoardPoint? From { get; private init; }
    [JsonPropertyName("to")]   public BoardPoint? To { get; private init; }
    [JsonPropertyName("txt")]  public string Txt { get; private init; }
    [JsonPropertyName("cls")]  public FloatStyle? Cls { get; private init; }
    /// <summary>For a ping: the art key of the hero who pinged, whose color it shows in.</summary>
    [JsonPropertyName("who")]  public string Who { get; private init; }
    /// <summary>For a ping: the figure id of the hero who pinged, over whom the battle screen shows the word as speech.</summary>
    [JsonPropertyName("fig")]  public int? Fig { get; private init; }
    [JsonIgnore]               public DateTime ExpiresAt { get; set; }

    BoardFx() { }

    /// <summary>A word rising from <paramref name="at"/>, colored by <paramref name="style"/>.</summary>
    public static BoardFx Float(BoardPoint at, string text, FloatStyle style)
        => new BoardFx { Type = FxType.Float, At = at, Txt = text, Cls = style };

    /// <summary>A hit's burst at <paramref name="at"/>.</summary>
    public static BoardFx Slash(BoardPoint at) => new BoardFx { Type = FxType.Slash, At = at };

    /// <summary>A shot flying from <paramref name="from"/> to <paramref name="to"/>.</summary>
    public static BoardFx Proj(BoardPoint from, BoardPoint to) => new BoardFx { Type = FxType.Proj, From = from, To = to };

    /// <summary>
    /// A ping at <paramref name="at"/> in the color of the hero with art key <paramref name="who"/>, whose figure
    /// <paramref name="fig"/> says <paramref name="text"/> in a speech balloon.
    /// </summary>
    public static BoardFx Ping(BoardPoint at, string text, string who, int fig)
        => new BoardFx { Type = FxType.Ping, At = at, Txt = text, Who = who, Fig = fig };
}

/// <summary>The hex the partner's mouse rests on, in the color of the hero with art key <c>who</c> (board/types.ts, Pointer).</summary>
public record BoardPointer(
    [property: JsonPropertyName("q")]   int Q,
    [property: JsonPropertyName("r")]   int R,
    [property: JsonPropertyName("who")] string Who);

/// <summary>A hex the player may pick for the current step, marked by the step's op.</summary>
public record BoardHighlight(
    [property: JsonPropertyName("q")]    int Q,
    [property: JsonPropertyName("r")]    int R,
    [property: JsonPropertyName("kind")] HighlightKind Kind)
{
    /// <summary>A mark by the step op's name, as <see cref="StepOp"/> names it, in any case (<see cref="KindOf"/>).</summary>
    public BoardHighlight(int q, int r, string op) : this(q, r, KindOf(Enum.Parse<StepOp>(op, ignoreCase: true))) { }

    /// <summary>
    /// The mark for a step's op. Only a step the player picks has choices (<see cref="ActionStep.IsPicked"/>). An op no
    /// step is picked for has no mark of its own: it is marked as a move, with an error in the console, so the screen
    /// keeps working.
    /// </summary>
    public static HighlightKind KindOf(StepOp op)
    {
        switch (op)
        {
            case StepOp.Move:   return HighlightKind.Move;
            case StepOp.Attack: return HighlightKind.Attack;
            case StepOp.Heal:   return HighlightKind.Heal;
            default:
                Console.Error.WriteLine($"The board has no mark for a {op} step; it is marked as a move.");
                return HighlightKind.Move;
        }
    }
}

/// <summary>
/// One hex of the island's map as the board reads it (board/types.ts, TerrainCell). It reaches the board through JS
/// interop, which names its properties in camelCase.
/// </summary>
public record BoardCell(
    int Q,
    int R,
    [property: JsonConverter(typeof(EnumNameConverter<Terrain>))] Terrain Type,
    bool Spawn)
{
    /// <summary>A hex by its terrain's name, as <see cref="Terrain"/> names it. Throws for a name that is not a terrain.</summary>
    public BoardCell(int q, int r, string type, bool spawn) : this(q, r, Enum.Parse<Terrain>(type), spawn) { }

    /// <summary>An island's map, with the spawn points marked. The board keeps scenery off them.</summary>
    public static List<BoardCell> Of(BattleMap map)
    {
        HashSet<Hex> spawns = new HashSet<Hex>(map.SpawnPoints);
        return map.Cells.Select(cell => new BoardCell(cell.Hex.Q, cell.Hex.R, cell.Terrain, spawns.Contains(cell.Hex))).ToList();
    }
}

public class BoardState
{
    [JsonPropertyName("figs")]       public List<BoardFigure> Figs { get; set; } = new List<BoardFigure>();
    [JsonPropertyName("highlights")] public List<BoardHighlight> Highlights { get; set; } = new List<BoardHighlight>();
    [JsonPropertyName("fx")]         public List<BoardFx> Fx { get; set; } = new List<BoardFx>();
    /// <summary>The figure whose turn it is, or null.</summary>
    [JsonPropertyName("activeId")]   public int? ActiveId { get; set; }
    /// <summary>The hero the player controls, or null. The board lifts it and draws a gold arrow over it while it stands.</summary>
    [JsonPropertyName("controlledId")] public int? ControlledId { get; set; }
    [JsonPropertyName("shakeTick")]  public int ShakeTick { get; set; }
    /// <summary>The hex the partner's mouse rests on, or null.</summary>
    [JsonPropertyName("pointer")]    public BoardPointer Pointer { get; set; }
}

/// <summary>The board state's JSON. A null is left out, so each kind of effect has only its own fields (board/types.ts, Fx).</summary>
[JsonSourceGenerationOptions(DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(BoardState))]
internal partial class BoardStateJson : JsonSerializerContext { }
