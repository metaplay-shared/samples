using System.Text.Json.Serialization;

namespace WebClient.Testing;

/// <summary>
/// What the browser tests read from the running client, without going through the UI. Add what your tests need: a
/// property here, set in <see cref="TestStateHook.Get"/>. Only plain types (strings, numbers, bools and lists of them),
/// because WebClient.Tests compiles this file in too, without the SDK.
/// </summary>
/// <param name="Screen">The screen shown: <c>home</c>, <c>deck</c> or <c>battle</c>, or null before the first one.</param>
/// <param name="Hero">The selected hero's id, such as <c>thessa</c>.</param>
/// <param name="Level">The selected hero's level.</param>
/// <param name="Points">The selected hero's unspent upgrade points.</param>
/// <param name="Gold">The selected hero's gold.</param>
/// <param name="Matchmaking">The search for a battle (<c>Services/SearchFlow.cs</c>): <c>Idle</c>, <c>StartingSolo</c>, <c>Queued</c>, <c>Cancelling</c>, <c>AwaitingBattle</c>, <c>PartnerFound</c> or <c>Failed</c>.</param>
/// <param name="BattlePhase">The attached battle's phase (<c>Muster</c>, <c>Heroes</c>, <c>Enemies</c>, <c>Ended</c>), or null.</param>
/// <param name="Round">The battle's round in the model, or null.</param>
/// <param name="MySeat">This player's seat in the battle, or null.</param>
/// <param name="Acting">This player's hero is acting in the party turn: it has not ended its turn. Null outside a battle.</param>
/// <param name="Trailing">The board is still playing back events.</param>
/// <param name="InputHeld">An event that changes what this player can choose is still waiting or playing back, so the battle screen takes no input. The partner's play does not hold it.</param>
/// <param name="BattleEnded">The board has finished showing the battle's end, so the result screen is up.</param>
/// <param name="Outcome">The battle's outcome (<c>Completed</c>, <c>Retreated</c>, <c>Wiped</c>, <c>Abandoned</c>), or null.</param>
/// <param name="Hand">The card ids in this player's battle hand.</param>
/// <param name="StepOp">The op of the step this player's hero is resolving (<c>Move</c>, <c>Attack</c>, <c>Heal</c>), or null.</param>
/// <param name="StepChoices">How many hexes or figures that step offers, which the board highlights for this player, or null when no step is waiting.</param>
/// <param name="Island">The battle's island id once the muster has picked it, or null.</param>
/// <param name="SeatPlayers">Per seat, the player id of a human seat or <c>sidekick</c>, or null outside a battle.</param>
/// <param name="SeatStatus">Per seat: <c>sidekick</c>, <c>covered</c>, <c>connected</c> or <c>away</c>, or null outside a battle.</param>
/// <param name="HeroDiscard">The number of cards in this player's discard pile, or null.</param>
/// <param name="CardsLeft">The cards this player's hero may still play this turn, or null.</param>
/// <param name="PlayableCards">The cards in this player's hand the screen marks playable now: none while it takes no input. Null outside a battle.</param>
/// <param name="ActiveCard">The card this player's hero has in play, or null.</param>
/// <param name="MySeats">Every seat this player holds: both in a solo battle, where <c>MySeat</c> is the one controlled.</param>
/// <param name="IntentsSent">The number of battle intents this page has sent. Each gets the next request id, from 1.</param>
/// <param name="LastAnswered">The request id of the last intent answered, by the action it became or a refusal, or 0.</param>
/// <param name="TurnsEnded">For each seat, whether its hero has ended its part of the party turn, or null outside a battle.</param>
/// <param name="CanSignal">Whether this player can signal a partner in the attached battle (<c>BattleService.CanSignal</c>).</param>
/// <param name="PingsSent">The pings this page has sent.</param>
/// <param name="LastPingReceived">The last ping received from the other seat, the partner's or the sidekick's, as <c>Kind q,r</c>, or null.</param>
/// <param name="PointerShown">The hex the board marks as the other seat's pointer, as <c>q,r</c>, or null.</param>
/// <param name="LastCardRaised">The last card the other seat raised, the partner's or the sidekick's, or null before any.</param>
/// <param name="ChartShips">The Sea Chart's ships, each as <c>playerId|State|hero</c> with the state <c>Port</c>, <c>Searching</c> or <c>Battle</c>, or null when the client holds no chart.</param>
/// <param name="ChartBattles">The Sea Chart's battles, each as <c>island|round|ended|party</c>: ended is <c>true</c> or <c>false</c>, and the party is the seats' player ids, or <c>sidekick</c>, joined by commas. Null when the client holds no chart.</param>
/// <param name="InstallRoute">How this browser installs the game (<c>None</c>, <c>Installed</c>, <c>Prompt</c>, <c>HomeScreen</c>, <c>Dock</c>), or null until the browser has answered.</param>
/// <param name="Handover">What the guest handover last did (<c>Armed</c>, <c>Refused</c>, <c>Adopted</c>, <c>NoCode</c>, <c>NoAnswer</c>), or null when it has done nothing (<c>Services/GuestHandover.cs</c>).</param>
/// <param name="Entry">The battle's entrance (<c>Services/BattleEntry.cs</c>): <c>None</c>, <c>FlyIn</c>, <c>Closing</c>, <c>Covered</c> or <c>Opening</c>.</param>
/// <param name="PlayerName">The player's name, as the partner's search panel shows it when the two are paired.</param>
public record TestState(
    string        ConnectionStatus,
    string?       PlayerId,
    int?          TotalLogins,
    string?       Screen,
    string?       Hero,
    int?          Level,
    int?          Points,
    int?          Gold,
    string?       Matchmaking,
    string?       BattlePhase,
    int?          Round,
    int?          MySeat,
    bool?         Acting,
    bool          Trailing,
    bool          InputHeld,
    bool          BattleEnded,
    string?       Outcome,
    List<string>? Hand,
    string?       StepOp,
    int?          StepChoices,
    string?       Island,
    List<string>? SeatPlayers,
    List<string>? SeatStatus,
    int?          HeroDiscard,
    int?          CardsLeft,
    int?          PlayableCards,
    string?       ActiveCard,
    List<int>?    MySeats,
    List<bool>?   TurnsEnded,
    int           IntentsSent,
    int           LastAnswered,
    bool          CanSignal,
    int           PingsSent,
    string?       LastPingReceived,
    string?       PointerShown,
    string?       LastCardRaised,
    List<string>? ChartShips,
    List<string>? ChartBattles,
    string?       InstallRoute,
    string?       Handover,
    string?       Entry,
    string?       PlayerName);

/// <summary>
/// The source-generated serializer for <see cref="TestState"/>, which a trimmed client can still run.
/// </summary>
[JsonSerializable(typeof(TestState))]
internal partial class TestStateJson : JsonSerializerContext { }
