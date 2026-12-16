using System.Globalization;
using System.Text;
using Game.Logic;
using Microsoft.AspNetCore.Components;

namespace WebClient.Components;

/// <summary>
/// The inline SVG drawings of the ability card (CardView): the step stickers, the modifier icons, the corner box's
/// emblems, the tier star and the one-shot burst, and the symbols of a hero's plaque in the same print. The stickers are
/// drawn on a 100 by 100 box and the icons on a 24 by 24 box. A sticker's shape carries the class <c>ll-shape</c>, which
/// app.css fills with the step's color; the icons are drawn in the text color.
/// </summary>
public static class CardSymbols
{
    /// <summary>The points of a star-shaped polygon: <paramref name="points"/> tips at radius <paramref name="outer"/> around (cx, cy), with the notches between them at <paramref name="inner"/>.</summary>
    static string Burst(int points, double outer, double inner, double cx = 50, double cy = 50)
    {
        StringBuilder text = new StringBuilder();
        for (int ndx = 0; ndx < points * 2; ndx++)
        {
            double angle  = Math.PI * ndx / points - Math.PI / 2;
            double radius = ndx % 2 == 1 ? inner : outer;
            if (ndx > 0)
                text.Append(' ');
            text.Append((cx + radius * Math.Cos(angle)).ToString("F1", CultureInfo.InvariantCulture));
            text.Append(',');
            text.Append((cy + radius * Math.Sin(angle)).ToString("F1", CultureInfo.InvariantCulture));
        }
        return text.ToString();
    }

    /// <summary>An SVG drawn on a <paramref name="box"/> by <paramref name="box"/> box.</summary>
    static MarkupString Svg(int box, string body) => new MarkupString($"<svg viewBox=\"0 0 {box} {box}\" aria-hidden=\"true\">{body}</svg>");

    static MarkupString Icon(string body) => Svg(24, body);

    static readonly MarkupString MoveSticker   = Svg(100, "<polygon class=\"ll-shape\" points=\"50,3 92,27 92,73 50,97 8,73 8,27\"/>");
    static readonly MarkupString AttackSticker = Svg(100, $"<polygon class=\"ll-shape\" points=\"{Burst(11, 50, 36)}\"/>");
    static readonly MarkupString HealSticker   = Svg(100, "<path class=\"ll-shape\" d=\"M50 93C22 72 5 53 5 33 5 18 17 7 31 7c8 0 15 4 19 11 4-7 11-11 19-11 14 0 26 11 26 26 0 20-17 39-45 60z\"/>");
    static readonly MarkupString ShieldSticker = Svg(100, "<path class=\"ll-shape\" d=\"M50 3 91 15v32c0 25-18 41-41 50C27 88 9 72 9 47V15z\"/>");
    static readonly MarkupString DrawSticker   = Svg(100, "<rect class=\"ll-shape\" x=\"17\" y=\"6\" width=\"66\" height=\"88\" rx=\"9\" transform=\"rotate(-7 50 50)\"/>");
    static readonly MarkupString NoSticker     = Svg(100, "");

    /// <summary>The sticker of a step: a hexagon to move, a burst to attack, a heart to heal, a shield and a card.</summary>
    public static MarkupString Sticker(StepOp op) => op switch
    {
        StepOp.Move   => MoveSticker,
        StepOp.Attack => AttackSticker,
        StepOp.Heal   => HealSticker,
        StepOp.Shield => ShieldSticker,
        StepOp.Draw   => DrawSticker,
        _             => NoSticker,
    };

    static string AreaDots()
    {
        StringBuilder text = new StringBuilder();
        for (int ndx = 0; ndx < 6; ndx++)
        {
            double angle = ndx * Math.PI / 3 + Math.PI / 6;
            text.Append(CultureInfo.InvariantCulture, $"<circle cx=\"{12 + 9.2 * Math.Cos(angle):F1}\" cy=\"{12 + 9.2 * Math.Sin(angle):F1}\" r=\"2.5\"/>");
        }
        return text.ToString();
    }

    static readonly MarkupString RangeIcon   = Icon("<g fill=\"none\" stroke=\"currentColor\" stroke-width=\"2.6\" stroke-linecap=\"round\"><circle cx=\"12\" cy=\"12\" r=\"8\"/><circle cx=\"12\" cy=\"12\" r=\"2.2\" fill=\"currentColor\"/></g>");
    static readonly MarkupString PushIcon    = Icon("<path d=\"M4 5l7 7-7 7M13 5l7 7-7 7\" fill=\"none\" stroke=\"currentColor\" stroke-width=\"3.4\" stroke-linecap=\"round\" stroke-linejoin=\"round\"/>");
    static readonly MarkupString AreaIcon    = Icon($"<g fill=\"currentColor\"><circle cx=\"12\" cy=\"12\" r=\"3.4\" fill=\"none\" stroke=\"currentColor\" stroke-width=\"2.2\"/>{AreaDots()}</g>");
    static readonly MarkupString JumpIcon    = Icon("<g fill=\"none\" stroke=\"currentColor\" stroke-width=\"3\" stroke-linecap=\"round\" stroke-linejoin=\"round\"><path d=\"M3 19C5 7 15 4 20 13\"/><path d=\"M21 6v8h-8\"/></g>");
    static readonly MarkupString TargetsIcon = Icon($"<polygon fill=\"currentColor\" points=\"{Burst(7, 11, 6, 12, 12)}\"/>");
    static readonly MarkupString SelfIcon    = Icon("<g fill=\"currentColor\"><circle cx=\"12\" cy=\"7\" r=\"4.5\"/><path d=\"M3 22c0-6 4-9 9-9s9 3 9 9z\"/></g>");

    /// <summary>The icon of a step's modifier, on its chip beside the step's sticker.</summary>
    public static MarkupString ModifierIcon(CardText.Modifier modifier) => modifier switch
    {
        CardText.Modifier.Range   => RangeIcon,
        CardText.Modifier.Push    => PushIcon,
        CardText.Modifier.Area    => AreaIcon,
        CardText.Modifier.Jump    => JumpIcon,
        CardText.Modifier.Targets => TargetsIcon,
        _                         => SelfIcon,
    };

    /// <summary>A hero's emblem in the corner box: Thessa's gate, or a burst for a hero without one of its own.</summary>
    public static MarkupString HeroEmblem(HeroId hero) => hero.Value == "thessa" ? Gate : Emblem;

    static readonly MarkupString Gate = Icon("<g fill=\"none\" stroke=\"currentColor\" stroke-width=\"2.4\" stroke-linejoin=\"round\"><rect x=\"5\" y=\"2.5\" width=\"14\" height=\"19\" rx=\"1\"/><path d=\"M5 12h14M12 2.5v19\"/><circle cx=\"14.6\" cy=\"14.5\" r=\".9\" fill=\"currentColor\"/></g>");

    /// <summary>A padlock: a locked island, as its plate's seal on the Sea Chart shows (LOCK in chart-bridge.ts).</summary>
    public static readonly MarkupString Padlock = Icon("<path fill=\"currentColor\" d=\"M7 10V7a5 5 0 0 1 10 0v3h1.5v11h-13V10Zm2.5 0h5V7a2.5 2.5 0 0 0-5 0Z\"/>");

    /// <summary>A gold coin, for a hero's gold.</summary>
    public static readonly MarkupString Coin = Icon("<path fill-rule=\"evenodd\" d=\"M12 2a10 10 0 1 1 0 20a10 10 0 1 1 0-20Zm0 4a6 6 0 1 0 0 12a6 6 0 1 0 0-12Z\"/>");

    /// <summary>The level badge's hexagon, and the burst behind it when a level is gained. Their classes style them.</summary>
    public static readonly MarkupString LevelBadge = Svg(100, "<polygon points=\"50,3 93,27 93,73 50,97 7,73 7,27\"/>");
    public static readonly MarkupString LevelBurst = Svg(100, $"<polygon points=\"{Burst(8, 48, 22)}\"/>");

    static readonly MarkupString Emblem = Icon($"<polygon fill=\"currentColor\" points=\"{Burst(9, 12, 7, 12, 12)}\"/>");

    /// <summary>The wind's arrow, pointing north. The corner box turns it to the wind's direction.</summary>
    public static readonly MarkupString WindArrow = Icon("<path d=\"M12 1.5 18.5 20 12 15.5 5.5 20z\" fill=\"currentColor\" stroke=\"#17162F\" stroke-width=\"1.4\" stroke-linejoin=\"round\"/>");

    /// <summary>One star of an upgrade's tier.</summary>
    public static readonly MarkupString Star = Icon($"<polygon points=\"{Burst(5, 11.5, 5, 12, 12.6)}\" fill=\"#FFC83D\" stroke=\"#17162F\" stroke-width=\"2.4\" stroke-linejoin=\"round\"/>");

    /// <summary>The flame of the exhaust strip.</summary>
    public static readonly MarkupString Flame = Icon("<path fill=\"currentColor\" d=\"M12 1c1 5 7 7 7 13a7 7 0 0 1-14 0c0-3 2-5 3-7 1 2 2 3 3 3 0-3 0-6 1-9z\"/>");

    /// <summary>The yellow burst behind "One shot!" on a card that exhausts.</summary>
    public static readonly MarkupString OneShot = Svg(100, $"<polygon points=\"{Burst(13, 50, 39)}\" fill=\"#FFC83D\" stroke=\"#17162F\" stroke-width=\"5\" stroke-linejoin=\"round\"/>");

    /// <summary>An upward arrow: an upgrade the player can buy now.</summary>
    public static readonly MarkupString UpArrow = Icon("<path d=\"M12 2.5 21.5 13H15.5V21.5H8.5V13H2.5z\" fill=\"currentColor\" stroke=\"#17162F\" stroke-width=\"2.2\" stroke-linejoin=\"round\"/>");

    /// <summary>A check mark, on the sticker of a partner who has ended the turn. It is drawn in the text's color.</summary>
    public static readonly MarkupString Check = Icon("<path d=\"M3.5 12.5l5.5 5.5L20.5 5.5\" fill=\"none\" stroke=\"currentColor\" stroke-width=\"4\" stroke-linecap=\"round\" stroke-linejoin=\"round\"/>");

    /// <summary>One card play of a hero's turn, on its plaque: the draw sticker's tilted card.</summary>
    public static MarkupString Play => DrawSticker;

    /// <summary>One point of a hero's Momentum, on its plaque: a chevron pointing forward, drawn as a sticker shape.</summary>
    public static readonly MarkupString Chevron = Icon("<path class=\"ll-shape\" d=\"M3 3h9.5l9 9-9 9H3l9-9z\"/>");

    /// <summary>The turn of the wind's arrow from north, in degrees clockwise.</summary>
    public static int WindTurn(WindName wind) => wind switch
    {
        WindName.East  => 90,
        WindName.South => 180,
        WindName.West  => 270,
        _              => 0,
    };
}
