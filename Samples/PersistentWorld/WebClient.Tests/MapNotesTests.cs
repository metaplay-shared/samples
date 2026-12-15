using System;
using System.Linq;
using WebClient.Components;

namespace WebClient.Tests
{
    /// <summary>
    /// Tests the notes over the map (<see cref="MapNotes"/>), without a browser:
    /// <list type="bullet">
    /// <item>the notes of every source share one list, in the order they were shown, the newest last;</item>
    /// <item>each note stays up for its own source's time;</item>
    /// <item>at most <see cref="MapNotes.MaxShown"/> notes are up at once, and another note takes the oldest down;</item>
    /// <item>the same text shown again is listed once, as the newest note.</item>
    /// </list>
    /// The clock is the test's own.
    /// <c>MapNotesViewTests</c> tests the column that the page shows the notes in.
    /// </summary>
    [TestFixture]
    public class MapNotesTests
    {
        static readonly DateTime T0 = new DateTime(2026, 11, 13, 12, 0, 0, DateTimeKind.Utc);

        DateTime _now;

        MapNotes NewNotes()
        {
            _now = T0;
            return new MapNotes(() => _now);
        }

        static string[] Texts(MapNotes notes) => notes.Shown.Select(note => note.Text).ToArray();

        [Test]
        public void NotesFromAnySource_AreListedInTheOrderShown_TheNewestLast()
        {
            MapNotes notes = NewNotes();

            notes.Show(MapNoteSource.Items, "Harvested Turnip ×3", isGood: true);
            notes.Show(MapNoteSource.Merchant, "You weren't next to the merchant.");

            Assert.That(notes.Shown.Select(note => (note.Source, note.Text, note.IsGood)), Is.EqualTo(new[]
            {
                (MapNoteSource.Items, "Harvested Turnip ×3", true),
                (MapNoteSource.Merchant, "You weren't next to the merchant.", false),
            }));
            Assert.That(notes.Shown.Select(note => note.Id).Distinct().Count(), Is.EqualTo(2), "each note has an id of its own");
        }

        [Test]
        public void ANewNote_LeavesTheNotesAlreadyUpAsTheyAre()
        {
            MapNotes notes = NewNotes();
            notes.Show(MapNoteSource.Items, "first");
            MapNote first = notes.Shown.Single();

            _now += TimeSpan.FromSeconds(1);
            notes.Show(MapNoteSource.Trade, "second");

            Assert.That(notes.Shown[0], Is.SameAs(first));
        }

        [Test]
        public void MoreThanFit_TakeTheOldestDown()
        {
            MapNotes notes = NewNotes();
            string[] shown = Enumerable.Range(1, MapNotes.MaxShown + 2).Select(i => $"note {i}").ToArray();

            foreach (string text in shown)
                notes.Show(MapNoteSource.Items, text);

            Assert.That(Texts(notes), Is.EqualTo(shown.Skip(2)));
        }

        [Test]
        public void TheSameTextAgain_IsListedOnce_AsTheNewest_WithANewIdAndItsWholeTime()
        {
            MapNotes notes = NewNotes();
            notes.Show(MapNoteSource.Items, "Someone else picked that up first");
            notes.Show(MapNoteSource.Merchant, "Bought Turnip seeds ×1", isGood: true);
            int firstId = notes.Shown[0].Id;

            _now += TimeSpan.FromSeconds(2);
            notes.Show(MapNoteSource.Items, "Someone else picked that up first");

            Assert.That(Texts(notes), Is.EqualTo(new[] { "Bought Turnip seeds ×1", "Someone else picked that up first" }));
            MapNote again = notes.Shown[1];
            Assert.That(again.Id, Is.Not.EqualTo(firstId), "a new note, which the page shows with an element of its own");
            Assert.That(again.Until, Is.EqualTo(_now + MapNotes.DurationOf(MapNoteSource.Items)));
        }

        [Test]
        public void TheSameTextAgain_DoesntTakeAnotherNoteDown_WhenAsManyAsFitAreUp()
        {
            MapNotes notes = NewNotes();
            string[] shown = Enumerable.Range(1, MapNotes.MaxShown).Select(i => $"note {i}").ToArray();
            foreach (string text in shown)
                notes.Show(MapNoteSource.Items, text);

            notes.Show(MapNoteSource.Items, shown[0]);

            Assert.That(Texts(notes), Is.EqualTo(shown.Skip(1).Append(shown[0])));
        }

        [Test]
        public void EachNote_IsTakenDown_WhenItsOwnSourcesTimeIsUp()
        {
            MapNotes notes = NewNotes();
            TimeSpan merchant = MapNotes.DurationOf(MapNoteSource.Merchant);
            TimeSpan items    = MapNotes.DurationOf(MapNoteSource.Items);
            Assert.That(merchant, Is.GreaterThan(items + TimeSpan.FromSeconds(1)), "a merchant's note stays up longer than one from the items HUD");
            notes.Show(MapNoteSource.Merchant, "Sold Pumpkin ×2 for 30 coins", isGood: true);
            _now += TimeSpan.FromSeconds(1);
            notes.Show(MapNoteSource.Items, "Can't plant here");

            // The newer note, with the shorter time, goes first, and the older note stays where it is.
            _now = T0 + TimeSpan.FromSeconds(1) + items - TimeSpan.FromMilliseconds(1);
            Assert.That(notes.RemoveExpired(), Is.False);
            Assert.That(Texts(notes), Has.Length.EqualTo(2));
            _now += TimeSpan.FromMilliseconds(1);
            Assert.That(notes.RemoveExpired(), Is.True);
            Assert.That(Texts(notes), Is.EqualTo(new[] { "Sold Pumpkin ×2 for 30 coins" }));

            _now = T0 + merchant - TimeSpan.FromMilliseconds(1);
            Assert.That(notes.RemoveExpired(), Is.False);
            _now += TimeSpan.FromMilliseconds(1);
            Assert.That(notes.RemoveExpired(), Is.True);
            Assert.That(notes.Shown, Is.Empty);
        }

        [Test]
        public void TakingDownASource_TakesDownOnlyItsNotes()
        {
            MapNotes notes = NewNotes();
            notes.Show(MapNoteSource.Move, "Can't go there");
            notes.Show(MapNoteSource.Items, "Nothing here.");

            notes.TakeDown(MapNoteSource.Move);

            Assert.That(Texts(notes), Is.EqualTo(new[] { "Nothing here." }));
        }

        [Test]
        public void TheVersion_ChangesWithTheList_AndOnlyThen()
        {
            MapNotes notes = NewNotes();
            int version = notes.Version;

            notes.Show(MapNoteSource.Move, "Can't go there");
            Assert.That(notes.Version, Is.Not.EqualTo(version), "a note shown");
            version = notes.Version;

            notes.RemoveExpired();
            notes.TakeDown(MapNoteSource.Trade);
            Assert.That(notes.Version, Is.EqualTo(version), "nothing taken down");

            _now += MapNotes.DurationOf(MapNoteSource.Move);
            notes.RemoveExpired();
            Assert.That(notes.Version, Is.Not.EqualTo(version), "a note's time up");

            notes.Show(MapNoteSource.Move, "Can't go there");
            version = notes.Version;
            notes.TakeDown(MapNoteSource.Move);
            Assert.That(notes.Version, Is.Not.EqualTo(version), "a source's notes taken down");
        }
    }
}
