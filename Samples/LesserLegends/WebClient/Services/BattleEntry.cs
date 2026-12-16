namespace WebClient.Services;

/// <summary>Where the battle's entrance stands (<see cref="BattleEntry"/>).</summary>
public enum EntryStage
{
    /// <summary>No entrance: the screen the page chooses shows as it is.</summary>
    None,
    /// <summary>The home screen stays, and the Sea Chart's camera flies in to the battle's island.</summary>
    FlyIn,
    /// <summary>The home screen stays, and the cover closes over it as the camera arrives.</summary>
    Closing,
    /// <summary>The cover is closed, and the battle screen has opened under it. It waits for the board's first frame.</summary>
    Covered,
    /// <summary>The cover opens on the battle.</summary>
    Opening,
}

/// <summary>
/// The way into a battle from the home screen, as one state: the Sea Chart's camera flies in to the battle's island, a
/// cover closes over the screen as it arrives, the battle screen opens under the cover, and the cover opens once the
/// board has drawn. The board's work happens under the cover, so the entrance hides it instead of adding to it. A chart
/// that is not drawn, or is drawn still, has no flight: the cover closes at once. The times are fixed here and the page
/// draws each stage with CSS. It holds no SDK types, so the browser-free tests in WebClient.Tests run it (BattleEntryTests).
/// </summary>
public sealed class BattleEntry
{
    /// <summary>How long the camera flies before the cover starts to close. The flight lasts this and <see cref="CloseTime"/>.</summary>
    public static readonly TimeSpan FlyLead = TimeSpan.FromSeconds(0.3);

    /// <summary>How long the cover takes to close. app.css's <c>.ll-cover</c> animations last as long.</summary>
    public static readonly TimeSpan CloseTime = TimeSpan.FromSeconds(0.6);

    /// <summary>The longest the closed cover waits for the board's first frame, so a slow device never stays on it.</summary>
    public static readonly TimeSpan BoardWait = TimeSpan.FromSeconds(1.5);

    /// <summary>How long the cover takes to open.</summary>
    public static readonly TimeSpan OpenTime = TimeSpan.FromSeconds(0.45);

    public EntryStage Stage { get; private set; } = EntryStage.None;

    /// <summary>Whether a battle's entrance plays at all. <c>?transition=0</c> turns it off, which the browser tests use.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>
    /// Whether the home screen keeps the screen while the battle is attached: during the flight and while the cover
    /// closes. The battle screen opens once the cover has closed.
    /// </summary>
    public bool HoldsHome => Stage is EntryStage.FlyIn or EntryStage.Closing;

    /// <summary>When the stage ends by itself.</summary>
    DateTime? _endsAt;

    /// <summary>
    /// A battle that ended a search has attached. <paramref name="fly"/> is whether the chart is drawn in motion, so
    /// its camera can fly in. Without it the cover closes at once.
    /// </summary>
    public void Start(bool fly, DateTime now)
    {
        if (!Enabled)
            return;
        if (fly)
            Enter(EntryStage.FlyIn, now + FlyLead);
        else
            Enter(EntryStage.Closing, now + CloseTime);
    }

    /// <summary>The battle's board has drawn its first frame: the closed cover opens on it.</summary>
    public void OnBoardDrawn(DateTime now)
    {
        if (Stage == EntryStage.Covered)
            Enter(EntryStage.Opening, now + OpenTime);
    }

    /// <summary>The battle left the session, or the session ended: the entrance has nothing left to show.</summary>
    public void Stop() => Enter(EntryStage.None, null);

    /// <summary>Move on from a stage whose time is up. Returns whether the stage changed.</summary>
    public bool Tick(DateTime now)
    {
        if (_endsAt is not DateTime endsAt || now < endsAt)
            return false;
        switch (Stage)
        {
            case EntryStage.FlyIn:   Enter(EntryStage.Closing, endsAt + CloseTime);  break;
            case EntryStage.Closing: Enter(EntryStage.Covered, endsAt + BoardWait);  break;
            case EntryStage.Covered: Enter(EntryStage.Opening, now + OpenTime);      break;
            default:                 Enter(EntryStage.None, null);                    break;
        }
        return true;
    }

    void Enter(EntryStage stage, DateTime? endsAt)
    {
        Stage   = stage;
        _endsAt = endsAt;
    }
}
