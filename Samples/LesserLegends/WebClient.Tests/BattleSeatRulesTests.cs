using Game.Logic;
using Game.Logic.Tests;
using WebClient.Services;

namespace WebClient.Tests.Battle;

/// <summary>Who plays a seat, whether an intent may be sent, and when leaving a battle is answered.</summary>
[TestFixture]
public class BattleSeatRulesTests
{
    static BattleModel Started() => BattleTestHelper.CreateStarted(ClientGameConfig.Shared);

    [Test]
    public void PresenceOf_NamesWhoPlaysTheSeat()
    {
        Assert.That(BattleSeatRules.PresenceOf(new BattleSeat { Kind = SeatKind.Sidekick }), Is.EqualTo(SeatPresence.Sidekick));
        Assert.That(BattleSeatRules.PresenceOf(new BattleSeat { Kind = SeatKind.Human, IsConnected = true }), Is.EqualTo(SeatPresence.Connected));
        Assert.That(BattleSeatRules.PresenceOf(new BattleSeat { Kind = SeatKind.Human }), Is.EqualTo(SeatPresence.Away));
        Assert.That(BattleSeatRules.PresenceOf(new BattleSeat { Kind = SeatKind.Human, IsCovered = true }), Is.EqualTo(SeatPresence.Covered),
            "a covered seat is the sidekick's, whether or not its player is still connected");
    }

    [Test]
    public void CanSend_OnlyWhatTheBattleWouldAccept_FromASeat()
    {
        BattleModel battle = Started();
        PlayCardIntent play = new PlayCardIntent(battle.Heroes[0].Hand[0]);
        Assert.That(BattleSeatRules.CanSend(battle, 0, play), Is.True);
        Assert.That(BattleSeatRules.CanSend(battle, 0, new PlayCardIntent(CardId.FromString("not-in-hand"))), Is.False, "the battle refuses it");
        Assert.That(BattleSeatRules.CanSend(battle, BattleSeats.None, play), Is.False, "no seat");
        Assert.That(BattleSeatRules.CanSend(null!, 0, play), Is.False, "no battle");

        battle.Phase = BattlePhase.Ended;
        Assert.That(BattleSeatRules.CanSend(battle, 0, play), Is.False, "an ended battle takes nothing");
    }

    [Test]
    public void LeaveAnswered_OnceTheSeatIsCovered_OrTheBattleIsGoneOrOver()
    {
        BattleModel battle = Started();
        Assert.That(BattleSeatRules.LeaveAnswered(battle, 0, coveredAtLeave: false), Is.False, "the host has not covered the seat yet");

        battle.Seats[0].IsCovered = true;
        Assert.That(BattleSeatRules.LeaveAnswered(battle, 0, coveredAtLeave: false), Is.True, "the seat went to the sidekick");
        Assert.That(BattleSeatRules.LeaveAnswered(battle, 0, coveredAtLeave: true), Is.False,
            "a seat covered before the player left says nothing about the leave");
        Assert.That(BattleSeatRules.LeaveAnswered(battle, BattleSeats.None, coveredAtLeave: false), Is.False);

        Assert.That(BattleSeatRules.LeaveAnswered(null!, 0, coveredAtLeave: true), Is.True, "the battle is gone");
        battle.Phase = BattlePhase.Ended;
        Assert.That(BattleSeatRules.LeaveAnswered(battle, 0, coveredAtLeave: true), Is.True, "the battle is over");
    }
}
