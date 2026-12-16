using Game.Logic;
using WebClient.Services;

namespace WebClient.Tests;

/// <summary>
/// When the battle screen takes input, and what a click on the board does. A click meant for a step's choice must never
/// switch heroes, however it races the answer to the last intent and the events that follow it.
/// </summary>
[TestFixture]
public class BattleInputRulesTests
{
    static readonly Hex Enemy   = new Hex(3, 3);
    static readonly Hex Partner = new Hex(5, 2);

    static readonly Dictionary<Hex, BattleIntent> AttackOnEnemy = new Dictionary<Hex, BattleIntent> { [Enemy] = new TargetIntent(7) };
    static readonly Dictionary<Hex, BattleIntent> NoChoices     = new Dictionary<Hex, BattleIntent>();

    static InputReadiness Readiness(bool holdsInput = false, bool pending = false, bool ended = false, int seat = 0, bool attached = true)
        => BattleInputRules.Readiness(attached, seat, ended, holdsInput, pending);

    [Test]
    public void Readiness_FollowsWhatIsPending()
    {
        Assert.That(Readiness(), Is.EqualTo(InputReadiness.Ready));
        Assert.That(Readiness(attached: false), Is.EqualTo(InputReadiness.None));
        Assert.That(Readiness(seat: BattleSeats.None), Is.EqualTo(InputReadiness.None));
        Assert.That(Readiness(ended: true, holdsInput: true), Is.EqualTo(InputReadiness.None), "an ended battle takes nothing");
        Assert.That(Readiness(holdsInput: true, pending: true), Is.EqualTo(InputReadiness.Playback), "playback holds input before the answer counts");
        Assert.That(Readiness(pending: true), Is.EqualTo(InputReadiness.Awaiting));
    }

    [Test]
    public void TakesInput_OnlyWhenReady()
    {
        Assert.That(BattleInputRules.TakesInput(InputReadiness.Ready), Is.True);
        Assert.That(BattleInputRules.TakesInput(InputReadiness.Awaiting), Is.False, "a second click before the answer sends nothing");
        Assert.That(BattleInputRules.TakesInput(InputReadiness.Playback), Is.False);
        Assert.That(BattleInputRules.TakesInput(InputReadiness.None), Is.False);
    }

    [Test]
    public void Click_OnAChoice_SendsItsIntent()
    {
        HexClick click = BattleInputRules.Resolve(InputReadiness.Ready, AttackOnEnemy, Enemy, heroSeatAt: null, seat: 0);
        Assert.That((click.Kind, click.Intent), Is.EqualTo((HexClickKind.Send, AttackOnEnemy[Enemy])));
    }

    [Test]
    public void Click_OnTheOtherHero_ThatIsNoChoice_ControlsIt_OnlyWhileReady()
    {
        Assert.That(BattleInputRules.Resolve(InputReadiness.Ready, AttackOnEnemy, Partner, heroSeatAt: 1, seat: 0),
            Is.EqualTo(new HexClick(HexClickKind.Switch, Seat: 1)));

        // The click a heal after an attack is meant for: the attack is sent, and the heal step is not listed yet.
        foreach (InputReadiness pending in new[] { InputReadiness.Awaiting, InputReadiness.Playback })
        {
            Assert.That(BattleInputRules.Resolve(pending, NoChoices, Partner, heroSeatAt: 1, seat: 0).Kind,
                Is.EqualTo(HexClickKind.None), $"{pending}: the click switches nothing");
        }
    }

    [Test]
    public void Click_DoesNothing_OnAnEmptyHex_OnTheHeroControlled_OrWithoutInput()
    {
        Assert.That(BattleInputRules.Resolve(InputReadiness.Ready, AttackOnEnemy, new Hex(0, 0), heroSeatAt: null, seat: 0), Is.EqualTo(HexClick.None));
        Assert.That(BattleInputRules.Resolve(InputReadiness.Ready, AttackOnEnemy, Partner, heroSeatAt: 0, seat: 0), Is.EqualTo(HexClick.None));
        Assert.That(BattleInputRules.Resolve(InputReadiness.Awaiting, AttackOnEnemy, Enemy, heroSeatAt: null, seat: 0), Is.EqualTo(HexClick.None),
            "a choice still listed while an answer is awaited is not sent twice");
    }
}
