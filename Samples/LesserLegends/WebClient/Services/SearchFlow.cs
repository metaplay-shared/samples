namespace WebClient.Services;

/// <summary>Where the search for a battle stands on this client (<see cref="SearchFlow"/>).</summary>
public enum SearchStage
{
    /// <summary>No battle asked for. The hero, the island and the deck may change.</summary>
    Idle,
    /// <summary>Play solo was pressed. The server starts the battle without a queue, and has not answered yet.</summary>
    StartingSolo,
    /// <summary>Play was pressed for a co-op battle: waiting for the server to queue the player, then in the queue.</summary>
    Queued,
    /// <summary>Cancel was pressed, and the server has not answered the cancel yet.</summary>
    Cancelling,
    /// <summary>The server has formed the battle, which has not attached to the session yet.</summary>
    AwaitingBattle,
    /// <summary>
    /// A co-op battle has attached, and the search shows who the partner is for <see cref="SearchFlow.RevealHold"/>
    /// before the battle takes the screen.
    /// </summary>
    PartnerFound,
    /// <summary>The search was turned down, the battle could not be set up, or the server did not answer in time.</summary>
    Failed,
}

/// <summary>
/// The search for a battle, from the press of Play until the battle attaches, as one state. The press shows the search at
/// once, and each answer from the server (<c>MatchmakingStatusUpdate</c>) is read against the stage it arrives in: the
/// answer to the press does not undo a cancel pressed before it, and a formed battle keeps the search up until the
/// battle has attached. A co-op battle with a partner then holds the search up a little longer, showing the partner
/// (<see cref="SearchStage.PartnerFound"/>). A stage waiting on the server gives up after <see cref="AnswerWait"/>. It
/// holds no SDK types, so the browser-free tests in WebClient.Tests run it (SearchFlowTests).
/// </summary>
public sealed class SearchFlow
{
    /// <summary>How long a stage waits for the server, or for the battle to attach, before it gives up.</summary>
    public static readonly TimeSpan AnswerWait = TimeSpan.FromSeconds(10);

    /// <summary>How long the search shows the partner it found before the battle takes the screen.</summary>
    public static readonly TimeSpan RevealHold = TimeSpan.FromSeconds(1.5);

    public SearchStage Stage { get; private set; } = SearchStage.Idle;

    /// <summary>Whether the search is for a solo battle, which shows no search panel.</summary>
    public bool IsSolo { get; private set; }

    /// <summary>When the queue stops waiting for a partner and forms the battle with the sidekick, once the server has said.</summary>
    public DateTime? SidekickAt { get; private set; }

    /// <summary>When the stage gives up waiting on the server, or when the partner's reveal ends, or null when it waits for nothing.</summary>
    DateTime? _giveUpAt;

    /// <summary>
    /// Whether the hero, the island and the deck may change. The server builds the battle's seat from them when it
    /// starts the battle, so they hold still from the press of Play until the search has ended.
    /// </summary>
    public bool CanChangeLoadout => Stage == SearchStage.Idle;

    /// <summary>
    /// Whether the co-op search panel is up: from the press of Play until the partner has been shown, or until the search
    /// ends without a battle.
    /// </summary>
    public bool ShowsSearch => !IsSolo && Stage is SearchStage.Queued or SearchStage.Cancelling or SearchStage.AwaitingBattle or SearchStage.PartnerFound;

    /// <summary>Whether the search shows the partner it found, and keeps the attached battle off the screen meanwhile.</summary>
    public bool RevealsPartner => Stage == SearchStage.PartnerFound;

    /// <summary>Whether a solo battle is on its way: from the press of Play solo until the battle attaches.</summary>
    public bool IsStartingSolo => IsSolo && Stage is SearchStage.StartingSolo or SearchStage.AwaitingBattle;

    /// <summary>Play or Play solo was pressed. Returns whether to send the request: only a client with no search sends one.</summary>
    public bool Press(bool solo, DateTime now)
    {
        if (Stage != SearchStage.Idle)
            return false;
        IsSolo = solo;
        Enter(solo ? SearchStage.StartingSolo : SearchStage.Queued, now + AnswerWait);
        return true;
    }

    /// <summary>Cancel was pressed. Returns whether to send the cancel: only a queued search is cancelled.</summary>
    public bool Cancel(DateTime now)
    {
        if (Stage != SearchStage.Queued)
            return false;
        Enter(SearchStage.Cancelling, now + AnswerWait);
        return true;
    }

    /// <summary>
    /// Start now was pressed: the queue is asked to form the battle with the sidekick at once. Returns whether to send the
    /// request: only a queued search starts now. The search then waits for the battle, as one the queue formed does.
    /// </summary>
    public bool StartNow(DateTime now)
    {
        if (Stage != SearchStage.Queued)
            return false;
        Enter(SearchStage.AwaitingBattle, now + AnswerWait);
        return true;
    }

    /// <summary>The player has read why the search failed.</summary>
    public void AcknowledgeFailure()
    {
        if (Stage == SearchStage.Failed)
            Enter(SearchStage.Idle, null);
    }

    /// <summary>
    /// The server says the player is in the co-op queue, which holds them for at most <paramref name="waitBound"/>, or for
    /// an unknown time when it is zero. It answers so to a co-op press, and to any press while a co-op search runs.
    /// </summary>
    public void OnSearching(TimeSpan waitBound, DateTime now)
    {
        if (waitBound > TimeSpan.Zero)
            SidekickAt = now + waitBound;
        // While cancelling, this is the answer to the press, which the cancel's own answer follows. Once the battle has
        // been formed, an earlier answer arriving late changes nothing.
        if (Stage is SearchStage.Cancelling or SearchStage.AwaitingBattle or SearchStage.PartnerFound)
            return;
        // The search this client asked for, or one already running on the server, which the player may cancel.
        IsSolo = false;
        Enter(SearchStage.Queued, SidekickAt is DateTime sidekickAt ? sidekickAt + AnswerWait : null);
    }

    /// <summary>The server has formed a battle for the player. The search stays up until the battle has attached.</summary>
    public void OnFound(bool battleAttached, DateTime now)
    {
        // The battle attached first, and the partner is on show: the answer changes nothing.
        if (Stage == SearchStage.PartnerFound)
            return;
        if (battleAttached)
            Enter(SearchStage.Idle, null);
        else
            Enter(SearchStage.AwaitingBattle, now + AnswerWait);
    }

    /// <summary>The server says the search ended without a battle: the answer to a cancel.</summary>
    public void OnIdle()
    {
        if (Stage is not (SearchStage.Failed or SearchStage.PartnerFound))
            Enter(SearchStage.Idle, null);
    }

    /// <summary>The server turned the search down, or could not set the battle up.</summary>
    public void OnFailed() => Enter(SearchStage.Failed, null);

    /// <summary>
    /// A battle has attached to the session. A co-op search whose battle has a partner, a player or the sidekick, shows
    /// that partner for <see cref="RevealHold"/>. Otherwise the battle takes the screen at once, so the search has done
    /// its work. Returns whether the battle ended a search the client was showing, which the battle's entrance follows
    /// (<see cref="BattleEntry"/>).
    /// </summary>
    public bool OnBattleAttached(bool hasPartner, DateTime now)
    {
        if (Stage == SearchStage.PartnerFound)
            return false;
        bool searching = Stage is SearchStage.StartingSolo or SearchStage.Queued or SearchStage.Cancelling or SearchStage.AwaitingBattle;
        if (searching && !IsSolo && hasPartner)
            Enter(SearchStage.PartnerFound, now + RevealHold);
        else
            Enter(SearchStage.Idle, null);
        return searching;
    }

    /// <summary>The battle left the session. A partner on show has nothing left to lead to.</summary>
    public void OnBattleDetached()
    {
        if (Stage == SearchStage.PartnerFound)
            Enter(SearchStage.Idle, null);
    }

    /// <summary>A new session has started. The server ends a co-op search with the session it ran in.</summary>
    public void OnSessionStarted() => Enter(SearchStage.Idle, null);

    /// <summary>
    /// End a partner's reveal that has been shown long enough, and give up a stage that has waited too long: a cancel
    /// unanswered counts as done, and anything else as failed. Returns whether the stage changed.
    /// </summary>
    public bool Tick(DateTime now)
    {
        if (_giveUpAt is not DateTime giveUpAt || now < giveUpAt)
            return false;
        Enter(Stage is SearchStage.Cancelling or SearchStage.PartnerFound ? SearchStage.Idle : SearchStage.Failed, null);
        return true;
    }

    void Enter(SearchStage stage, DateTime? giveUpAt)
    {
        Stage     = stage;
        _giveUpAt = giveUpAt;
        if (stage is SearchStage.Idle or SearchStage.Failed)
            SidekickAt = null;
    }
}
