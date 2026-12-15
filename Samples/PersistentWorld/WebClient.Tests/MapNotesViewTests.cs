using System.Text.RegularExpressions;
using Microsoft.Playwright;
using WebClient.Components;

namespace WebClient.Tests;

/// <summary>
/// E2E tests for the notes over the map (<see cref="MapNotes"/>, shown by <c>MapNotesView</c>):
/// <list type="bullet">
/// <item>the notes of every source share one column, in the order they were shown, the newest last;</item>
/// <item>at most <see cref="MapNotes.MaxShown"/> notes are up at once;</item>
/// <item>the same text shown again is listed once, as the newest note;</item>
/// <item>each note stays up for its own source's time;</item>
/// <item>each note keeps its element while it is up.</item>
/// </list>
/// <para>
/// The tests run on the development-only map preview with its note buttons (<c>/dev/map?notes=1</c>), so they need no world on a
/// server.
/// Each button shows a stand-in note from its source.
/// Except for the test of each note's time, the preview also holds the notes up until another note takes them down
/// (<c>holdNotes=1</c>), so that no note leaves by itself while a busy machine runs a test's steps.
/// The stand-in notes from the items HUD and the merchant are good news, and those of a refused move and of a trade are not.
/// </para>
/// <para>
/// How each source's own notes reach the column is tested with the feature that shows them.
/// The list itself is tested without a browser, in <see cref="MapNotesTests"/>.
/// </para>
/// </summary>
[TestFixture]
public class MapNotesViewTests : GamePageTest
{
    const int ViewWidth  = 390;
    const int ViewHeight = 844;

    static readonly TimeSpan LoadTimeout = TimeSpan.FromSeconds(30);

    public override BrowserNewContextOptions ContextOptions() => new BrowserNewContextOptions
    {
        ViewportSize      = new ViewportSize { Width = ViewWidth, Height = ViewHeight },
        DeviceScaleFactor = 2,
        HasTouch          = true,
    };

    ILocator Map => Page.GetByTestId("world-map");

    GamePlayer You => new GamePlayer(Page);

    /// <summary>The preview's button that shows the stand-in note from <paramref name="source"/>.</summary>
    ILocator NoteButton(MapNoteSource source) =>
        Page.Locator($"[data-testid=dev-map-note][data-note-source={MapNotes.SourceName(source)}]");

    /// <summary>Opens the preview with its note buttons, holding the notes up unless <paramref name="holdNotes"/> is false.</summary>
    async Task OpenPreviewAsync(bool holdNotes = true)
    {
        await Page.GotoAsync(ClientUrl("/dev/map", holdNotes ? "you=47,51&notes=1&holdNotes=1" : "you=47,51&notes=1"));
        await Expect(Map).ToHaveAttributeAsync("data-ready", "true", new() { Timeout = (float)LoadTimeout.TotalMilliseconds });
        await Expect(You.NoteColumn).ToBeAttachedAsync();
    }

    async Task ShowAsync(params MapNoteSource[] sources)
    {
        foreach (MapNoteSource source in sources)
            await NoteButton(source).ClickAsync();
    }

    /// <summary>Wait until the notes up are from <paramref name="sources"/>, in that order, the oldest first.</summary>
    async Task ExpectNotesUpFromAsync(params MapNoteSource[] sources)
    {
        await Expect(You.NotesUp).ToHaveCountAsync(sources.Length);
        for (int i = 0; i < sources.Length; i++)
            await Expect(You.NotesUp.Nth(i)).ToHaveAttributeAsync("data-note-source", MapNotes.SourceName(sources[i]));
    }

    static readonly Regex IsGood = new Regex(@"\bis-good\b");

    [Test]
    public async Task TwoNotesInARow_BothShow_InTheOrderShown_EachInItsStyle()
    {
        await OpenPreviewAsync();
        await Expect(You.NotesUp).ToHaveCountAsync(0);

        await ShowAsync(MapNoteSource.Move, MapNoteSource.Items);

        await ExpectNotesUpFromAsync(MapNoteSource.Move, MapNoteSource.Items);
        await Expect(You.NotesUp.Nth(0)).ToHaveTextAsync("Can't go there");
        await Expect(You.NotesUp.Nth(0)).Not.ToHaveClassAsync(IsGood);
        await Expect(You.NotesUp.Nth(1)).ToHaveClassAsync(IsGood);
        // One live region holds all of the notes, and announces what is added to it.
        await Expect(You.NoteColumn).ToHaveAttributeAsync("role", "log");
        await Expect(You.NoteColumn).ToHaveAttributeAsync("aria-live", "polite");
    }

    [Test]
    public async Task AnotherNote_WhenAsManyAsFitAreUp_TakesTheOldestDown()
    {
        MapNoteSource[] sources = { MapNoteSource.Move, MapNoteSource.Items, MapNoteSource.Trade, MapNoteSource.Merchant };
        Assert.That(sources, Has.Length.GreaterThan(MapNotes.MaxShown), "the preview has notes from more sources than fit at once");
        await OpenPreviewAsync();
        await ShowAsync(sources.Take(MapNotes.MaxShown).ToArray());
        await ExpectNotesUpFromAsync(sources.Take(MapNotes.MaxShown).ToArray());
        await You.WatchNotesAsync();

        await ShowAsync(sources[MapNotes.MaxShown]);

        await ExpectNotesUpFromAsync(sources.Skip(1).Take(MapNotes.MaxShown).ToArray());
        GamePlayer.NoteHistory history = await You.NoteHistoryAsync();
        GamePlayer.SeenNote oldest = history.From(sources[0]).Single();
        GamePlayer.SeenNote newest = history.From(sources[MapNotes.MaxShown]).Single();
        Assert.That(oldest.RemovedAt, Is.EqualTo(newest.AddedAt), "the oldest went as the new one came, not when its time was up");
        Assert.That(history.Notes.Count(note => note.RemovedAt != null), Is.EqualTo(1), "the others stayed");
    }

    [Test]
    public async Task TheSameNoteAgain_IsNotShownTwice_ButMovesToTheEnd_AsANewNote()
    {
        await OpenPreviewAsync();
        await ShowAsync(MapNoteSource.Items, MapNoteSource.Merchant);
        await ExpectNotesUpFromAsync(MapNoteSource.Items, MapNoteSource.Merchant);
        string text = (await You.NotesUp.Nth(0).TextContentAsync())!;
        await You.WatchNotesAsync();

        await ShowAsync(MapNoteSource.Items);

        await ExpectNotesUpFromAsync(MapNoteSource.Merchant, MapNoteSource.Items);
        await Expect(You.NotesUp.Nth(1)).ToHaveTextAsync(text);
        GamePlayer.NoteHistory history = await You.NoteHistoryAsync();
        Assert.That(history.From(MapNoteSource.Items).Select(note => (note.WasUp, note.RemovedAt != null)), Is.EqualTo(new[] { (true, true), (false, false) }),
            "the note up was taken down, and the text shown again as a new note, with an element of its own, which a screen reader announces");
        Assert.That(history.From(MapNoteSource.Merchant).Single().RemovedAt, Is.Null, "the other note stayed where it was");
    }

    /// <summary>
    /// Each note leaves when its own source's time is up, measured on the page from when its element is added to when it is taken
    /// off.
    /// So a newer note with a shorter time leaves before an older note with a longer time, and the older note stays where it is
    /// meanwhile.
    /// </summary>
    [Test]
    public async Task EachNote_LeavesWhenItsOwnSourcesTimeIsUp()
    {
        TimeSpan longer  = MapNotes.DurationOf(MapNoteSource.Merchant);
        TimeSpan shorter = MapNotes.DurationOf(MapNoteSource.Move);
        Assert.That(longer, Is.GreaterThan(shorter + TimeSpan.FromSeconds(1)), "the merchant's notes stay up longer than a refused move's");
        await OpenPreviewAsync(holdNotes: false);
        await You.WatchNotesAsync();

        await ShowAsync(MapNoteSource.Merchant, MapNoteSource.Move);

        await WaitForAsync(async () => (await You.NoteHistoryAsync()).Notes.Count(note => note.RemovedAt != null) == 2, "both notes to leave",
            (int)(longer + TimeSpan.FromSeconds(10)).TotalMilliseconds);
        GamePlayer.NoteHistory history = await You.NoteHistoryAsync();
        GamePlayer.SeenNote merchant = history.From(MapNoteSource.Merchant).Single();
        GamePlayer.SeenNote move     = history.From(MapNoteSource.Move).Single();
        Assert.That(move.AddedAt, Is.GreaterThan(merchant.AddedAt));
        Assert.That(move.RemovedAt!.Value, Is.LessThan(merchant.RemovedAt!.Value), "the newer, shorter note left first");
        // A note is taken down at the first frame after its time is up, and frames come slower on a busy machine.
        Assert.That(move.RemovedAt.Value - move.AddedAt, Is.InRange(shorter.TotalMilliseconds - 100, shorter.TotalMilliseconds + 1500));
        Assert.That(merchant.RemovedAt.Value - merchant.AddedAt, Is.InRange(longer.TotalMilliseconds - 100, longer.TotalMilliseconds + 1500));
    }

    /// <summary>
    /// A note holds still while it is up, even though the page renders on every frame and other notes come and go meanwhile.
    /// It keeps one element in the same column, which shows its text once and keeps it, and its pop-in plays out until the note is
    /// fully in view.
    /// </summary>
    [Test]
    public async Task ANote_KeepsItsElement_WhileItIsUp_AsOtherNotesComeAndGo()
    {
        await OpenPreviewAsync();
        await ShowAsync(MapNoteSource.Merchant);
        ILocator first = You.NotesUp.Nth(0);
        await Expect(first).ToHaveCSSAsync("opacity", "1");
        await You.WatchNotesAsync();

        await ShowAsync(MapNoteSource.Move, MapNoteSource.Items, MapNoteSource.Move);
        // Let a few more frames render.
        await Page.WaitForTimeoutAsync(300);

        await ExpectNotesUpFromAsync(MapNoteSource.Merchant, MapNoteSource.Items, MapNoteSource.Move);
        GamePlayer.NoteHistory history = await You.NoteHistoryAsync();
        GamePlayer.SeenNote merchant = history.From(MapNoteSource.Merchant).Single();
        Assert.That((merchant.WasUp, merchant.Texts.Count, merchant.RemovedAt), Is.EqualTo((true, 1, (double?)null)), "the note up kept its element and its text");
        Assert.That(history.SameColumn, Is.True, "the column stayed the same element");
        await Expect(first).ToHaveCSSAsync("opacity", "1");
    }

    [Test]
    public async Task TapsOnTheNotes_GoThroughToTheMap()
    {
        await OpenPreviewAsync();
        await ShowAsync(MapNoteSource.Move);
        LocatorBoundingBoxResult note = (await You.NotesUp.Nth(0).BoundingBoxAsync())!;

        await Page.Mouse.ClickAsync(note.X + note.Width / 2, note.Y + note.Height / 2);

        await Expect(Map).ToHaveAttributeAsync("data-last-tap", new Regex(@"^\d+,\d+$"));
    }

    /// <summary>Screenshots at phone size of three notes over the map, and over the inventory sheet, attached to the test result for a look.</summary>
    [Test]
    public async Task Screenshot_ThreeNotes_OverTheMap_AndOverASheet()
    {
        await OpenPreviewAsync();
        await Expect(Map).ToHaveAttributeAsync("data-art", "loaded", new() { Timeout = (float)LoadTimeout.TotalMilliseconds });
        string directory = Path.Combine(TestContext.CurrentContext.WorkDirectory, "screenshots");
        Directory.CreateDirectory(directory);

        await ShowAsync(MapNoteSource.Move, MapNoteSource.Items, MapNoteSource.Merchant);
        await Expect(You.NotesUp.Nth(2)).ToHaveCSSAsync("opacity", "1");
        string overMap = Path.Combine(directory, "notes-over-the-map.png");
        await Page.ScreenshotAsync(new() { Path = overMap });
        TestContext.AddTestAttachment(overMap, "Three notes under the top bar, the newest at the bottom");

        await Page.GetByRole(AriaRole.Button, new() { Name = "Inventory", Exact = true }).ClickAsync();
        await ShowAsync(MapNoteSource.Trade, MapNoteSource.Items, MapNoteSource.Move);
        // Let the sheet's slide-in and the pop-ins finish.
        await Page.WaitForTimeoutAsync(500);
        string overSheet = Path.Combine(directory, "notes-over-a-sheet.png");
        await Page.ScreenshotAsync(new() { Path = overSheet });
        TestContext.AddTestAttachment(overSheet, "Three notes over the open inventory sheet");
    }

    static async Task WaitForAsync(Func<Task<bool>> condition, string what, int timeoutMs = 10000)
    {
        DateTime deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (DateTime.UtcNow < deadline)
        {
            if (await condition())
                return;
            await Task.Delay(50);
        }
        throw new AssertionException($"Timed out waiting for {what}.");
    }
}
