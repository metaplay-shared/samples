using Game.Logic;
using Game.Server.Matchmaking;
using Metaplay.Core;
using NUnit.Framework;

namespace Game.Server.Tests
{
    /// <summary>
    /// The player's side of a search for a battle: what a request for a battle does, when a co-op search's answer is
    /// overdue, and what the queue's answers do, the late ones included.
    /// </summary>
    [TestFixture]
    public class PlayerSearchTests
    {
        static readonly MetaTime     Start    = MetaTime.FromMillisecondsSinceEpoch(1_800_000_000_000);
        static readonly MetaDuration FillWait = MetaDuration.FromSeconds(20);
        static readonly MetaDuration Margin   = MetaDuration.FromSeconds(45);

        static PlayerSearch Queued(MetaTime at)
        {
            PlayerSearch search = new PlayerSearch();
            search.BeginQueued(at, at + FillWait, Margin, IslandId.FromString("Isle"));
            return search;
        }

        static EnterDecision Decide(PlayerSearch search, MetaTime now, bool stillSeated = false, bool deckValid = true, bool solo = false, bool secondHeroValid = true)
            => search.DecideEnter(now, stillSeated, deckValid, solo, secondHeroValid);

        [Test]
        public void ARequest_IsDecidedInOrder()
        {
            PlayerSearch idle = new PlayerSearch();
            Assert.That(Decide(idle, Start, stillSeated: true),                       Is.EqualTo(EnterDecision.ReturnToBattle));
            Assert.That(Decide(Queued(Start), Start, stillSeated: true),              Is.EqualTo(EnterDecision.ReturnToBattle), "a seat wins over a search");
            Assert.That(Decide(Queued(Start), Start, deckValid: false),               Is.EqualTo(EnterDecision.AlreadySearching), "a running search is not refused");
            Assert.That(Decide(idle, Start, deckValid: false, solo: true),            Is.EqualTo(EnterDecision.InvalidDeck));
            Assert.That(Decide(idle, Start, solo: true, secondHeroValid: false),      Is.EqualTo(EnterDecision.NoSecondHero));
            Assert.That(Decide(idle, Start, solo: false, secondHeroValid: false),     Is.EqualTo(EnterDecision.Enqueue), "co-op needs no second hero");
            Assert.That(Decide(idle, Start, solo: true),                              Is.EqualTo(EnterDecision.StartSolo));
        }

        [Test]
        public void ASoloSearch_IsAlreadySearching_AndNeverOverdue()
        {
            PlayerSearch search = new PlayerSearch();
            search.BeginSolo();

            Assert.That(search.IsQueued, Is.False, "a solo search shows no wait on the Sea Chart");
            Assert.That(Decide(search, Start + MetaDuration.FromHours(1)), Is.EqualTo(EnterDecision.AlreadySearching));
            Assert.That(search.IsOverdue(Start + MetaDuration.FromHours(1)), Is.False);
        }

        [Test]
        public void ACoopSearch_IsOverdue_AtTheFillWaitPlusTheMargin()
        {
            PlayerSearch search = Queued(Start);
            MetaTime     dueAt  = Start + FillWait + Margin;

            Assert.That(search.AnswerDueAt, Is.EqualTo(dueAt));
            Assert.That(search.IsOverdue(dueAt - MetaDuration.FromMilliseconds(1)), Is.False);
            Assert.That(Decide(search, dueAt - MetaDuration.FromMilliseconds(1)),   Is.EqualTo(EnterDecision.AlreadySearching));
            Assert.That(search.IsOverdue(dueAt), Is.True);
            Assert.That(Decide(search, dueAt),   Is.EqualTo(EnterDecision.EndOverdueSearch));
        }

        [Test]
        public void EndingASearch_FreesThePlayerToSearchAgain()
        {
            PlayerSearch search = Queued(Start);
            search.End();

            Assert.That(search.IsSearching, Is.False);
            Assert.That(search.IsQueued,    Is.False);
            Assert.That(search.Island,      Is.Null);
            Assert.That(Decide(search, Start + FillWait + Margin), Is.EqualTo(EnterDecision.Enqueue));
        }

        [Test]
        public void ALostClient_LeavesTheQueue_OnceForEachCoopSearch()
        {
            PlayerSearch search = Queued(Start);
            Assert.That(search.OnClientLost(), Is.True, "the ticket of a queued player whose connection closed is taken out");
            Assert.That(search.OnClientLost(), Is.False, "the session's end after the closed connection asks no second time");
            Assert.That(search.IsSearching, Is.True, "the queue's answer to the cancel ends the search");

            search.End();
            Assert.That(search.OnClientLost(), Is.False, "no search runs");
            search.BeginQueued(Start + MetaDuration.FromMinutes(2), Start + MetaDuration.FromMinutes(2) + FillWait, Margin, null);
            Assert.That(search.OnClientLost(), Is.True, "a new search, after the client came back, leaves the queue again");

            PlayerSearch solo = new PlayerSearch();
            solo.BeginSolo();
            Assert.That(solo.OnClientLost(), Is.False, "a solo search has no ticket");
            Assert.That(new PlayerSearch().OnClientLost(), Is.False);
        }

        [Test]
        public void TheAnswerToTheRunningSearch_EndsIt()
        {
            PlayerSearch withBattle = Queued(Start);
            Assert.That(withBattle.OnAnswer(Start, hasBattle: true, inBattle: false), Is.EqualTo(SearchAnswer.Battle));
            Assert.That(withBattle.IsSearching, Is.False);

            PlayerSearch without = Queued(Start);
            Assert.That(without.OnAnswer(Start, hasBattle: false, inBattle: false), Is.EqualTo(SearchAnswer.NoBattle));
            Assert.That(without.IsSearching, Is.False);
        }

        [Test]
        public void ALateAnswerWithoutABattle_ChangesNothing()
        {
            // The answer to a search ended as overdue, arriving while the player searches again.
            PlayerSearch search = Queued(Start + MetaDuration.FromMinutes(2));

            Assert.That(search.OnAnswer(Start, hasBattle: false, inBattle: false), Is.EqualTo(SearchAnswer.Stale));
            Assert.That(search.IsSearching, Is.True, "the newer search runs on");
            Assert.That(new PlayerSearch().OnAnswer(Start, hasBattle: false, inBattle: false), Is.EqualTo(SearchAnswer.Stale));
        }

        [Test]
        public void ALateBattle_SeatsAPlayerWhoHasNone()
        {
            // The player is not left out of the battle that holds their seat, and their partner is not left waiting.
            PlayerSearch search = Queued(Start);
            search.End();

            Assert.That(search.OnAnswer(Start, hasBattle: true, inBattle: false), Is.EqualTo(SearchAnswer.Battle));
            Assert.That(search.IsSearching, Is.False);
        }

        [Test]
        public void ALateBattle_EndsANewerSearch_SoNoSecondBattleIsFormed()
        {
            MetaTime     newer  = Start + MetaDuration.FromMinutes(2);
            PlayerSearch search = Queued(newer);

            Assert.That(search.OnAnswer(Start, hasBattle: true, inBattle: false), Is.EqualTo(SearchAnswer.LateBattleEndsSearch));
            Assert.That(search.IsSearching, Is.False);
            // The newer search's ticket is cancelled. Should the queue have formed a battle for it first, that answer finds
            // the player seated, and the player declines that battle.
            Assert.That(search.OnAnswer(newer, hasBattle: true, inBattle: true), Is.EqualTo(SearchAnswer.Declined));
            Assert.That(search.OnAnswer(newer, hasBattle: false, inBattle: true), Is.EqualTo(SearchAnswer.Stale));
        }

        [Test]
        public void ALateBattle_IsDeclined_ByAPlayerWhoHasABattle()
        {
            PlayerSearch search = new PlayerSearch();

            Assert.That(search.OnAnswer(Start, hasBattle: true, inBattle: true), Is.EqualTo(SearchAnswer.Declined));
        }
    }
}
