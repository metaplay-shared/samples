using Game.Logic;
using Metaplay.Cloud.Entity;
using Metaplay.Cloud.RuntimeOptions;
using Metaplay.Core;
using Metaplay.Core.Client;
using Metaplay.Server;
using Metaplay.Server.MultiplayerEntity.InternalMessages;
using System;
using System.Threading.Tasks;
using static System.FormattableString;

namespace Game.Server.Player
{
    [EntityConfig]
    public class PlayerConfig : PlayerConfigBase
    {
        public override Type EntityActorType => typeof(PlayerActor);
    }

    /// <summary>
    /// Server-side entity actor representing a single player. Owns the authoritative <see cref="PlayerModel"/>, the
    /// player's search for a match, and the player's association with the match they are in.
    /// </summary>
    public sealed class PlayerActor : PlayerActorBase<PlayerModel>, IPlayerModelServerListener
    {
        /// <summary>
        /// Whether the player is searching for a match: this actor has put them in the matchmaker's queue and has
        /// not taken them out or seated them since. Not persisted, because a search ends with the session.
        /// </summary>
        bool _isSearching;

        /// <summary>When the search started. The wait reported to the client counts from this time.</summary>
        MetaTime _searchStartedAt;

        /// <summary>
        /// Goes up whenever a search starts or ends, so that a timeout scheduled for an earlier search does nothing.
        /// </summary>
        int _searchNumber;

        static MatchmakingOptions MatchmakingOptions => RuntimeOptionsRegistry.Instance.GetCurrent<MatchmakingOptions>();

        /// <summary>
        /// The match this session is in, or <see cref="EntityId.None"/>. It outlasts <see cref="PlayerModel.CurrentMatch"/>:
        /// when the round ends the player forgets the match, and the session stays in it to show the result until the
        /// player leaves. The association ends with the session, so this is not persisted.
        /// </summary>
        EntityId _sessionMatch = EntityId.None;

        /// <summary>Whether the player is in a match: one whose round is running, or one this session still shows.</summary>
        bool IsInMatch => Model.CurrentMatch != EntityId.None || _sessionMatch != EntityId.None;

        public PlayerActor()
        {
        }

        protected override string RandomNewPlayerName()
        {
            return Invariant($"Guest {new Random().Next(100_000)}");
        }

        protected override void OnSwitchedToModel(PlayerModel model)
        {
            model.ServerListener = this;
        }

        /// <summary>
        /// Declares the association to the match in <see cref="PlayerModel.CurrentMatch"/>, so the client rejoins it.
        /// The association is removed when a session ends, so every handshake declares it again. A player who was only
        /// searching starts the new session in the menu. So does a player whose match has ended, because the player
        /// forgets a match when its round ends.
        /// </summary>
        protected override Task OnClientSessionHandshakeAsync(PlayerSessionParams sessionParams)
        {
            EndSearch();
            _sessionMatch = EntityId.None;
            if (Model.CurrentMatch != EntityId.None)
                AssociateMatch(Model.CurrentMatch);
            return Task.CompletedTask;
        }

        protected override void OnOwnerSessionEnded(EntitySubscriber subscriber, bool wasKicked)
        {
            base.OnOwnerSessionEnded(subscriber, wasKicked);
            EndSearch();
            _sessionMatch = EntityId.None;
        }

        /// <summary>
        /// Starts a search and tells the client the outcome. Every request gets one answer. A player in a match cannot
        /// search, and neither can one whose session still shows an ended match's result. A request from a player
        /// who is already searching, such as a double press of Play, is answered without starting a second search.
        /// </summary>
        [MessageHandler]
        void HandleMatchmakingEnterRequest(MatchmakingEnterRequest _)
        {
            if (IsInMatch)
            {
                SendToClient(new MatchmakingStatusUpdate(MatchmakingStatus.Unavailable, MetaDuration.Zero));
                return;
            }

            if (!_isSearching)
            {
                _isSearching     = true;
                _searchStartedAt = MetaTime.Now;
                _searchNumber++;
                CastMessage(MatchmakerActor.SingletonId, new MatchmakerEnqueueMessage(Model.PlayerName));

                // Nothing answers a search that the matchmaker lost in a restart, so the search ends by itself.
                int searchNumber = _searchNumber;
                ScheduleExecuteOnActorContext(MatchmakingOptions.SearchTimeout, () => OnSearchTimeout(searchNumber));
            }

            // A match forms at the latest one fill wait after the search started.
            MetaDuration startsWithin = _searchStartedAt + MatchmakingOptions.FillWaitDuration - MetaTime.Now;
            SendToClient(new MatchmakingStatusUpdate(MatchmakingStatus.Queued, startsWithin > MetaDuration.Zero ? startsWithin : MetaDuration.Zero));
        }

        /// <summary>
        /// Always answered, even if the player was not searching, so the client can close the dialog.
        /// </summary>
        [MessageHandler]
        void HandleMatchmakingCancelRequest(MatchmakingCancelRequest _)
        {
            EndSearch();
            SendToClient(new MatchmakingStatusUpdate(MatchmakingStatus.NotQueued, MetaDuration.Zero));
        }

        [MessageHandler]
        void HandleMatchmakingStartNowRequest(MatchmakingStartNowRequest _)
        {
            if (_isSearching)
                CastMessage(MatchmakerActor.SingletonId, new MatchmakerStartNowMessage());
        }

        /// <summary>
        /// Ends the search, if one is running, and takes the player out of the matchmaker's queue.
        /// </summary>
        void EndSearch()
        {
            if (!_isSearching)
                return;

            _isSearching = false;
            _searchNumber++;
            CastMessage(MatchmakerActor.SingletonId, new MatchmakerCancelMessage());
        }

        void OnSearchTimeout(int searchNumber)
        {
            if (!_isSearching || searchNumber != _searchNumber)
                return;

            _log.Info("No match came within {SearchTimeout}; ending the search", MatchmakingOptions.SearchTimeout);
            EndSearch();
            SendToClient(new MatchmakingSearchEnded());
        }

        /// <summary>
        /// Leaves the match. The cleared pointer is persisted before the association is removed, so a crash in between
        /// cannot leave the player's state pointing at a match they left. After the round has ended the pointer is
        /// already clear, and leaving only takes the session out of the match.
        /// </summary>
        [MessageHandler]
        async Task HandleMatchLeaveRequest(MatchLeaveRequest _)
        {
            if (Model.CurrentMatch != EntityId.None)
            {
                Model.CurrentMatch = EntityId.None;
                await PersistStateIntermediate();
            }

            if (_sessionMatch != EntityId.None)
            {
                _sessionMatch = EntityId.None;
                RemoveEntityAssociation(ClientSlotGame.Match);
            }
        }

        /// <summary>
        /// The round of the sending match has ended: forget the match, so a later session starts on the menu instead
        /// of asking for a match that may be gone by then. This session stays in the match and keeps the result
        /// screen until the player leaves. A message from a match the player has moved on from changes nothing.
        /// </summary>
        [MessageHandler]
        async Task HandlePlayerMatchEnded(EntityId matchId, PlayerMatchEndedMessage _)
        {
            if (Model.CurrentMatch != matchId)
                return;

            _log.Info("The round of match {MatchId} ended; forgetting the match", matchId);
            Model.CurrentMatch = EntityId.None;
            await PersistStateIntermediate();
        }

        /// <summary>
        /// The matchmaker has seated the player in a new match. The player takes the seat only if they are still
        /// searching and their client is connected. A session outlives a closed connection for a while, so a session
        /// alone does not show that a client is there. A seat that is not taken needs no answer: the CPU plays the
        /// nation of a player whose session has not joined the match.
        /// <para>
        /// This handler decides the race between a seat and a cancel, because the actor handles one message at a time.
        /// A cancel that arrived first has ended the search, so the seat is left. A cancel that arrives later finds
        /// the player in the match.
        /// </para>
        /// </summary>
        [MessageHandler]
        async Task HandlePlayerSeatOffer(PlayerSeatOfferMessage offer)
        {
            if (!_isSearching || IsInMatch || !Model.IsClientConnected)
            {
                _log.Info("Left the seat in match {MatchId} to the CPU: searching={IsSearching}, connected={IsConnected}, current match {CurrentMatch}",
                    offer.MatchId, _isSearching, Model.IsClientConnected, Model.CurrentMatch);

                // A search that cannot take its seat is over. Tell the client, so it does not keep waiting.
                if (_isSearching)
                {
                    EndSearch();
                    SendToClient(new MatchmakingSearchEnded());
                }
                return;
            }

            // The seat may be from a search the player cancelled before they pressed Play again. That Play may have
            // queued them once more, so the cancel takes them out of the queue, or changes nothing.
            EndSearch();

            // Persist the pointer before the client joins the match, so a reconnect after a crash returns to it.
            Model.CurrentMatch = offer.MatchId;
            await PersistStateIntermediate();
            AssociateMatch(offer.MatchId);
        }

        /// <summary>Puts this session in <paramref name="matchId"/>, which the client then shows.</summary>
        void AssociateMatch(EntityId matchId)
        {
            _sessionMatch = matchId;
            AddEntityAssociation(new AssociatedEntityRefBase.Default(ClientSlotGame.Match, _entityId, matchId), removeOnSessionEnd: true);
        }

        /// <summary>
        /// A match refused the session. <see cref="PlayerMatchmaking.DecideRefusalStep"/> decides the step. The
        /// refused association is removed, so the session's retry does not declare it again. The SDK persists the
        /// player after this returns true.
        /// <para>
        /// The SDK calls this only for an association declared at session start. A refusal of the association added
        /// when a seat is taken fails the session actor instead, which ends the session. That match is still in
        /// <see cref="PlayerModel.CurrentMatch"/>, so the next session declares it at its start, and its refusal
        /// arrives here.
        /// </para>
        /// </summary>
        protected override Task<bool> OnAssociatedEntityRefusalAsync(AssociatedEntityRefBase association, InternalEntitySubscribeRefusedBase refusal)
        {
            switch (PlayerMatchmaking.DecideRefusalStep(association.GetClientSlot(), association.AssociatedEntity, Model.CurrentMatch))
            {
                case AssociationRefusalStep.ForgetMatch:
                    _log.Warning("Match {MatchId} refused the session ({Refusal}); forgetting it", association.AssociatedEntity, refusal.GetType().Name);
                    Model.CurrentMatch = EntityId.None;
                    _sessionMatch      = EntityId.None;
                    RemoveEntityAssociation(ClientSlotGame.Match, informSession: false);
                    return Task.FromResult(true);

                case AssociationRefusalStep.IgnoreOldMatch:
                    _log.Info("Ignoring a refusal from match {MatchId}: the player is now in match {CurrentMatch}", association.AssociatedEntity, Model.CurrentMatch);
                    return Task.FromResult(true);

                default:
                    return base.OnAssociatedEntityRefusalAsync(association, refusal);
            }
        }
    }

    /// <summary>What the player actor does when a match refuses the player's session.</summary>
    public enum AssociationRefusalStep
    {
        /// <summary>Not a match: the SDK's default handling applies.</summary>
        NotHandled,

        /// <summary>The player's match refused: forget it, or every later login would be refused the same way.</summary>
        ForgetMatch,

        /// <summary>A match the player has already moved on from refused: there is nothing to undo.</summary>
        IgnoreOldMatch,
    }

    /// <summary>
    /// The player actor's rule for a refused match association, kept apart from the actor so that it can be tested
    /// without one (<c>Backend/Server.Tests/MatchmakingTests.cs</c>).
    /// </summary>
    public static class PlayerMatchmaking
    {
        /// <summary>
        /// What to do when <paramref name="refusedEntity"/> on <paramref name="slot"/> refused the player's session.
        /// The reason for the refusal does not matter. A refusal from any match while the player has no current match
        /// also returns <see cref="AssociationRefusalStep.ForgetMatch"/>.
        /// </summary>
        public static AssociationRefusalStep DecideRefusalStep(ClientSlot slot, EntityId refusedEntity, EntityId currentMatch)
        {
            if (slot == ClientSlotGame.Match)
            {
                bool isCurrentMatch = currentMatch == refusedEntity || currentMatch == EntityId.None;
                return isCurrentMatch ? AssociationRefusalStep.ForgetMatch : AssociationRefusalStep.IgnoreOldMatch;
            }
            return AssociationRefusalStep.NotHandled;
        }
    }
}
