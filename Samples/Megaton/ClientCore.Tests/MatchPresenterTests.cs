using Game.Logic;
using Metaplay.Core;

namespace Game.ClientCore.Tests;

/// <summary>
/// What the screens and the globe show: which scene the globe gets, when it starts over, and the player's taps. The
/// flow's state is set up without a session, as a client's frame would read it.
/// </summary>
[TestFixture]
public class MatchPresenterTests
{
    static readonly EntityId Self  = TestMatches.Nation(1);
    static readonly EntityId Rival = TestMatches.Nation(2);
    static readonly MetaTime Now   = MetaTime.Epoch;

    MatchPresenter _presenter = null!;

    [SetUp]
    public void SetUp()
    {
        MatchmakingFlow flow = new MatchmakingFlow(new MatchClient(), _ => { }, new EmptyMatchModelClientListener());
        _presenter = new MatchPresenter(flow, TestMatches.Topology);
    }

    static MatchModel CreateMatch(ulong id)
    {
        MatchModel match = TestMatches.Active(Self, Rival);
        match.EntityId = EntityId.Create(EntityKindGame.Match, id);
        return match;
    }

    void ShowMenu() => _presenter.Update(match: null, Self, ClientScreen.Menu, matchTickFractional: 0, Now);

    void ShowMatch(MatchModel match) => _presenter.Update(match, Self, ClientScreen.Match, matchTickFractional: 0, Now);

    [Test]
    public void TheMenuShowsTheDemoTraffic()
    {
        ShowMenu();
        Assert.That((_presenter.SceneStartsOver, _presenter.SceneChanged, _presenter.ShowsMatch), Is.EqualTo((true, true, false)));
        Assert.That(_presenter.Layout, Is.Null);
        Assert.That(_presenter.Scene.Missiles, Is.Not.Empty);
        Assert.That(_presenter.Scene.SelfBlocId, Is.EqualTo(-1));

        ShowMenu();
        Assert.That((_presenter.SceneStartsOver, _presenter.SceneChanged), Is.EqualTo((false, false)), "the demo's next scene is not due yet");
    }

    [Test]
    public void TheGlobeStartsOverBetweenTheMenuAndAMatchAndBetweenMatches()
    {
        MatchModel match = CreateMatch(1);
        ShowMenu();

        ShowMatch(match);
        Assert.That((_presenter.SceneStartsOver, _presenter.SceneChanged, _presenter.ShowsMatch), Is.EqualTo((true, true, true)));
        Assert.That(_presenter.Layout, Is.Not.Null);
        Assert.That(_presenter.Hud.Match, Is.SameAs(match));
        Assert.That(_presenter.Scene.Cities, Has.Count.EqualTo(2 * MatchModel.CitiesPerNation));

        ShowMatch(match);
        Assert.That((_presenter.SceneStartsOver, _presenter.SceneChanged), Is.EqualTo((false, false)));

        // A new copy of the same match continues the globe with a new scene.
        ShowMatch(CreateMatch(1));
        Assert.That((_presenter.SceneStartsOver, _presenter.SceneChanged), Is.EqualTo((false, true)));

        ShowMatch(CreateMatch(2));
        Assert.That((_presenter.SceneStartsOver, _presenter.SceneChanged), Is.EqualTo((true, true)));

        ShowMenu();
        Assert.That((_presenter.SceneStartsOver, _presenter.SceneChanged, _presenter.ShowsMatch), Is.EqualTo((true, true, false)));
        Assert.That((_presenter.Layout, _presenter.Hud.Match), Is.EqualTo(((MatchGlobeLayout?)null, (MatchModel?)null)));
    }

    [Test]
    public void AMatchChangeCreatesAScene()
    {
        MatchModel match = CreateMatch(1);
        ShowMatch(match);

        _presenter.OnMatchChanged();
        ShowMatch(match);
        Assert.That(_presenter.SceneChanged, Is.True);
    }

    [Test]
    public void ArmingMarksTheTargetsAndALaunchClearsThem()
    {
        MatchModel match = CreateMatch(1);
        match.Nations[Self].ReadyWarheads.Add(WarheadType.Mt10);
        ShowMatch(match);

        Assert.That(_presenter.ToggleArmed(WarheadType.Mt10), Is.True);
        ShowMatch(match);
        Assert.That(_presenter.SceneChanged, Is.True);
        Assert.That(_presenter.Scene.Cities.Any(city => city.Targetable), Is.True);

        int target = _presenter.Layout.GetCityId(Rival, 1);
        Assert.That(_presenter.TryLaunchAt(target, Now, out MatchHudLaunch launch), Is.True);
        Assert.That((launch.TargetNation, launch.ToCityId), Is.EqualTo((Rival, target)));

        ShowMatch(match);
        Assert.That(_presenter.SceneChanged, Is.True);
        Assert.That(_presenter.Scene.Cities.Any(city => city.Targetable), Is.False);
        Assert.That(_presenter.TryLaunchAt(target, Now, out _), Is.False, "nothing armed");
    }

    [Test]
    public void TheScreenAndTheHudComeFromTheSameMatch()
    {
        MatchModel match = CreateMatch(1);
        _presenter.Update(match, Self, ClientScreen.Briefing, matchTickFractional: 0, Now);
        Assert.That((_presenter.Screen, _presenter.ShowsMatch), Is.EqualTo((ClientScreen.Briefing, true)));
        Assert.That(_presenter.Hud.Match, Is.SameAs(match));

        _presenter.Update(match, Self, ClientScreen.FindingMatch, matchTickFractional: 0, Now);
        Assert.That(_presenter.Hud.Match, Is.Null, "the menu has no match controls");
    }
}
