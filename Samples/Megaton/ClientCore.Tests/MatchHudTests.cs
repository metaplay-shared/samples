using Game.Logic;
using Metaplay.Core;

namespace Game.ClientCore.Tests;

/// <summary>The match screen's controls: arming, the arsenal tiles, and launching by picking a city.</summary>
[TestFixture]
public class MatchHudTests
{
    static readonly EntityId Self  = TestMatches.Nation(1);
    static readonly EntityId Rival = TestMatches.Nation(2);
    static readonly MetaTime Now   = MetaTime.Epoch;

    static (MatchHud Hud, MatchModel Match, MatchGlobeLayout Layout) MatchWithReady(params WarheadType[] ready)
    {
        MatchModel match = TestMatches.Active(Self, Rival);
        match.Nations[Self].ReadyWarheads.AddRange(ready);
        MatchHud hud = new MatchHud();
        hud.Update(match, Self, currentTickFractional: 0, Now);
        return (hud, match, MatchGlobeLayout.Build(match, TestMatches.Topology));
    }

    [Test]
    public void ATileArmsAReadyWarheadAndDisarmsItAgain()
    {
        (MatchHud hud, _, _) = MatchWithReady(WarheadType.Mt10);

        Assert.That(hud.ArmedWarhead, Is.Null);
        Assert.That(hud.ToggleArmed(WarheadType.Mt10), Is.True);
        Assert.That(hud.ArmedWarhead, Is.EqualTo(WarheadType.Mt10));
        Assert.That(hud.ToggleArmed(WarheadType.Mt10), Is.True);
        Assert.That(hud.ArmedWarhead, Is.Null);
    }

    [Test]
    public void AWarheadThatIsNotReadyCannotBeArmed()
    {
        (MatchHud hud, _, _) = MatchWithReady(WarheadType.Mt10);

        Assert.That(hud.ToggleArmed(WarheadType.Mt100), Is.False);
        Assert.That(hud.ArmedWarhead, Is.Null);
    }

    [Test]
    public void NothingCanBeArmedOutsideAnActiveRoundOrOnceEliminated()
    {
        (MatchHud hud, MatchModel match, _) = MatchWithReady(WarheadType.Mt10);

        match.Phase = MatchPhase.Ended;
        Assert.That(hud.CanActInRound, Is.False);
        Assert.That(hud.ToggleArmed(WarheadType.Mt10), Is.False);

        match.Phase = MatchPhase.Active;
        foreach (CityState city in match.Nations[Self].Cities)
            city.Population = 0;
        Assert.That(hud.CanActInRound, Is.False);
        Assert.That(hud.ToggleArmed(WarheadType.Mt10), Is.False);
    }

    [Test]
    public void PickingAnEnemyCityLaunchesTheArmedWarhead()
    {
        (MatchHud hud, MatchModel match, MatchGlobeLayout layout) = MatchWithReady(WarheadType.Mt20);
        hud.ToggleArmed(WarheadType.Mt20);
        int target = layout.GetCityId(Rival, 2);

        Assert.That(hud.TryLaunch(layout, target, Now, out MatchHudLaunch launch), Is.True);

        Assert.That((launch.Warhead, launch.TargetNation, launch.TargetCityIndex), Is.EqualTo((WarheadType.Mt20, Rival, 2)));
        Assert.That(launch.ToCityId, Is.EqualTo(target));
        // The flash is at the city the model launches from.
        int fromIndex = MatchModel.PickLaunchSourceCity(match.Nations[Self], Self, Rival, 2);
        Assert.That(launch.FromCityId, Is.EqualTo(layout.GetCityId(Self, fromIndex)));
        // The launch runs only when the server sends it back, so the model still has the warhead ready. The HUD
        // treats it as spent: disarmed, and not to be armed again.
        Assert.That(match.Nations[Self].HasReady(WarheadType.Mt20), Is.True);
        Assert.That(hud.ArmedWarhead, Is.Null);
        Assert.That(hud.CanFire(WarheadType.Mt20), Is.False);
        Assert.That(hud.ToggleArmed(WarheadType.Mt20), Is.False);
    }

    [Test]
    public void ACityTheLaunchActionRefusesIsNotATarget()
    {
        (MatchHud hud, MatchModel match, MatchGlobeLayout layout) = MatchWithReady(WarheadType.Mt10);
        match.Nations[Rival].Cities[0].Population = 0;

        Assert.That(hud.TryLaunch(layout, layout.GetCityId(Rival, 1), Now, out _), Is.False, "nothing armed");

        hud.ToggleArmed(WarheadType.Mt10);
        Assert.That(hud.TryLaunch(layout, layout.GetCityId(Self, 0), Now, out _), Is.False, "the player's own city");
        Assert.That(hud.TryLaunch(layout, layout.GetCityId(Rival, 0), Now, out _), Is.False, "a destroyed city");
        Assert.That(hud.TryLaunch(layout, worldCityId: -1, Now, out _), Is.False, "a city outside the match");
        Assert.That(hud.ArmedWarhead, Is.EqualTo(WarheadType.Mt10), "a refused pick keeps the warhead armed");
    }

    [Test]
    public void ALaunchTheServerNeverConfirmsFreesTheWarheadAfterTheTimeout()
    {
        (MatchHud hud, MatchModel match, MatchGlobeLayout layout) = MatchWithReady(WarheadType.Mt10);
        hud.ToggleArmed(WarheadType.Mt10);
        hud.TryLaunch(layout, layout.GetCityId(Rival, 0), Now, out _);

        hud.Update(match, Self, 0, Now + PendingLaunches.Timeout);
        Assert.That(hud.CanFire(WarheadType.Mt10), Is.False);

        hud.Update(match, Self, 0, Now + PendingLaunches.Timeout + MetaDuration.FromMilliseconds(1));
        Assert.That(hud.CanFire(WarheadType.Mt10), Is.True);
    }

    [Test]
    public void AnArmedWarheadThatStopsBeingReadyIsDropped()
    {
        (MatchHud hud, MatchModel match, _) = MatchWithReady(WarheadType.Mt10);
        hud.ToggleArmed(WarheadType.Mt10);
        hud.Update(match, Self, 0, Now);
        Assert.That(hud.ArmedWarhead, Is.EqualTo(WarheadType.Mt10), "still ready");

        // The match loses the armed warhead, and a warhead of the same size becomes ready later.
        match.Nations[Self].ReadyWarheads.Clear();
        hud.Update(match, Self, 0, Now);
        match.Nations[Self].ReadyWarheads.Add(WarheadType.Mt10);
        hud.Update(match, Self, 0, Now);

        Assert.That(hud.ArmedWarhead, Is.Null, "it is not armed again on its own");
    }

    [Test]
    public void ATileShowsItsWarheadsState()
    {
        (MatchHud hud, MatchModel match, _) = MatchWithReady(WarheadType.Mt10, WarheadType.Mt20);
        WarheadSpec charging = MatchModel.GetWarheadSpec(WarheadType.Mt50);
        match.Nations[Self].ChargeReadyTicks[WarheadType.Mt50] = charging.ChargeTicks;
        hud.Update(match, Self, currentTickFractional: 0, Now);
        hud.ToggleArmed(WarheadType.Mt20);

        ArsenalTile ready = hud.GetTile(WarheadType.Mt10);
        Assert.That((ready.State, ready.Label, ready.Megatons, ready.CanPress), Is.EqualTo((ArsenalTileState.Ready, "LAUNCH", 10, true)));

        ArsenalTile armed = hud.GetTile(WarheadType.Mt20);
        Assert.That((armed.State, armed.Label, armed.CanPress), Is.EqualTo((ArsenalTileState.Armed, "ARMED", true)));

        ArsenalTile idle = hud.GetTile(WarheadType.Mt100);
        Assert.That((idle.State, idle.ChargeProgress, idle.CanPress), Is.EqualTo((ArsenalTileState.Idle, 0.0, false)));

        double eightSecondsLeft = charging.ChargeTicks - 8 * MatchModel.TicksPerSecondConst;
        hud.Update(match, Self, eightSecondsLeft, Now);
        ArsenalTile tile = hud.GetTile(WarheadType.Mt50);
        Assert.That((tile.State, tile.Label, tile.CanPress), Is.EqualTo((ArsenalTileState.Charging, "8s", false)));
        Assert.That(tile.ChargeProgress, Is.EqualTo(eightSecondsLeft / charging.ChargeTicks).Within(1e-9));

        // The label shows whole seconds, rounded up.
        hud.Update(match, Self, eightSecondsLeft + 1, Now);
        Assert.That(hud.GetTile(WarheadType.Mt50).Label, Is.EqualTo("8s"));
        hud.Update(match, Self, eightSecondsLeft + MatchModel.TicksPerSecondConst, Now);
        Assert.That(hud.GetTile(WarheadType.Mt50).Label, Is.EqualTo("7s"));
    }

    [Test]
    public void TheClocksCountDownToTheRoundsStartAndEnd()
    {
        (MatchHud hud, MatchModel match, _) = MatchWithReady();
        match.RoundEndTick = 3 * MatchModel.TicksPerSecondConst;

        hud.Update(match, Self, currentTickFractional: MatchModel.TicksPerSecondConst, Now);
        Assert.That(hud.SecondsUntilRoundEnd, Is.EqualTo(2));
        Assert.That(hud.SecondsUntilStart, Is.EqualTo((double)MatchModel.StartDelayTicks / MatchModel.TicksPerSecondConst - 1));

        hud.Update(match, Self, currentTickFractional: 10 * MatchModel.TicksPerSecondConst, Now);
        Assert.That(hud.SecondsUntilRoundEnd, Is.EqualTo(0), "not below zero");
    }

    [Test]
    public void TheHintSaysWhatThePlayerCanDoNext()
    {
        (MatchHud hud, MatchModel match, _) = MatchWithReady();
        Assert.That(hud.Hint, Does.Contain("charging"));

        match.Nations[Self].ReadyWarheads.Add(WarheadType.Mt10);
        hud.Update(match, Self, currentTickFractional: 0, Now);
        Assert.That(hud.Hint, Does.Contain("arm"));

        hud.ToggleArmed(WarheadType.Mt10);
        Assert.That(hud.Hint, Is.EqualTo("Tap an enemy city to launch the 10 MT."));

        hud.ToggleArmed(WarheadType.Mt10);
        Assert.That(hud.Hint, Does.Contain("arm it"), "disarmed");
    }

    [Test]
    public void TheHintIsBuiltOnlyWhenItChanges()
    {
        // The engine clients read the hint every frame, so the HUD returns the same string until the hint changes.
        (MatchHud hud, MatchModel match, MatchGlobeLayout layout) = MatchWithReady(WarheadType.Mt10);
        hud.ToggleArmed(WarheadType.Mt10);
        string armedHint = hud.Hint;
        hud.Update(match, Self, currentTickFractional: 1, Now);
        Assert.That(hud.Hint, Is.SameAs(armedHint));

        int rivalCity = layout.GetCityId(Rival, 0);
        Assert.That(hud.TryLaunch(layout, rivalCity, Now, out _), Is.True);
        Assert.That(hud.Hint, Does.Contain("charging"), "the launched warhead is spent");
    }

    [Test]
    public void TheHintIsPlainText()
    {
        // The engine clients' fonts have no emoji, which are outside the Basic Multilingual Plane.
        (MatchHud hud, MatchModel match, _) = MatchWithReady();
        List<string> hints = new List<string> { hud.Hint };
        match.Nations[Self].ReadyWarheads.Add(WarheadType.Mt10);
        hud.Update(match, Self, currentTickFractional: 0, Now);
        hints.Add(hud.Hint);
        hud.ToggleArmed(WarheadType.Mt10);
        hints.Add(hud.Hint);

        Assert.That(hints.SelectMany(hint => hint), Has.None.Matches<char>(char.IsSurrogate));
    }

    [Test]
    public void TheResultIsThePlayersOwn()
    {
        (MatchHud hud, MatchModel match, _) = MatchWithReady();
        match.Phase = MatchPhase.Ended;

        Assert.That((hud.Result, hud.ResultTitle, hud.WinnerName), Is.EqualTo((MatchResult.Draw, "MUTUAL ANNIHILATION", "—")));
        Assert.That(hud.ResultText, Is.EqualTo("Everyone loses."));

        match.Winner = Self;
        Assert.That((hud.Result, hud.ResultTitle, hud.WinnerName), Is.EqualTo((MatchResult.Won, "VICTORY", match.Nations[Self].Name)));
        Assert.That(hud.ResultText, Is.EqualTo($"Winner: {match.Nations[Self].Name}"));

        match.Winner = Rival;
        Assert.That((hud.Result, hud.ResultTitle, hud.WinnerName), Is.EqualTo((MatchResult.Lost, "DEFEATED", match.Nations[Rival].Name)));
        Assert.That(hud.ResultText, Is.EqualTo($"Winner: {match.Nations[Rival].Name}"));
    }
}
