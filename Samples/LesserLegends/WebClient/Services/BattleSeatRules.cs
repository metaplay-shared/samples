using Game.Logic;

namespace WebClient.Services;

/// <summary>Who plays a seat right now, as the screens and the browser tests describe it.</summary>
public enum SeatPresence
{
    /// <summary>The CPU sidekick holds the seat for the whole battle.</summary>
    Sidekick,
    /// <summary>The seat's player is gone and the sidekick plays it.</summary>
    Covered,
    Connected,
    /// <summary>The seat's player is disconnected, and the seat is not covered yet.</summary>
    Away,
}

/// <summary>
/// What <see cref="BattleService"/> decides from the battle and the seat alone: who plays a seat, whether an intent may
/// be sent, and when the host has answered this player's leaving.
/// </summary>
public static class BattleSeatRules
{
    public static SeatPresence PresenceOf(BattleSeat seat)
        => seat.Kind == SeatKind.Sidekick ? SeatPresence.Sidekick
         : seat.IsCovered ? SeatPresence.Covered
         : seat.IsConnected ? SeatPresence.Connected
         : SeatPresence.Away;

    /// <summary>The title of a seat's presence light.</summary>
    public static string PresenceLabel(SeatPresence presence) => presence switch
    {
        SeatPresence.Covered   => "Away, played by the sidekick",
        SeatPresence.Connected => "Connected",
        _                      => "Away",
    };

    /// <summary>Whether <paramref name="seat"/> may send the intent as <paramref name="model"/> stands. Used to enable controls.</summary>
    public static bool CanSend(BattleModel model, int seat, BattleIntent intent)
        => model != null && seat >= 0 && !model.IsEnded && intent.Check(model, seat) == BattleRefusal.None;

    /// <summary>Whether the sidekick plays <paramref name="seat"/> in place of its gone player.</summary>
    public static bool SeatCovered(BattleModel model, int seat)
        => model != null && seat >= 0 && seat < model.Seats.Count && model.Seats[seat].IsCovered;

    /// <summary>
    /// Whether the host has answered this player's leaving, so the battle may be dismissed: the battle is gone or over,
    /// or the seat has been handed to the sidekick since. A seat already covered when the player left
    /// (<paramref name="coveredAtLeave"/>) answers nothing by staying covered.
    /// </summary>
    public static bool LeaveAnswered(BattleModel model, int seat, bool coveredAtLeave)
        => model == null || model.IsEnded || (!coveredAtLeave && SeatCovered(model, seat));
}
