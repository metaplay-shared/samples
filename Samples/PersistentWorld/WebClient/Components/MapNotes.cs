namespace WebClient.Components;

/// <summary>
/// The part of the client that shows a note over the map (<see cref="MapNotes"/>).
/// The source sets how long the note stays up.
/// </summary>
public enum MapNoteSource
{
    /// <summary>The world view, about a move that the world refused.</summary>
    Move,

    /// <summary>
    /// The items HUD and the world view, about the player's items, allotments and crops: an allotment bought or sold, a
    /// harvest, or a dig, and why one of those, a drop, a pick-up or a planting was refused.
    /// </summary>
    Items,

    /// <summary>The trade panel, about how a trade ended, or why a step of it was refused.</summary>
    Trade,

    /// <summary>The merchant panel, about an order that went through or was refused, and about the handout.</summary>
    Merchant,
}

/// <summary>
/// One note over the map: who showed it, what it says, whether it says that something went through (rather than why it didn't),
/// and when it is taken down.
/// <see cref="Id"/> identifies this note; a note shown again gets a new id.
/// </summary>
public sealed record MapNote(int Id, MapNoteSource Source, string Text, bool IsGood, DateTime Until)
{
    /// <summary>The source's name on the note's element (<c>data-note-source</c>).</summary>
    public string SourceName => MapNotes.SourceName(Source);
}

/// <summary>
/// The "notes" over the map: short messages that the world view, the items HUD, the trade panel and the merchant show for a
/// moment, such as why something was refused, or that a sale went through.
/// They share one list, which the page shows under the map's top bar (<c>MapNotesView</c>).
/// The list is in a column that nothing else is laid out against, so that a note coming and going moves no control, and the notes
/// stay in view over an open sheet.
/// <para>
/// The notes are listed in the order they were shown, with the newest last, and a new note leaves those already up where they
/// are.
/// Each note stays up for its source's time (<see cref="DurationOf"/>), and is then taken down by itself.
/// At most <see cref="MaxShown"/> notes are up at once, so showing another takes the oldest down.
/// The same text shown again while it is up isn't listed twice: the note that is up is taken down, and the text is shown again
/// as the newest note, for its whole time.
/// </para>
/// <para>
/// The page that shows the notes (<c>WorldView</c>, or the map preview) owns the list, and gives it to the components that have
/// something to say, which call <see cref="Show"/>.
/// The page calls <see cref="RemoveExpired"/> on every frame, and renders when <see cref="Version"/> has changed.
/// The clock is passed in, so that the browser-free tests in <c>WebClient.Tests</c> can set it.
/// </para>
/// </summary>
public sealed class MapNotes
{
    /// <summary>The most notes that are up at once.</summary>
    public const int MaxShown = 3;

    /// <summary>Returns how long a note from <paramref name="source"/> stays up.</summary>
    public static TimeSpan DurationOf(MapNoteSource source) => source switch
    {
        MapNoteSource.Trade    => TimeSpan.FromSeconds(4),
        MapNoteSource.Merchant => TimeSpan.FromSeconds(4),
        _                      => TimeSpan.FromSeconds(2.5),
    };

    /// <summary>
    /// Returns the name of <paramref name="source"/> on a note's element (<c>data-note-source</c>), which is a stable hook for the
    /// E2E tests.
    /// </summary>
    public static string SourceName(MapNoteSource source) => source switch
    {
        MapNoteSource.Move  => "move",
        MapNoteSource.Items => "items",
        MapNoteSource.Trade => "trade",
        _                   => "merchant",
    };

    readonly Func<DateTime>  _now;
    readonly List<MapNote>   _shown = new List<MapNote>();
    int                      _nextId = 1;

    /// <summary>Creates a list that keeps time by the client's clock.</summary>
    public MapNotes() : this(() => DateTime.UtcNow) { }

    /// <param name="now">The clock the notes' times are kept on.</param>
    public MapNotes(Func<DateTime> now)
    {
        _now = now;
    }

    /// <summary>The notes that are up, in the order they were shown, with the newest last.</summary>
    public IReadOnlyList<MapNote> Shown => _shown;

    /// <summary>How many times the list has changed, so that the page can tell when to render it again.</summary>
    public int Version { get; private set; }

    /// <summary>Shows <paramref name="text"/> from <paramref name="source"/> as the newest note, for the source's time.</summary>
    public void Show(MapNoteSource source, string text, bool isGood = false)
    {
        _shown.RemoveAll(note => note.Text == text);
        _shown.Add(new MapNote(_nextId++, source, text, isGood, _now() + DurationOf(source)));
        if (_shown.Count > MaxShown)
            _shown.RemoveRange(0, _shown.Count - MaxShown);
        Version++;
    }

    /// <summary>Takes down the notes from <paramref name="source"/> now.</summary>
    public void TakeDown(MapNoteSource source)
    {
        if (_shown.RemoveAll(note => note.Source == source) > 0)
            Version++;
    }

    /// <summary>Takes down the notes whose time is up. Returns whether there were any.</summary>
    public bool RemoveExpired()
    {
        DateTime now = _now();
        if (_shown.RemoveAll(note => note.Until <= now) == 0)
            return false;
        Version++;
        return true;
    }
}
