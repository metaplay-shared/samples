using System.Linq;
using System.Text.Json;
using Game.Logic;
using Microsoft.JSInterop;
using WebClient.Services;

namespace WebClient.Testing;

/// <summary>
/// Hands the browser tests the client's <see cref="TestState"/>. The tests call <see cref="Get"/> from the page, as
/// <c>DotNet.invokeMethodAsync('WebClient', 'GetTestState')</c> (WebClient.Tests' <c>GamePageTest.TestStateAsync</c>),
/// and <see cref="SetPlaybackSpeed"/> the same way.
/// </summary>
public static class TestStateHook
{
    /// <summary>The client service, set when it is created.</summary>
    internal static MetaplayClientService Client;

    /// <summary>The install service, set when it is created.</summary>
    internal static InstallService Install;

    /// <summary>The screen the game page shows: <c>home</c>, <c>deck</c> or <c>battle</c>. Set by the page.</summary>
    internal static string Screen;

    /// <summary>
    /// Scale the board's playback from the next beat on (<see cref="BattlePresenter.Speed"/>), as <c>?speed=</c> does when
    /// the page starts. A test that watches one playback slowly plays the rest of the battle quickly. A speed that is
    /// not a finite number of 0 or more is ignored, as the query's is.
    /// </summary>
    [JSInvokable("SetPlaybackSpeed")]
    public static void SetPlaybackSpeed(double speed)
    {
        if (double.IsFinite(speed) && speed >= 0)
            BattlePresenter.Speed = speed;
    }

    /// <summary>The client's state as <see cref="TestState"/> JSON, or null before the client service exists.</summary>
    [JSInvokable("GetTestState")]
    public static string Get()
    {
        MetaplayClientService client = Client;
        if (client == null)
            return null;

        PlayerModel  player   = client.PlayerModel;
        HeroProgress progress = player != null && player.SelectedHero != null && player.Heroes.TryGetValue(player.SelectedHero, out HeroProgress found) ? found : null;
        BattleService battle  = client.Battle;
        BattleModel   model   = battle.IsAttached ? battle.LiveModel : null;
        int           seat    = battle.Seat;

        HeroState    hero = model != null && seat >= 0 && seat < model.Heroes.Count ? model.Heroes[seat] : null;
        List<string> hand = hero?.Hand.ConvertAll(card => card.ToString());
        ActionStep step = hero != null ? BattleRules.CurrentStep(model, seat) : null;
        // The choices as the battle stands, listed as the battle screen lists them, whether or not it takes input yet.
        int? stepChoices = step != null ? BattleInput.ChoicesOf(model, seat).Intents.Count : null;

        List<string> seatPlayers = null;
        List<string> seatStatus  = null;
        if (model != null)
        {
            seatPlayers = new List<string>();
            seatStatus  = new List<string>();
            foreach (BattleSeat battleSeat in model.Seats)
            {
                seatPlayers.Add(battleSeat.Kind == SeatKind.Sidekick ? "sidekick" : battleSeat.PlayerId.ToString());
                seatStatus.Add(BattleSeatRules.PresenceOf(battleSeat).ToString().ToLowerInvariant());
            }
        }

        SeaChartModel chart        = client.Chart.Model;
        List<string>  chartShips   = null;
        List<string>  chartBattles = null;
        if (chart != null)
        {
            chartShips   = chart.Ships.Values.Select(ship => $"{ship.PlayerId}|{ship.State}|{ship.Hero}").ToList();
            chartBattles = chart.Battles.Values.Select(shown =>
            {
                string party = string.Join(",", shown.Party.Select(member => member.PlayerId.IsValid ? member.PlayerId.ToString() : "sidekick"));
                return $"{shown.Island}|{shown.Progress.Round}|{(shown.Progress.Ended ? "true" : "false")}|{party}";
            }).ToList();
        }

        TestState state = new TestState(
            ConnectionStatus: client.ConnectionStatus.ToString(),
            PlayerId:         client.PlayerId?.ToString(),
            TotalLogins:      player?.Stats.TotalLogins,
            Screen:           Screen,
            Hero:             player?.SelectedHero?.ToString(),
            Level:            player != null && player.SelectedHero != null ? player.LevelOf(player.SelectedHero) : null,
            Points:           progress?.UpgradePoints,
            Gold:             progress?.Gold,
            Matchmaking:      client.Search.Stage.ToString(),
            BattlePhase:      model?.Phase.ToString(),
            Round:            model?.Round,
            MySeat:           model != null ? seat : null,
            Acting:           hero != null ? model.IsHeroActing(seat) : null,
            Trailing:         model != null && battle.Presenter.IsTrailing,
            InputHeld:        model != null && battle.Presenter.HoldsInput,
            BattleEnded:      model != null && battle.Presenter.Ended,
            Outcome:          model?.Result?.Outcome.ToString(),
            Hand:             hand,
            StepOp:           step?.Op.ToString(),
            StepChoices:      stepChoices,
            Island:           model?.Island?.ToString(),
            SeatPlayers:      seatPlayers,
            SeatStatus:       seatStatus,
            HeroDiscard:      hero?.Discard.Count,
            CardsLeft:        hero != null ? BattleRules.CardsLeft(model, seat) : null,
            PlayableCards:    hero != null ? PlayableCards(battle.Input, seat) : null,
            ActiveCard:       hero?.ActiveCard?.ToString(),
            MySeats:          model != null ? new List<int>(battle.MySeats) : null,
            TurnsEnded:       model != null ? model.Heroes.Select(state => state.TurnEnded).ToList() : null,
            IntentsSent:      battle.IntentsSent,
            LastAnswered:     battle.LastAnswered,
            CanSignal:        battle.CanSignal,
            PingsSent:        battle.PingsSent,
            LastPingReceived: battle.LastPingReceived,
            PointerShown:     battle.Presenter.State.Pointer is BoardPointer pointer ? $"{pointer.Q},{pointer.R}" : null,
            LastCardRaised:   battle.LastCardRaised?.ToString(),
            ChartShips:       chartShips,
            ChartBattles:     chartBattles,
            InstallRoute:     Install?.Route?.ToString(),
            Handover:         client.Handover.Outcome?.ToString(),
            Entry:            client.Entry.Stage.ToString(),
            PlayerName:       player?.PlayerName);
        return JsonSerializer.Serialize(state, TestStateJson.Default.TestState);
    }

    /// <summary>The cards the hand marks playable: none while the screen takes no input, else by the battle the controls read.</summary>
    static int PlayableCards(BattleInput input, int seat)
    {
        if (!input.CanAct)
            return 0;
        BattleModel controls = input.Controls;
        return controls.Heroes[seat].Hand.Count(card => BattleRules.CanPlayCard(controls, seat, card));
    }
}
