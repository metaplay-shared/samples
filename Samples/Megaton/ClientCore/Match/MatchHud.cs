using System;
using Game.Logic;
using Metaplay.Core;

namespace Game.ClientCore
{
    /// <summary>What an arsenal tile shows for one warhead size.</summary>
    public enum ArsenalTileState
    {
        /// <summary>Neither charging nor ready, or its launch is on its way to the server.</summary>
        Idle,
        Charging,
        /// <summary>Ready to arm.</summary>
        Ready,
        /// <summary>ArmedWarhead: the next enemy city the player picks is its target.</summary>
        Armed,
    }

    /// <summary>One warhead size's tile in the player's arsenal.</summary>
    public readonly struct ArsenalTile
    {
        public readonly WarheadType      Warhead;
        public readonly int              Megatons;
        public readonly ArsenalTileState State;
        /// <summary>"ARMED", "LAUNCH", or the seconds until the size is ready, as "12s".</summary>
        public readonly string           Label;
        /// <summary>How far the size has charged, from 0 to 1. 0 unless <see cref="State"/> is Charging.</summary>
        public readonly double           ChargeProgress;

        /// <summary>Whether the player can press the tile: to arm a ready warhead, or to disarm the armed one.</summary>
        public bool CanPress => State == ArsenalTileState.Ready || State == ArsenalTileState.Armed;

        public ArsenalTile(WarheadType warhead, int megatons, ArsenalTileState state, string label, double chargeProgress)
        {
            Warhead        = warhead;
            Megatons       = megatons;
            State          = state;
            Label          = label;
            ChargeProgress = chargeProgress;
        }
    }

    /// <summary>How the round ended for the local player.</summary>
    public enum MatchResult
    {
        /// <summary>No nation survived.</summary>
        Draw,
        Won,
        Lost,
    }

    /// <summary>A launch the player just made: what to send to the server, and where on the globe to show it.</summary>
    public readonly struct MatchHudLaunch
    {
        public readonly WarheadType Warhead;
        public readonly EntityId    TargetNation;
        public readonly int         TargetCityIndex;
        /// <summary>The world city the missile leaves from, for the launch flash.</summary>
        public readonly int         FromCityId;
        /// <summary>The world city it was aimed at, for the target ping.</summary>
        public readonly int         ToCityId;

        public MatchHudLaunch(WarheadType warhead, EntityId targetNation, int targetCityIndex, int fromCityId, int toCityId)
        {
            Warhead         = warhead;
            TargetNation    = targetNation;
            TargetCityIndex = targetCityIndex;
            FromCityId      = fromCityId;
            ToCityId        = toCityId;
        }
    }

    /// <summary>
    /// The rules of the match screen's controls, for the local player: which warheads can be armed, which one is armed,
    /// what each arsenal tile shows, the round's clocks, and whether a tap on a city launches. A client draws what
    /// <see cref="MatchPresenter.Hud"/> reports.
    ///
    /// A launch runs on the client only when the server sends it back, so a launched warhead still shows ready in the
    /// model until then. The HUD treats the warheads of such launches as spent (<see cref="PendingLaunches"/>).
    /// </summary>
    public sealed class MatchHud
    {
        readonly PendingLaunches _pendingLaunches = new PendingLaunches();
        readonly ArsenalTile[]   _tiles           = new ArsenalTile[MatchModel.WarheadTypes.Length];
        // Each tile's countdown label, formatted again only when its whole seconds change.
        readonly CountdownText[] _tileCountdowns  = CreateTileCountdowns();
        WarheadType?             _armed;
        // The armed size the hint was last formatted for.
        WarheadType?             _hintArmed;
        double                   _currentTickFractional;
        readonly CountdownText   _startCountdown  = new CountdownText();
        readonly CountdownText   _roundClock      = new CountdownText();

        /// <summary>The match last given to <see cref="Update"/>, or null.</summary>
        public MatchModel Match { get; private set; }

        /// <summary>The local player's id, as last given to <see cref="Update"/>.</summary>
        public EntityId SelfId { get; private set; } = EntityId.None;

        /// <summary>The local player's nation in <see cref="Match"/>, or null when they are not in it.</summary>
        public MatchNationState Self { get; private set; }

        /// <summary>Whether the round is running and the player's nation is still in it, so the arsenal shows.</summary>
        public bool CanActInRound => Match != null && Match.Phase == MatchPhase.Active && Self != null && !Self.IsEliminated;

        /// <summary>The armed warhead while the player can still fire it in an active round, otherwise null.</summary>
        public WarheadType? ArmedWarhead => CanActInRound && _armed is WarheadType armed && CanFire(armed) ? armed : (WarheadType?)null;

        /// <summary>Seconds until the round starts, for the briefing. 0 once it has.</summary>
        public double SecondsUntilStart => Countdown.ComputeSecondsUntil(_currentTickFractional, MatchModel.StartDelayTicks);

        /// <summary>Seconds until the round's time runs out, for the round clock. Only valid while the round runs.</summary>
        public double SecondsUntilRoundEnd => Countdown.ComputeSecondsUntil(_currentTickFractional, Match.RoundEndTick);

        /// <summary>
        /// The briefing's count to the round's start (<see cref="SecondsUntilStart"/>). The same string until the shown
        /// second changes, so a new reference is a new second.
        /// </summary>
        public string StartCountdownText => _startCountdown.Show(SecondsUntilStart);

        /// <summary>
        /// The round clock (<see cref="SecondsUntilRoundEnd"/>). The same string until the shown second changes. Only
        /// valid while the round runs.
        /// </summary>
        public string RoundClockText => _roundClock.Show(SecondsUntilRoundEnd);

        /// <summary>
        /// Takes the current match, or null outside a match, and settles what changed since the last call.
        /// <paramref name="currentTickFractional"/> is the match's tick with its sub-tick part, which the countdowns
        /// and the tiles read.
        /// </summary>
        public void Update(MatchModel match, EntityId selfId, double currentTickFractional, MetaTime now)
        {
            Match                  = match;
            SelfId                 = selfId;
            Self                   = match != null && match.Nations.TryGetValue(selfId, out MatchNationState self) ? self : null;
            _currentTickFractional = currentTickFractional;

            // Disarm a warhead the player cannot fire any more, so that it is not armed again by itself when its size
            // recharges.
            if (_armed != null && ArmedWarhead == null)
                _armed = null;

            _pendingLaunches.Settle(Self, now);
            Refresh();
        }

        /// <summary>Whether the player can fire a warhead of <paramref name="type"/>: it is ready and not already on its way.</summary>
        public bool CanFire(WarheadType type) =>
            Self != null && Self.HasReady(type) && !_pendingLaunches.Contains(type);

        /// <summary>
        /// The player tapped an arsenal tile: arms a ready warhead, or disarms it if it was the armed one. Returns
        /// whether the armed warhead changed.
        /// </summary>
        public bool ToggleArmed(WarheadType type)
        {
            if (!CanActInRound || !CanFire(type))
                return false;
            _armed = _armed == type ? (WarheadType?)null : type;
            Refresh();
            return true;
        }

        /// <summary>
        /// Arms <paramref name="type"/>, or disarms for null, as a playback of a recorded match shows the player's taps
        /// (<see cref="MatchPresenter.Update(MatchReplay, EntityId)"/>). A warhead the player cannot fire shows unarmed
        /// (<see cref="ArmedWarhead"/>).
        /// </summary>
        public void SetArmed(WarheadType? type)
        {
            if (_armed == type)
                return;
            _armed = type;
            Refresh();
        }

        /// <summary>
        /// The player tapped a city on the globe. With a warhead armed and the city one the launch action accepts,
        /// records the launch as pending, disarms, and returns true with what to send (<paramref name="launch"/>).
        /// </summary>
        public bool TryLaunch(MatchGlobeLayout layout, int worldCityId, MetaTime now, out MatchHudLaunch launch)
        {
            launch = default;
            MatchNationState self = Self;
            if (self == null || layout == null || !(ArmedWarhead is WarheadType armed))
                return false;
            if (!layout.TryResolveCity(worldCityId, out EntityId targetNation, out int cityIndex))
                return false;
            // The launch action's own check, so the client offers exactly the targets the server accepts.
            if (!Match.TryLaunch(SelfId, armed, targetNation, cityIndex, commit: false).IsSuccess)
                return false;

            _pendingLaunches.Add(new PendingLaunch(armed, targetNation, cityIndex, now));
            _armed = null;
            Refresh();

            // The same source city the model stamps on the missile, so the launch flash and the flight arc agree.
            int fromIndex = MatchModel.PickLaunchSourceCity(self, SelfId, targetNation, cityIndex);
            launch = new MatchHudLaunch(armed, targetNation, cityIndex, layout.GetCityId(SelfId, fromIndex), worldCityId);
            return true;
        }

        /// <summary>The tile of one warhead size, as of the last <see cref="Update"/>. Only valid while <see cref="CanActInRound"/>.</summary>
        public ArsenalTile GetTile(WarheadType type) => _tiles[Array.IndexOf(MatchModel.WarheadTypes, type)];

        void UpdateTiles()
        {
            if (!CanActInRound)
                return;

            for (int i = 0; i < _tiles.Length; i++)
            {
                WarheadType type         = MatchModel.WarheadTypes[i];
                WarheadSpec spec         = MatchModel.GetWarheadSpec(type);
                double      buildSeconds = (double)spec.ChargeTicks / MatchModel.TicksPerSecondConst;

                ArsenalTileState state;
                double           seconds  = 0;
                double           progress = 0;
                if (ArmedWarhead == type)
                    state = ArsenalTileState.Armed;
                else if (CanFire(type))
                    state = ArsenalTileState.Ready;
                else if (Self.IsCharging(type))
                {
                    state    = ArsenalTileState.Charging;
                    seconds  = Countdown.ComputeSecondsUntil(_currentTickFractional, Self.GetChargeReadyTick(type));
                    progress = Math.Min(1, Math.Max(0, 1.0 - seconds / buildSeconds));
                }
                else
                {
                    state   = ArsenalTileState.Idle;
                    seconds = buildSeconds;
                }

                string label = state == ArsenalTileState.Armed ? "ARMED"
                    : state == ArsenalTileState.Ready ? "LAUNCH"
                    : _tileCountdowns[i].Show(seconds);
                _tiles[i] = new ArsenalTile(type, spec.Megatons, state, label, progress);
            }
        }

        static CountdownText[] CreateTileCountdowns()
        {
            CountdownText[] countdowns = new CountdownText[MatchModel.WarheadTypes.Length];
            for (int i = 0; i < countdowns.Length; i++)
                countdowns[i] = new CountdownText(wholeSeconds => $"{Countdown.Format(wholeSeconds)}s");
            return countdowns;
        }

        void Refresh()
        {
            UpdateTiles();
            UpdateHint();
        }

        /// <summary>
        /// The line under the arsenal that says what the player can do next, as of the last <see cref="Update"/>,
        /// <see cref="ToggleArmed"/>, <see cref="SetArmed"/> or <see cref="TryLaunch"/>. It is plain text without
        /// emoji, because not every client's font has them.
        /// </summary>
        public string Hint { get; private set; } = "Warheads are charging…";

        void UpdateHint()
        {
            WarheadType? armed = ArmedWarhead;
            if (armed is WarheadType armedType)
            {
                // The text names the armed size, so it is formatted only when that size changes.
                if (_hintArmed != armedType)
                    Hint = $"Tap an enemy city to launch the {MatchModel.GetWarheadSpec(armedType).Megatons} MT.";
            }
            else
                Hint = CanFireAny() ? "Tap a ready warhead to arm it, then tap an enemy city." : "Warheads are charging…";
            _hintArmed = armed;
        }

        bool CanFireAny()
        {
            foreach (WarheadType type in MatchModel.WarheadTypes)
            {
                if (CanFire(type))
                    return true;
            }
            return false;
        }

        /// <summary>Only meaningful once the match has ended.</summary>
        public MatchResult Result
        {
            get
            {
                if (Match == null || Match.Winner == EntityId.None)
                    return MatchResult.Draw;
                return Match.Winner == SelfId ? MatchResult.Won : MatchResult.Lost;
            }
        }

        /// <summary>The title of the round's result for the local player. Only meaningful once the match has ended.</summary>
        public string ResultTitle
        {
            get
            {
                switch (Result)
                {
                    case MatchResult.Won:  return "VICTORY";
                    case MatchResult.Lost: return "DEFEATED";
                    default:               return "MUTUAL ANNIHILATION";
                }
            }
        }

        /// <summary>
        /// The line under the round's result title: the winner, or that everyone loses. Only meaningful once the match
        /// has ended.
        /// </summary>
        public string ResultText => Result == MatchResult.Draw ? "Everyone loses." : $"Winner: {WinnerName}";

        /// <summary>The winning nation's name, or a dash when the round had no winner.</summary>
        public string WinnerName =>
            Match != null && Match.Winner != EntityId.None && Match.Nations.TryGetValue(Match.Winner, out MatchNationState state)
                ? state.Name
                : "—";
    }
}
