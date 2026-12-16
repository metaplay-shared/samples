using Game.Logic;
using Game.Logic.Tests;
using Metaplay.Core;
using WebClient.Components;

namespace WebClient.Tests.Battle;

/// <summary>
/// What the battle screen says around the board: who acts, the prompt over the hand, End turn's state, the plaques'
/// status and the card in play. Seat 0 is this player's and seat 1 another person's, unless a test says otherwise.
/// </summary>
[TestFixture]
public class BattleHudTests
{
    const int Me      = 0;
    const int Partner = 1;

    static readonly int[] Coop = { Me };
    static readonly int[] Solo = { Me, Partner };

    BattleModel _battle = BattleTestHelper.CreateStarted(ClientGameConfig.Shared);

    /// <summary>The HUD with nothing playing back, so the battle shown is the model.</summary>
    BattleHud Hud(IReadOnlyList<int>? mySeats = null, (int, CardId)? playing = null, bool holdsInput = false)
        => new BattleHud(_battle, _battle, Me, mySeats ?? Coop, playing, holdsInput);

    string HeroName(int seat) => _battle.Content.Heroes[_battle.Seats[seat].Hero].Name;
    string CardName(CardId card) => _battle.Content.Cards[card].Name;

    /// <summary>Play a card of this player's hero that leaves a step to choose, and return it.</summary>
    CardId PlayACardWithAStep()
    {
        foreach (CardId card in _battle.Heroes[Me].Hand.ToList())
        {
            BattleModel tried = BattleTestHelper.CreateStarted(ClientGameConfig.Shared);
            if (BattleTestHelper.Submit(tried, Me, new PlayCardIntent(card)) == BattleRefusal.None && BattleRules.CurrentStep(tried, Me) != null)
            {
                Assert.That(BattleTestHelper.Submit(_battle, Me, new PlayCardIntent(card)), Is.EqualTo(BattleRefusal.None));
                return card;
            }
        }
        Assert.Fail("No card in the starting hand leaves a step to choose: build the battle so one does");
        return null!;
    }

    [Test]
    public void ActorName_IsTheHeroForThisPlayer_ThePlayerForAPartner_AndTheSidekickForACoveredSeat()
    {
        Assert.That(Hud().ActorName(Me), Is.EqualTo(HeroName(Me)));
        Assert.That(Hud().ActorName(Partner), Is.EqualTo(_battle.Seats[Partner].Name));
        Assert.That(Hud(Solo).ActorName(Partner), Is.EqualTo(HeroName(Partner)), "a solo player's other hero");
        Assert.That(Hud().TagName(Partner), Is.EqualTo(_battle.Seats[Partner].Name));

        _battle.Seats[Partner].IsCovered = true;
        Assert.That(Hud().ActorName(Partner, startsSentence: true), Is.EqualTo("The sidekick"));
        Assert.That(Hud().ActorName(Partner), Is.EqualTo("the sidekick"));
        Assert.That(Hud().TagName(Partner), Is.EqualTo("Sidekick"));
    }

    [Test]
    public void OtherSeats_AreThoseThisPlayerDoesNotHold()
    {
        Assert.That(Hud().OtherSeats(), Is.EqualTo(new[] { Partner }));
        Assert.That(Hud(Solo).OtherSeats(), Is.Empty);
        Assert.That(Hud(Array.Empty<int>()).OtherSeats(), Is.Empty, "a player who holds no seat sees no tags");
    }

    [Test]
    public void ActPrompt_NamesTheStep_WhileTheScreenTakesInput()
    {
        PlayACardWithAStep();
        string step = CardText.Step(BattleRules.CurrentStep(_battle, Me));
        Assert.That((Hud().StepPrompt, Hud().ActPrompt), Is.EqualTo((step, step)));
        Assert.That((Hud(holdsInput: true).StepPrompt, Hud(holdsInput: true).ActPrompt), Is.EqualTo(("", "")), "playback holds input");
    }

    [Test]
    public void ActPrompt_NamesTheOtherHerosPlay_UnlessThisPlayersHeroHasAStep()
    {
        CardId card = _battle.Heroes[Partner].Hand[0];
        Assert.That(Hud(playing: (Partner, card), holdsInput: true).ActPrompt, Is.EqualTo($"{_battle.Seats[Partner].Name} plays {CardName(card)}."));

        PlayACardWithAStep();
        Assert.That(Hud(playing: (Partner, card)).ActPrompt, Is.EqualTo(Hud().StepPrompt));
    }

    [Test]
    public void ActPrompt_SaysWhatTheBattleWaitsFor()
    {
        Assert.That(BattleTestHelper.Submit(_battle, Me, new EndHeroTurnIntent()), Is.EqualTo(BattleRefusal.None));
        Assert.That(Hud().ActPrompt, Is.EqualTo($"Waiting for {_battle.Seats[Partner].Name}."));
        Assert.That(Hud(Solo).ActPrompt, Is.EqualTo("Turn ended."), "a solo player's other hero is no one to wait for");

        _battle.HeroFigure(Me).Alive = false;
        Assert.That(Hud().ActPrompt, Is.EqualTo("Down"));

        _battle.Phase = BattlePhase.Enemies;
        Assert.That(Hud().ActPrompt, Is.EqualTo("The enemies act."));
    }

    [Test]
    public void EndTurn_IsBlockedByACardInPlay_AndCallsForThePress_OnceNoCardCanBePlayed()
    {
        Assert.That(Hud().EndTurnReady(canPress: true), Is.False, "cards can still be played");
        Assert.That(Hud().EndTurnTitle(canPress: true), Is.Null);

        PlayACardWithAStep();
        Assert.That(Hud().EndTurnBlocker, Is.EqualTo($"{HeroName(Me)} has a card in play"));
        Assert.That(Hud().EndTurnTitle(canPress: false), Is.EqualTo(Hud().EndTurnBlocker));

        while (BattleRules.CurrentStep(_battle, Me) != null)
            BattleTestHelper.Submit(_battle, Me, new SkipStepIntent());
        foreach (CardId card in _battle.Heroes[Me].Hand.ToList())
            _battle.Heroes[Me].Hand.Remove(card);
        Assert.That(Hud().EndTurnBlocker, Is.Null);
        Assert.That(Hud().EndTurnReady(canPress: true), Is.True, "no card left to play");
        Assert.That(Hud().EndTurnReady(canPress: false), Is.False);
        Assert.That(Hud(holdsInput: true).EndTurnTitle(canPress: false), Is.EqualTo("Not yet: the board is still playing"));
    }

    [Test]
    public void HeroStatus_ShowsChoosing_Playing_AndReady()
    {
        Assert.That(Hud().HeroStatus(Partner), Is.EqualTo(("choosing", "Choosing")), "the party waits for the partner");
        Assert.That(Hud().HeroStatus(Me), Is.Null, "this player knows what they are doing");

        CardId partners = _battle.Heroes[Partner].Hand[0];
        Assert.That(Hud(playing: (Partner, partners)).HeroStatus(Partner), Is.EqualTo(("playing", $"Playing {CardName(partners)}")));
        CardId mine = PlayACardWithAStep();
        Assert.That(Hud().HeroStatus(Me), Is.EqualTo(("playing", $"Playing {CardName(mine)}")));

        _battle.Heroes[Partner].TurnEnded = true;
        _battle.Heroes[Me].TurnEnded = true;
        Assert.That(Hud().HeroStatus(Partner), Is.EqualTo(("ready", "Ready")));
        Assert.That(Hud().HeroStatus(Me), Is.EqualTo(("ended", "Turn ended")));
    }

    [Test]
    public void CardInPlay_IsThisPlayers_ElseTheOneShownBeingPlayed()
    {
        Assert.That(Hud().CardInPlay(), Is.Null);
        CardId partners = _battle.Heroes[Partner].Hand[0];
        Assert.That(Hud(playing: (Partner, partners)).CardInPlay(), Is.EqualTo(((int, CardId)?)(Partner, partners)));
        CardId mine = PlayACardWithAStep();
        Assert.That(Hud(playing: (Partner, partners)).CardInPlay(), Is.EqualTo(((int, CardId)?)(Me, mine)));
    }

    [Test]
    public void StillCardInPlay_IsTheOneInPlayWhenTheHeroCameUnderControl()
    {
        StillCardInPlay still = new StillCardInPlay();
        Assert.That(still.IsStill(Me, "0/a"), Is.True, "in play as the screen opened");
        Assert.That(still.IsStill(Me, "0/a"), Is.True);
        Assert.That(still.IsStill(Me, null), Is.False);
        Assert.That(still.IsStill(Me, "0/b"), Is.False, "just played");
        Assert.That(still.IsStill(Me, "0/a"), Is.False, "once gone, a card returning is played again");
        Assert.That(still.IsStill(Partner, "1/c"), Is.True, "in play as the other hero came under control");
    }

    [Test]
    public void RopeFuse_Shows_InTheLastSeconds_WithItsTimingSetOncePerDeadline()
    {
        RopeFuse rope = new RopeFuse();
        MetaTime deadline = MetaTime.FromMillisecondsSinceEpoch(1_000_000);
        long full = RopeFuse.Seconds * 1000L;

        Assert.That(rope.StyleFor(null, 1000), Is.Null, "no turn deadline");
        Assert.That(rope.StyleFor(deadline, full + 1), Is.Null, "too early");
        string style = rope.StyleFor(deadline, full - 5000);
        Assert.That(style, Is.EqualTo($"animation-duration: {full}ms; animation-delay: -5000ms;"), "started as far in as the clock is");
        Assert.That(rope.StyleFor(deadline, full - 6000), Is.SameAs(style), "a later render keeps the timing");
        Assert.That(rope.Deadline, Is.EqualTo(deadline));

        Assert.That(rope.StyleFor(null, null), Is.Null);
        Assert.That(rope.Deadline, Is.Null);
        Assert.That(rope.StyleFor(deadline, full - 7000), Does.EndWith("-7000ms;"), "shown again, the timing is set afresh");
    }
}
