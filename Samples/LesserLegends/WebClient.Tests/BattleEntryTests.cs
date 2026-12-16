using WebClient.Services;

namespace WebClient.Tests;

/// <summary>
/// The way into a battle (<c>Services/BattleEntry.cs</c>): the chart's flight, the cover closing, the battle screen
/// opening under it, and the cover opening once the board has drawn or the wait for it has run out.
/// </summary>
[TestFixture]
public class BattleEntryTests
{
    static readonly DateTime T0 = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);

    [Test]
    public void TheEntranceFlies_ClosesTheCover_AndOpensItOnTheDrawnBoard()
    {
        BattleEntry entry = new BattleEntry();
        entry.Start(fly: true, T0);
        Assert.That((entry.Stage, entry.HoldsHome), Is.EqualTo((EntryStage.FlyIn, true)));

        DateTime closing = T0 + BattleEntry.FlyLead;
        Assert.That(entry.Tick(closing - TimeSpan.FromMilliseconds(1)), Is.False);
        Assert.That(entry.Tick(closing), Is.True);
        Assert.That((entry.Stage, entry.HoldsHome), Is.EqualTo((EntryStage.Closing, true)));

        DateTime covered = closing + BattleEntry.CloseTime;
        entry.OnBoardDrawn(covered - TimeSpan.FromMilliseconds(1));
        Assert.That(entry.Stage, Is.EqualTo(EntryStage.Closing), "a board drawn before the cover has closed opens nothing");
        entry.Tick(covered);
        Assert.That((entry.Stage, entry.HoldsHome), Is.EqualTo((EntryStage.Covered, false)), "the battle screen opens under the closed cover");

        DateTime drawn = covered + TimeSpan.FromMilliseconds(120);
        entry.OnBoardDrawn(drawn);
        Assert.That(entry.Stage, Is.EqualTo(EntryStage.Opening));
        entry.Tick(drawn + BattleEntry.OpenTime);
        Assert.That(entry.Stage, Is.EqualTo(EntryStage.None));
    }

    [Test]
    public void WithoutTheChartInMotion_TheCoverClosesAtOnce()
    {
        BattleEntry entry = new BattleEntry();
        entry.Start(fly: false, T0);
        Assert.That(entry.Stage, Is.EqualTo(EntryStage.Closing));
        entry.Tick(T0 + BattleEntry.CloseTime);
        Assert.That(entry.Stage, Is.EqualTo(EntryStage.Covered));
    }

    [Test]
    public void ABoardThatNeverDraws_DoesNotHoldTheCover()
    {
        BattleEntry entry = new BattleEntry();
        entry.Start(fly: false, T0);
        entry.Tick(T0 + BattleEntry.CloseTime);
        DateTime limit = T0 + BattleEntry.CloseTime + BattleEntry.BoardWait;
        Assert.That(entry.Tick(limit - TimeSpan.FromMilliseconds(1)), Is.False);
        Assert.That(entry.Tick(limit), Is.True);
        Assert.That(entry.Stage, Is.EqualTo(EntryStage.Opening));
    }

    [Test]
    public void TheEntranceCanBeTurnedOff_AndStops()
    {
        BattleEntry off = new BattleEntry { Enabled = false };
        off.Start(fly: true, T0);
        Assert.That(off.Stage, Is.EqualTo(EntryStage.None));

        BattleEntry entry = new BattleEntry();
        entry.Start(fly: true, T0);
        entry.Stop();
        Assert.That((entry.Stage, entry.Tick(T0 + TimeSpan.FromHours(1))), Is.EqualTo((EntryStage.None, false)));
    }
}
