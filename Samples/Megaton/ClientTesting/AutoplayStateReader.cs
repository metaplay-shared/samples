// TEST CODE. Not part of the game: see ClientTesting/README.md.

using System;
using System.Collections.Generic;
using System.Linq;
using Game.ClientCore;
using Game.Logic;

namespace Game.ClientTesting
{
    /// <summary>
    /// Test code: reads the <see cref="AutoplayState"/> of a client from the <c>ClientCore/</c> objects that decide
    /// what its screens show. Every client's <see cref="IAutoplayClient"/> uses it, so the scenarios see the same
    /// state whichever client they play.
    /// </summary>
    public static class AutoplayStateReader
    {
        /// <summary>The state of an engine client, whose connection is its <see cref="SessionLoop"/>'s.</summary>
        /// <param name="flow">Null before the client has started the SDK, which reads as a client that is connecting.</param>
        /// <param name="sessionLoop">Null before the client has created it.</param>
        public static AutoplayState ReadState(MatchmakingFlow flow, MatchPresenter presenter, SessionLoop sessionLoop)
        {
            if (flow == null)
                return new AutoplayState { Connection = AutoplayConnection.Connecting };

            AutoplayConnection connection = AutoplayConnection.Connecting;
            if (sessionLoop != null && sessionLoop.State == SessionLoopState.Connected)
                connection = AutoplayConnection.Connected;
            else if (sessionLoop != null && sessionLoop.State == SessionLoopState.Lost)
                connection = AutoplayConnection.Lost;
            // The overlay has no Reconnect for a loss that reconnecting cannot help.
            return ReadState(flow, presenter, connection, canPressReconnect: sessionLoop != null && sessionLoop.ReconnectButtonText != null);
        }

        /// <param name="presenter">Null before the client has created it, which reads as the menu with nothing to press.</param>
        /// <param name="canPressReconnect">Whether the client's connection overlay offers Reconnect.</param>
        public static AutoplayState ReadState(MatchmakingFlow flow, MatchPresenter presenter, AutoplayConnection connection, bool canPressReconnect)
        {
            AutoplayState state = new AutoplayState
            {
                Connection        = connection,
                CanPressReconnect = canPressReconnect,
                PlayerId          = flow.PlayerId?.ToString(),
            };
            if (presenter == null)
                return state;

            MatchHud   hud   = presenter.Hud;
            MatchModel match = flow.Match;
            state.Screen        = presenter.Screen;
            state.CanPressPlay  = flow.CanPressPlay;
            state.IsInQueue     = flow.IsInQueue;
            state.CanActInQueue = flow.CanActInQueue;
            state.UnansweredRequests = flow.UnansweredRequests;
            if (match == null || !presenter.ShowsMatch)
                return state;

            state.MatchId = match.EntityId.ToString();
            state.Nations = match.Nations
                .Select(nation => nation.Value.Name + (nation.Key == flow.PlayerId ? " (you)" : ""))
                .ToArray();
            if (match.Phase == MatchPhase.Active)
                state.SecondsUntilRoundEnd = hud.SecondsUntilRoundEnd;
            if (presenter.Screen == ClientScreen.RoundOver)
                state.Result = hud.Result.ToString();
            if (presenter.Screen == ClientScreen.Match)
            {
                state.ReadyWarheads = MatchModel.WarheadTypes.Where(hud.CanFire).Select(type => hud.GetTile(type).Megatons).ToArray();
                if (hud.ArmedWarhead is WarheadType armed)
                    state.ArmedWarhead = hud.GetTile(armed).Megatons;
            }

            SceneState scene = presenter.Scene;
            if (scene != null)
            {
                state.TargetableCities = scene.Cities.Where(city => city.Targetable).Select(city => city.Id).ToArray();
                state.MissilesInFlight = DescribeMissilesInFlight(scene, match, presenter.CurrentTickFractional);
            }
            return state;
        }

        /// <summary>The warhead whose arsenal tile shows <paramref name="megatons"/>.</summary>
        public static WarheadType FindWarhead(MatchHud hud, int megatons)
        {
            foreach (WarheadType type in MatchModel.WarheadTypes)
            {
                if (hud.GetTile(type).Megatons == megatons)
                    return type;
            }
            throw new ArgumentException($"no warhead of {megatons} MT");
        }

        /// <summary>
        /// The missiles of <paramref name="scene"/> that have launched and not yet landed at <paramref name="tick"/>,
        /// which a globe draws, each as its id and the name of the nation that launched it.
        /// </summary>
        static IReadOnlyList<string> DescribeMissilesInFlight(SceneState scene, MatchModel match, double tick)
        {
            List<string> inFlight = new List<string>();
            foreach (MissileView missile in scene.Missiles)
            {
                if (missile.LaunchTick > tick || missile.ImpactTick <= tick)
                    continue;
                int    seat = missile.Id >> MissileIds.SequenceBits;
                string from = match.Nations.Values.FirstOrDefault(nation => nation.SeatIndex == seat)?.Name ?? $"seat {seat}";
                inFlight.Add($"{missile.Id} from {from}");
            }
            return inFlight;
        }
    }
}
