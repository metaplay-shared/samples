using Game.Logic;
using Game.Server.Battle;
using Game.Server.Matchmaking;
using Game.Server.SeaChart;
using Metaplay.Cloud.Application;
using Metaplay.Cloud.Entity;
using Metaplay.Cloud.RuntimeOptions;
using Metaplay.Core;
using Metaplay.Core.Client;
using Metaplay.Server;
using Metaplay.Server.MultiplayerEntity.InternalMessages;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace Game.Server.Player
{
    [EntityConfig]
    public class PlayerConfig : PlayerConfigBase
    {
        public override Type EntityActorType => typeof(PlayerActor);
    }

    /// <summary>
    /// Server-side entity actor representing a single player. Owns the authoritative <see cref="PlayerModel"/>,
    /// takes the player in and out of the co-op queue, keeps the pointer to the battle the player is seated
    /// in, records a battle's result when the battle offers it, and reports the player's ship to the Sea Chart.
    /// </summary>
    public sealed class PlayerActor : PlayerActorBase<PlayerModel>, IPlayerModelServerListener
    {
        /// <summary>The player's search for a battle: from the moment the player asks for one until it ends.</summary>
        readonly PlayerSearch _search = new PlayerSearch();

        /// <summary>
        /// The SharedGameConfig that contains any A/B tests that affect this user player.
        /// This is the same instance as <c>Model.GameConfig</c>.
        /// This is only available after PostLoad has been invoked, or rather in most methods outside Initialize, InitializePersisted, PostLoad, and the constructor!
        /// </summary>
        private SharedGameConfig SharedGameConfig => (SharedGameConfig)SpecializedGameConfig.SharedConfig;

        protected override string RandomNewPlayerName()
        {
            return GuestNames.Random(new Random());
        }

        protected override void OnSwitchedToModel(PlayerModel model)
        {
            model.ServerListener = this;
        }

        #region Battle pointer

        /// <summary>
        /// On login, put the player back in the battle they are seated in, if it still exists and the player has
        /// not left it for good. The client is never told to go and find a battle: the association makes the
        /// battle part of its session. Every session also holds the Sea Chart.
        /// </summary>
        protected override async Task OnClientSessionHandshakeAsync(PlayerSessionParams sessionParams)
        {
            await base.OnClientSessionHandshakeAsync(sessionParams);
            if (await StillSeatedAsync())
                AddEntityAssociation(new AssociatedEntityRefBase.Default(ClientSlotGame.Battle, _entityId, Model.CurrentBattle), removeOnSessionEnd: true);

            // The session start that follows a refusal by the chart goes on without it. Asking the chart again would
            // be refused again, and the session start gives up after a few refusals.
            if (_seaChartRefused)
                _seaChartRefused = false;
            else
                AddEntityAssociation(new AssociatedEntityRefBase.Default(ClientSlotGame.SeaChart, _entityId, SeaChartActor.EntityId), removeOnSessionEnd: true);
        }

        /// <summary>
        /// The player is online now, and the session subscribes to the chart next: put the ship on the chart. The
        /// report is sent here rather than in the handshake, because a handshake can still be refused.
        /// </summary>
        protected override async Task OnSessionStartAsync(PlayerSessionParams sessionParams, bool isFirstLogin)
        {
            await base.OnSessionStartAsync(sessionParams, isFirstLogin);
            _reportedShip = null;
            _hasShip      = true;
            ReportShip();
        }

        /// <summary>
        /// Ask the battle the account points at whether the player still has a seat in it. If the battle is gone,
        /// was never set up, or says the player left for good, the pointer is cleared and the account is free.
        /// </summary>
        async Task<bool> StillSeatedAsync()
        {
            if (!Model.IsInBattle)
                return false;

            EntityId battleId = Model.CurrentBattle;
            bool     seated;
            try
            {
                InternalBattleProbeResponse response = await EntityAskAsync(battleId, new InternalBattleProbeRequest(_entityId));
                seated = response.IsParticipant;
                if (!seated)
                    _log.Info("Battle {BattleId} no longer has a seat for the player; clearing the pointer", battleId);
            }
            catch (InternalEntityAskNotSetUpRefusal)
            {
                _log.Info("Battle {BattleId} is over; clearing the pointer", battleId);
                seated = false;
            }
            catch (Exception ex)
            {
                // A battle is ephemeral. If its host is gone, so is the battle.
                _log.Info("Battle {BattleId} did not answer ({Error}); treating it as gone", battleId, ex.GetType().Name);
                seated = false;
            }

            // The battle may have offered its result while the probe was out, which clears the pointer already.
            if (!seated && Model.CurrentBattle == battleId)
            {
                LeaveBattle();
            }
            return seated && Model.CurrentBattle == battleId;
        }

        protected override Task<bool> OnAssociatedEntityRefusalAsync(AssociatedEntityRefBase association, InternalEntitySubscribeRefusedBase refusal)
        {
            if (association.GetClientSlot() == ClientSlotGame.SeaChart)
            {
                // The chart is only a view of the world. The session start is tried again, without the chart.
                _log.Warning("The Sea Chart refused the association ({Refusal}); the session goes on without it", refusal.GetType().Name);
                _seaChartRefused = true;
                return Task.FromResult(true);
            }
            if (association.GetClientSlot() == ClientSlotGame.Battle)
            {
                _log.Warning("Battle {BattleId} refused the association ({Refusal}); clearing the pointer", association.AssociatedEntity, refusal.GetType().Name);
                LeaveBattle();
                return Task.FromResult(true);
            }
            return base.OnAssociatedEntityRefusalAsync(association, refusal);
        }

        /// <summary>The player is in no battle any more: clear the pointer and tell the Sea Chart.</summary>
        void LeaveBattle()
        {
            Model.CurrentBattle = EntityId.None;
            ReportShip();
        }

        void SeatAt(EntityId battleId)
        {
            Model.CurrentBattle = battleId;
            AddEntityAssociation(new AssociatedEntityRefBase.Default(ClientSlotGame.Battle, _entityId, battleId), removeOnSessionEnd: true);
            ReportShip();
        }

        /// <summary>
        /// A finished battle offering its result. The account records it once, however many times it is
        /// offered, and the reply is what tells the battle it can stop offering.
        /// </summary>
        [EntityAskHandler]
        async Task<InternalBattleRecordResultResponse> HandleInternalBattleRecordResultRequest(InternalBattleRecordResultRequest request)
        {
            EnqueueServerAction(new PlayerApplyBattleResult(request.BattleId, request.Hero, request.Result, request.PartnerName, request.WithSidekick, request.TestDrive, request.OtherHeroes));
            if (Model.CurrentBattle == request.BattleId)
            {
                LeaveBattle();
            }
            await PersistStateIntermediate();
            _log.Info("Recorded battle {BattleId}: {Outcome}, score {Score}, {Renown} Renown, {Gold} gold", request.BattleId, request.Result.Outcome, request.Result.FinalScore, request.Result.Renown, request.Result.Gold);
            return new InternalBattleRecordResultResponse();
        }

        #endregion

        #region Matchmaking

        /// <summary>
        /// The seat this player would take now with a hero: the hero's deck and equipped Deeds as they stand, asking for
        /// <paramref name="asked"/>, the island the request names, as the hero's level allows
        /// (<see cref="PlayerModel.IslandToAskFor"/>). The test drive applies only to the selected hero.
        /// </summary>
        BattleSeat BuildSeat(HeroId hero, IslandId asked)
        {
            CardId testDrive = hero == Model.SelectedHero ? Model.TestDrive : null;
            List<CardId> deck = Model.ResolveDeck(hero, testDrive);
            int level = Model.LevelOf(hero);
            IslandId island = Model.IslandToAskFor(hero, asked);
            return new BattleSeat
            {
                PlayerId   = _entityId,
                Name       = Model.PlayerName,
                Kind       = SeatKind.Human,
                Hero       = hero,
                Level      = level,
                Deck       = deck,
                Deeds      = Model.ResolveDeeds(hero),
                IslandVote = island,
                TestDrive  = testDrive != null && deck.Contains(testDrive) ? testDrive : null,
            };
        }

        [MessageHandler]
        void HandleBattleDismissRequest(BattleDismissRequest _)
        {
            RemoveEntityAssociation(ClientSlotGame.Battle);
        }

        bool HasValidDeck(BattleSeat seat) => seat.Hero != null && seat.Deck.Count == SharedGameConfig.Global.DeckSize;

        [MessageHandler]
        async Task HandleMatchmakingEnterRequest(MatchmakingEnterRequest request)
        {
            bool stillSeated = await StillSeatedAsync();
            HeroId hero = Model.SelectedHero;
            BattleSeat seat = hero != null ? BuildSeat(hero, request.Island) : null;
            // Solo play needs no queue: the player plays both heroes. The second seat is the player's other hero, with that
            // hero's own deck and level.
            BattleSeat second = request.Solo && hero != null ? BuildSeat(SharedGameConfig.PartnerHeroFor(hero), request.Island) : null;
            bool deckValid   = seat != null && HasValidDeck(seat);
            bool secondValid = second != null && second.Hero != hero && HasValidDeck(second);

            EnterDecision decision = _search.DecideEnter(MetaTime.Now, stillSeated, deckValid, request.Solo, secondValid);
            if (decision == EnterDecision.EndOverdueSearch)
            {
                // The overdue timer has not ended the search yet. It ends now, and the request is decided afresh.
                DropOverdueSearch();
                decision = _search.DecideEnter(MetaTime.Now, stillSeated, deckValid, request.Solo, secondValid);
            }
            switch (decision)
            {
                case EnterDecision.ReturnToBattle:
                    _log.Info("Returning the player to battle {BattleId}", Model.CurrentBattle);
                    SeatAt(Model.CurrentBattle);
                    SendToClient(new MatchmakingStatusUpdate(MatchmakingState.Found, MetaDuration.Zero));
                    break;

                case EnterDecision.AlreadySearching:
                    SendToClient(new MatchmakingStatusUpdate(MatchmakingState.Searching, MetaDuration.Zero));
                    break;

                case EnterDecision.InvalidDeck:
                case EnterDecision.NoSecondHero:
                    _log.Warning("Not looking for a battle: {Reason}", decision);
                    SendToClient(new MatchmakingStatusUpdate(MatchmakingState.Failed, MetaDuration.Zero));
                    break;

                case EnterDecision.StartSolo:
                {
                    // A solo battle is minted at once, so the ship goes from the port straight to the battle.
                    _search.BeginSolo();
                    List<BattleSeat> seats = new List<BattleSeat> { seat, second };
                    EntityId battleId = await BattleMinting.MintAsync((id, setup) => EntityAskAsync(id, setup, BattleMinting.AskTimeout), new BattleSetupParams(seats), _log);
                    _search.End();
                    await OnSearchEndedAsync(battleId, cancelled: false);
                    break;
                }

                case EnterDecision.Enqueue:
                {
                    MatchmakingOptions options = RuntimeOptionsRegistry.Instance.GetCurrent<MatchmakingOptions>();
                    MatchmakingTicket ticket = new MatchmakingTicket(seat, MetaTime.Now, MatchQueue.LaneOf(request.Lane, options.AllowLanes && RuntimeOptionsRegistry.Instance.GetCurrent<EnvironmentOptions>().EnableDevelopmentFeatures));
                    _search.BeginQueued(ticket.ArrivedAt, MatchmakerActor.WaitEndsAt(ticket), MetaDuration.FromTimeSpan(options.AnswerMargin), seat.IslandVote);
                    ArmOverdueTimer();
                    CastMessage(MatchmakerActor.EntityId, new InternalMatchmakerEnqueue(ticket));
                    SendToClient(new MatchmakingStatusUpdate(MatchmakingState.Searching, MetaDuration.FromTimeSpan(options.FillWait)));
                    ReportShip();
                    break;
                }
            }
        }

        /// <summary>End the running co-op search when its answer is overdue, unless it has ended by then.</summary>
        void ArmOverdueTimer()
        {
            MetaTime queuedAt = _search.QueuedAt;
            ScheduleExecuteOnActorContext(_search.AnswerDueAt, () =>
            {
                if (_search.QueuedAt != queuedAt)
                    return;
                // The debug time offset may have moved since the timer was armed.
                if (_search.IsOverdue(MetaTime.Now))
                    EndOverdueSearch();
                else
                    ArmOverdueTimer();
            });
        }

        /// <summary>The overdue timer: the search ends as failed (<see cref="DropOverdueSearch"/>).</summary>
        void EndOverdueSearch()
        {
            DropOverdueSearch();
            SendToClient(new MatchmakingStatusUpdate(MatchmakingState.Failed, MetaDuration.Zero));
        }

        /// <summary>
        /// The queue has not answered the running co-op search in time: it lost the ticket, or could not form the battle.
        /// The search ends, and the ticket is taken out of the queue in case the queue still holds it. A battle that the
        /// queue still forms for it is taken as a late answer (<see cref="PlayerSearch.OnAnswer"/>).
        /// </summary>
        void DropOverdueSearch()
        {
            _log.Warning("The co-op queue did not answer the search by {AnswerDueAt}; ending it", _search.AnswerDueAt);
            _search.End();
            CancelTicket();
            ReportShip();
        }

        /// <summary>Ask the queue to take the player's ticket out. The queue answers only if it still held the ticket.</summary>
        void CancelTicket() => CastMessage(MatchmakerActor.EntityId, new InternalMatchmakerCancel(_entityId));

        [MessageHandler]
        void HandleMatchmakingCancelRequest(MatchmakingCancelRequest _)
        {
            // The queue decides whether the cancel was in time; its answer ends the search either way.
            if (IsSearchingElseAnswer())
                CancelTicket();
        }

        [MessageHandler]
        void HandleMatchmakingStartNowRequest(MatchmakingStartNowRequest _)
        {
            // The queue forms the battle with the sidekick if the ticket still waits, and answers with the battle either way.
            if (IsSearchingElseAnswer())
                CastMessage(MatchmakerActor.EntityId, new InternalMatchmakerStartNow(_entityId));
        }

        /// <summary>
        /// Whether a co-op search is running. When none is, a request about it has nothing to act on, and the client gets
        /// an answer anyway, so a client that thinks it is searching can stop.
        /// </summary>
        bool IsSearchingElseAnswer()
        {
            if (_search.IsSearching)
                return true;
            SendToClient(new MatchmakingStatusUpdate(Model.IsInBattle ? MatchmakingState.Found : MatchmakingState.Idle, MetaDuration.Zero));
            return false;
        }

        [MessageHandler]
        Task HandleInternalMatchmakerSearchEnded(InternalMatchmakerSearchEnded message)
        {
            switch (_search.OnAnswer(message.QueuedAt, message.BattleId.IsValid, Model.IsInBattle))
            {
                case SearchAnswer.Stale:
                    _log.Info("Ignoring the queue's late answer to the search queued at {QueuedAt} (battle {BattleId})", message.QueuedAt, message.BattleId);
                    return Task.CompletedTask;

                case SearchAnswer.Declined:
                    if (message.BattleId != Model.CurrentBattle)
                        DeclineBattle(message.BattleId);
                    return Task.CompletedTask;

                case SearchAnswer.LateBattleEndsSearch:
                    _log.Info("A late answer brought battle {BattleId}; ending the newer search", message.BattleId);
                    CancelTicket();
                    break;
            }
            return OnSearchEndedAsync(message.BattleId, message.Cancelled);
        }

        async Task OnSearchEndedAsync(EntityId battleId, bool cancelled)
        {
            if (!battleId.IsValid)
            {
                SendToClient(new MatchmakingStatusUpdate(cancelled ? MatchmakingState.Idle : MatchmakingState.Failed, MetaDuration.Zero));
                ReportShip();
                return;
            }
            if (Model.IsInBattle && Model.CurrentBattle != battleId)
            {
                DeclineBattle(battleId);
                ReportShip();
                return;
            }

            SeatAt(battleId);
            await PersistStateIntermediate();
            SendToClient(new MatchmakingStatusUpdate(MatchmakingState.Found, MetaDuration.Zero));
            _log.Info("Seated at battle {BattleId}", battleId);
        }

        /// <summary>
        /// Turn down a battle the queue formed for this player while the player has another one: the player keeps the first,
        /// and the sidekick takes the seat in this one at once (<see cref="InternalBattleDeclined"/>).
        /// </summary>
        void DeclineBattle(EntityId battleId)
        {
            _log.Warning("Seated at {BattleId} while already at {Existing}; keeping the first, and declining the other", battleId, Model.CurrentBattle);
            CastMessage(battleId, new InternalBattleDeclined(_entityId));
        }

        protected override void OnOwnerSessionEnded(EntitySubscriber subscriber, bool wasKicked)
        {
            // The ship leaves the chart with the session. The actions the session left pending run after this, while
            // the player is still marked online, and must not put the ship back.
            _hasShip = false;
            base.OnOwnerSessionEnded(subscriber, wasKicked);
        }

        /// <summary>
        /// A player whose client connection closes while queued leaves the queue at once, as does one whose session ends
        /// (<see cref="PlayerSearch.OnClientLost"/>). A client that resumes the session finds the search ended. The SDK
        /// runs this on a session's end too, after <see cref="OnOwnerSessionEnded"/>.
        /// </summary>
        protected override void OnClientConnectivityStatusChanged()
        {
            base.OnClientConnectivityStatusChanged();
            if (Model.IsClientConnected || !_search.OnClientLost())
                return;
            _log.Info("The client's connection closed during the co-op search; leaving the queue");
            CancelTicket();
        }

        #endregion

        #region Sea Chart

        /// <summary>The selected hero or its level changed.</summary>
        void IPlayerModelServerListener.OnShipChanged() => ReportShip();

        /// <summary>The ship last sent to the Sea Chart in this session, or null before the first report.</summary>
        ChartShip _reportedShip;

        /// <summary>Whether the player has a ship on the chart: from the session's start until it ends.</summary>
        bool _hasShip;

        /// <summary>The chart refused the session being started. Its next try goes on without the chart.</summary>
        bool _seaChartRefused;

        /// <summary>
        /// Tell the Sea Chart what the player's ship shows now, if that changed since the last report. Called wherever
        /// it may change. Only a player in a session has a ship, so an account offline, such as one recording a late
        /// result, reports nothing.
        /// </summary>
        void ReportShip()
        {
            if (!_hasShip)
                return;

            // Only a search in the co-op queue has a deadline. A solo battle is minted at once and never shows one.
            ShipState state = Model.IsInBattle ? ShipState.Battle
                            : _search.IsQueued ? ShipState.Searching
                            : ShipState.Port;
            ChartShip ship = new ChartShip
            {
                PlayerId     = _entityId,
                Name         = Model.PlayerName,
                Hero         = Model.SelectedHero,
                Level        = Model.SelectedHero != null ? Model.LevelOf(Model.SelectedHero) : 0,
                State        = state,
                Battle       = Model.CurrentBattle,
                SearchEndsAt = state == ShipState.Searching ? _search.EndsAt : MetaTime.Epoch,
                SearchIsland = state == ShipState.Searching ? _search.Island : null,
                SearchWait   = state == ShipState.Searching ? _search.EndsAt - _search.QueuedAt : MetaDuration.Zero,
            };
            if (_reportedShip != null && _reportedShip.SameReport(ship))
                return;
            _reportedShip = ship;
            CastMessage(SeaChartActor.EntityId, new InternalSeaChartShipReport(ship));
        }

        #endregion
    }
}
