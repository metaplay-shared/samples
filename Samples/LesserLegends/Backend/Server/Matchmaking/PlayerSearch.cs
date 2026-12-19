using Game.Logic;
using Metaplay.Core;

namespace Game.Server.Matchmaking
{
    /// <summary>What the player actor does with a request for a battle (<see cref="PlayerSearch.DecideEnter"/>).</summary>
    public enum EnterDecision
    {
        /// <summary>The account still has a seat in a running battle: put the player back in it.</summary>
        ReturnToBattle,
        /// <summary>A search is running, and its answer is not overdue: say that the player is searching.</summary>
        AlreadySearching,
        /// <summary>A co-op search is running, and the queue's answer to it is overdue: end it, and decide the request again.</summary>
        EndOverdueSearch,
        /// <summary>The selected hero has no valid deck: refuse.</summary>
        InvalidDeck,
        /// <summary>Solo play was asked for, and the player has no second hero with a valid deck: refuse.</summary>
        NoSecondHero,
        /// <summary>Mint a solo battle at once.</summary>
        StartSolo,
        /// <summary>Put the player in the co-op queue.</summary>
        Enqueue,
    }

    /// <summary>What an answer from the co-op queue does to the player's search (<see cref="PlayerSearch.OnAnswer"/>).</summary>
    public enum SearchAnswer
    {
        /// <summary>The answer is to a search that has already ended, and brings no battle: nothing changes.</summary>
        Stale,
        /// <summary>
        /// A late answer brought a battle to a player who already has one. The player keeps the battle it has and declines
        /// this one, which gives the player's seat to the sidekick at once.
        /// </summary>
        Declined,
        /// <summary>The running co-op search ended without a battle.</summary>
        NoBattle,
        /// <summary>The player takes the answer's battle: the running co-op search ended with it, or a late answer brought it to a player who has no battle.</summary>
        Battle,
        /// <summary>
        /// A late answer brought a battle to a player who has no battle but runs a newer co-op search. The player takes the
        /// battle, the newer search has ended, and its ticket is to be taken out of the queue.
        /// </summary>
        LateBattleEndsSearch,
    }

    /// <summary>
    /// The player's search for a battle, as the player actor holds it, and the decisions taken on it. The current time is
    /// passed in, so the unit tests run it without an actor (PlayerSearchTests).
    /// <para>
    /// A co-op search is named by the time its ticket arrived in the queue (<see cref="QueuedAt"/>), and the queue's
    /// answer carries that time, so an answer to a search that has ended is told apart from the answer to the one that
    /// runs. A co-op search whose answer has not come by <see cref="AnswerDueAt"/> is overdue: the queue lost the ticket,
    /// as when it restarts, or could not form the battle in time.
    /// </para>
    /// </summary>
    public sealed class PlayerSearch
    {
        /// <summary>True from the moment the player asks for a battle until the search ends.</summary>
        public bool IsSearching { get; private set; }

        /// <summary>When the running co-op search's ticket arrived in the queue, or <see cref="MetaTime.Epoch"/> when no co-op search runs.</summary>
        public MetaTime QueuedAt { get; private set; } = MetaTime.Epoch;

        /// <summary>When the co-op queue forms the battle with the sidekick, or <see cref="MetaTime.Epoch"/> when no co-op search runs.</summary>
        public MetaTime EndsAt { get; private set; } = MetaTime.Epoch;

        /// <summary>When the running co-op search's answer is overdue.</summary>
        public MetaTime AnswerDueAt { get; private set; } = MetaTime.Epoch;

        /// <summary>The island the running co-op search asks for, or null for any.</summary>
        public IslandId Island { get; private set; }

        /// <summary>Whether the running co-op search's ticket has been asked out of the queue because the client's connection closed (<see cref="OnClientLost"/>).</summary>
        bool _leftOnClientLoss;

        /// <summary>Whether a co-op search runs: the player waits in the queue, or for the battle it forms.</summary>
        public bool IsQueued => QueuedAt != MetaTime.Epoch;

        /// <summary>Whether the running co-op search's answer is overdue at <paramref name="now"/>.</summary>
        public bool IsOverdue(MetaTime now) => IsQueued && now >= AnswerDueAt;

        /// <summary>
        /// Decide what a request for a battle does, from what the account holds now. <paramref name="secondHeroValid"/> is
        /// read only for solo play: whether the player's other hero exists and has a valid deck.
        /// </summary>
        public EnterDecision DecideEnter(MetaTime now, bool stillSeated, bool deckValid, bool solo, bool secondHeroValid)
        {
            if (stillSeated)
                return EnterDecision.ReturnToBattle;
            if (IsSearching)
                return IsOverdue(now) ? EnterDecision.EndOverdueSearch : EnterDecision.AlreadySearching;
            if (!deckValid)
                return EnterDecision.InvalidDeck;
            if (solo)
                return secondHeroValid ? EnterDecision.StartSolo : EnterDecision.NoSecondHero;
            return EnterDecision.Enqueue;
        }

        /// <summary>A solo battle is being minted. It ends with <see cref="End"/> once the mint is done.</summary>
        public void BeginSolo()
        {
            IsSearching = true;
        }

        /// <summary>The player's ticket was sent to the queue at <paramref name="queuedAt"/>.</summary>
        public void BeginQueued(MetaTime queuedAt, MetaTime endsAt, MetaDuration answerMargin, IslandId island)
        {
            IsSearching = true;
            QueuedAt    = queuedAt;
            EndsAt      = endsAt;
            AnswerDueAt = endsAt + answerMargin;
            Island      = island;
            _leftOnClientLoss = false;
        }

        /// <summary>The running search, if any, has ended.</summary>
        public void End()
        {
            IsSearching = false;
            QueuedAt    = MetaTime.Epoch;
            EndsAt      = MetaTime.Epoch;
            AnswerDueAt = MetaTime.Epoch;
            Island      = null;
            _leftOnClientLoss = false;
        }

        /// <summary>
        /// The player's client connection closed, or the session ended. Returns true when the running co-op search's ticket
        /// is to be taken out of the queue: the SDK keeps a session for a while after its connection closes, so the client
        /// may resume it, and the queue would pair a player who is not there with a partner who then waits for them.
        /// True once for each search. The queue's answer to the cancel ends the search, and a battle the queue formed before
        /// the cancel reached it is the answer instead.
        /// </summary>
        public bool OnClientLost()
        {
            if (!IsQueued || _leftOnClientLoss)
                return false;
            _leftOnClientLoss = true;
            return true;
        }

        /// <summary>
        /// The queue answered the co-op search whose ticket arrived at <paramref name="queuedAt"/>, with a battle or
        /// without one. <paramref name="inBattle"/> is whether the account already has a battle. The answer to the
        /// running search ends it. A late answer, to a search that has already ended, is taken only when it brings a
        /// battle and the account has none: the battle holds the player's seat, and would otherwise wait for a player who
        /// never comes. A late battle also ends a newer co-op search, so the player never has a second battle formed. A late
        /// battle for an account that has one is declined, for the same reason.
        /// </summary>
        public SearchAnswer OnAnswer(MetaTime queuedAt, bool hasBattle, bool inBattle)
        {
            if (IsQueued && queuedAt == QueuedAt)
            {
                End();
                return hasBattle ? SearchAnswer.Battle : SearchAnswer.NoBattle;
            }
            if (!hasBattle)
                return SearchAnswer.Stale;
            if (inBattle)
                return SearchAnswer.Declined;
            if (!IsQueued)
                return SearchAnswer.Battle;
            End();
            return SearchAnswer.LateBattleEndsSearch;
        }
    }
}
