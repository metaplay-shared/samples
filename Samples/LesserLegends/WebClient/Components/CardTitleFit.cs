namespace WebClient.Components;

/// <summary>
/// The font size of a card's name on its masthead (CardView), picked from the name alone so the page needs no script
/// to fit it: the largest size at which no word is wider than the masthead and the name takes at most two lines. Sizes
/// are in hundredths of the card's width (cqw), as every length inside the card is.
/// </summary>
public static class CardTitleFit
{
    public const double MaxSize = 13;
    public const double MinSize = 7;
    const double SizeStep = 0.5;

    /// <summary>
    /// The width a line may take, in cqw. The masthead is 70.5 wide (app.css); the letters' outline and the italic's
    /// overhang reach a little past the line.
    /// </summary>
    public const double LineWidth = 70;

    /// <summary>
    /// The advance of each upper-case letter of the masthead's font (Barlow Condensed, black italic, with its
    /// letter spacing) in em, measured in the browser. Letters not listed take <see cref="DefaultAdvance"/>.
    /// </summary>
    static readonly Dictionary<char, double> Advances = new Dictionary<char, double>
    {
        ['A'] = 0.51, ['I'] = 0.22, ['M'] = 0.54, ['N'] = 0.50, ['V'] = 0.50, ['W'] = 0.69, ['Z'] = 0.40,
        ['\''] = 0.19, ['’'] = 0.19, ['-'] = 0.32, ['.'] = 0.23, [','] = 0.23, ['!'] = 0.25,
    };
    const double DefaultAdvance = 0.48;
    const double SpaceAdvance   = 0.18;

    /// <summary>The font size of <paramref name="name"/>, in cqw, between <see cref="MinSize"/> and <see cref="MaxSize"/>.</summary>
    public static double FontSize(string name)
    {
        List<double> words = new List<double>();
        foreach (string word in name.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            words.Add(WordWidth(word));
        for (double size = MaxSize; size > MinSize; size -= SizeStep)
        {
            if (LinesAt(words, size) <= 2)
                return size;
        }
        return MinSize;
    }

    /// <summary>The width of one word in em, in capitals.</summary>
    public static double WordWidth(string word)
    {
        double width = 0;
        foreach (char letter in word.ToUpperInvariant())
            width += Advances.TryGetValue(letter, out double advance) ? advance : DefaultAdvance;
        return width;
    }

    /// <summary>
    /// How many lines the words take at <paramref name="size"/>, filling each line before starting the next as the
    /// browser does, or <see cref="int.MaxValue"/> when a word alone is wider than a line.
    /// </summary>
    public static int LinesAt(IReadOnlyList<double> words, double size)
    {
        int    lines = 1;
        double line  = 0;
        foreach (double word in words)
        {
            if (word * size > LineWidth)
                return int.MaxValue;
            if (line == 0)
                line = word;
            else if ((line + SpaceAdvance + word) * size <= LineWidth)
                line += SpaceAdvance + word;
            else
            {
                lines++;
                line = word;
            }
        }
        return lines;
    }
}
