using System;
using System.Collections.Generic;
using Game.Logic;
using Metaplay.Core;
using Metaplay.Core.Model;
using Metaplay.Core.Serialization;

namespace Game.ClientCore
{
    /// <summary>
    /// Plays a <see cref="MatchRecording"/> back on a clock the client sets. A client that captures a video sets the
    /// clock to each frame in turn (<see cref="SeekToFrame"/>), however long the frame takes to draw. Every client's
    /// video of the recording then shows the same moment in the same frame.
    /// <see cref="MatchPresenter.Update(MatchReplay, EntityId)"/> shows the playback.
    /// </summary>
    public sealed class MatchReplay
    {
        /// <summary>The frame rate of a playback's clock.</summary>
        public const int FramesPerSecond = 60;

        readonly byte[]                    _initialModelBytes;
        readonly IMatchModelClientListener _listener;
        int                                _nextAction;

        /// <param name="listener">The listener of the match model, which the presenter learns of the match's changes from.</param>
        public MatchReplay(MatchRecording recording, IMatchModelClientListener listener)
        {
            Recording          = recording;
            _listener          = listener;
            _initialModelBytes = MetaSerialization.SerializeTagged(recording.InitialModel, MetaSerializationFlags.IncludeAll, logicVersion: null);
            Restart();
        }

        public MatchRecording Recording { get; }

        /// <summary>The match at the current tick of the clock. It is the same object from tick to tick until the clock goes back.</summary>
        public MatchModel Model { get; private set; }

        /// <summary>The clock: the match's tick, with the time since the tick as a fraction of a tick.</summary>
        public double CurrentTickFractional { get; private set; }

        /// <summary>The clock as a time, from the match's first tick, which a client passes on where it would pass the device's time.</summary>
        public MetaTime Now =>
            Recording.InitialModel.TimeAtFirstTick + MetaDuration.FromMilliseconds((long)Math.Round(CurrentTickFractional * 1000.0 / MatchModel.TicksPerSecondConst));

        /// <summary>How many frames a playback of the whole recording has, from tick 0 to <see cref="MatchRecording.EndTick"/>.</summary>
        public int FrameCount => (int)(Recording.EndTick * FramesPerSecond / MatchModel.TicksPerSecondConst) + 1;

        /// <summary>The match's tick at frame <paramref name="frame"/> of a playback.</summary>
        public static double ComputeTickAtFrame(int frame) => (double)frame * MatchModel.TicksPerSecondConst / FramesPerSecond;

        /// <summary>Sets the clock to frame <paramref name="frame"/> of a playback (<see cref="SeekToTick"/>).</summary>
        public void SeekToFrame(int frame) => SeekToTick(ComputeTickAtFrame(frame));

        /// <summary>
        /// Sets the clock to <paramref name="tickFractional"/>, at most <see cref="MatchRecording.EndTick"/>. Forward, the
        /// match ticks and runs the recorded actions up to the tick. Back, the match starts over as a new object.
        /// </summary>
        public void SeekToTick(double tickFractional)
        {
            tickFractional = Math.Max(0, Math.Min(tickFractional, Recording.EndTick));
            long tick = (long)Math.Floor(tickFractional);
            if (tick < Model.CurrentTick)
                Restart();
            while (Model.CurrentTick < tick)
                MatchRecording.RunTick(Model, Recording.Actions, ref _nextAction);
            CurrentTickFractional = tickFractional;
        }

        /// <summary>
        /// The warhead <paramref name="playerId"/> shows armed at the clock: from a recorded launch's
        /// <see cref="MatchRecordingAction.ArmTick"/> until the launch. Null when they arm none.
        /// </summary>
        public WarheadType? ComputeArmedWarhead(EntityId playerId)
        {
            // The actions are ordered by their tick, not by their arm tick, so the loop checks every action ahead of
            // the clock.
            List<MatchRecordingAction> actions = Recording.Actions;
            for (int ndx = _nextAction; ndx < actions.Count; ndx++)
            {
                MatchRecordingAction recorded = actions[ndx];
                if (recorded.ArmTick <= CurrentTickFractional && recorded.Action is MatchLaunchMissile launch && launch.Owner == playerId)
                    return launch.Warhead;
            }
            return null;
        }

        /// <summary>The id of the nation in seat <paramref name="seatIndex"/>, or null when the match has no such seat.</summary>
        public EntityId? FindNationInSeat(int seatIndex)
        {
            foreach ((EntityId nationId, MatchNationState nation) in Model.Nations)
            {
                if (nation.SeatIndex == seatIndex)
                    return nationId;
            }
            return null;
        }

        void Restart()
        {
            Model = MetaSerialization.DeserializeTagged<MatchModel>(_initialModelBytes, MetaSerializationFlags.IncludeAll, resolver: null, logicVersion: null);
            Model.ClientListener  = _listener;
            _nextAction           = 0;
            CurrentTickFractional = 0;
            _listener.MatchChanged();
        }
    }

    /// <summary>
    /// A recorded match as a client shows it in place of a live one (<c>megaton-replay</c>, <c>docs/video-capture.md</c>):
    /// the replay, the nation whose side the screens show it from, and the frame of its clock that the client's next
    /// frame shows. Every client updates its presenter through <see cref="Update"/>.
    /// </summary>
    public sealed class ReplayPlayback
    {
        readonly MatchReplay _replay;
        bool _advancesByItself;

        public MatchRecording Recording => _replay.Recording;

        /// <summary>The nation whose side the screens show the match from.</summary>
        public EntityId NationId { get; }

        /// <summary>How many frames the recording has, at <see cref="MatchReplay.FramesPerSecond"/>.</summary>
        public int FrameCount => _replay.FrameCount;

        /// <summary>The frame that the next <see cref="Update"/> shows.</summary>
        public int Frame { get; private set; }

        /// <summary>The frame that the last <see cref="Update"/> showed, or -1 before the first.</summary>
        public int ShownFrame { get; private set; } = -1;

        /// <summary>
        /// The playback that the command line <paramref name="args"/> ask for (<see cref="ReplayOptions"/>), which an
        /// engine client shows instead of connecting, or null when they ask for none. Also null when the switches or
        /// the recording are wrong, and <paramref name="error"/> then says what is.
        /// </summary>
        /// <param name="readFile">Reads the recording's file. It throws when it cannot.</param>
        /// <param name="description">The recording's file, seat and frame count, for the client's log.</param>
        public static ReplayPlayback TryCreateFromArguments(string[] args, Func<string, byte[]> readFile, IMatchModelClientListener listener, out string description, out string error)
        {
            description = null;
            error       = null;
            ReplayOptions options = null;
            try
            {
                options = ReplayOptions.TryParse(args);
                if (options == null)
                    return null;
                ReplayPlayback playback = new ReplayPlayback(readFile(options.RecordingPath), options.SeatIndex, advancesByItself: true, listener);
                description = $"'{options.RecordingPath}' from seat {options.SeatIndex}, {playback.FrameCount} frames";
                return playback;
            }
            catch (Exception ex)
            {
                error = options == null
                    ? $"Invalid replay switches: {ex.Message}"
                    : $"Cannot show the recorded match '{options.RecordingPath}': {ex.Message}";
                return null;
            }
        }

        /// <param name="recordingBytes">A serialized <see cref="MatchRecording"/>.</param>
        /// <param name="seatIndex">The seat whose nation the screens show the match from, from 0.</param>
        /// <param name="advancesByItself">
        /// Whether each <see cref="Update"/> shows the frame after the last one, as an engine client that renders one
        /// frame of the recording per engine frame does. Otherwise the playback stays on frame 0. Either way the
        /// playback stays on the frame <see cref="SetFrame"/> gives it, from the first call on.
        /// </param>
        /// <exception cref="ArgumentException">The recording has no such seat.</exception>
        public ReplayPlayback(byte[] recordingBytes, int seatIndex, bool advancesByItself, IMatchModelClientListener listener)
        {
            _replay = new MatchReplay(MatchRecording.Deserialize(recordingBytes), listener);
            NationId = _replay.FindNationInSeat(seatIndex)
                ?? throw new ArgumentException($"the recorded match has no seat {seatIndex}");
            _advancesByItself = advancesByItself;
        }

        /// <summary>Set the frame that the next <see cref="Update"/> shows.</summary>
        public void SetFrame(int frame)
        {
            Frame             = frame;
            _advancesByItself = false;
        }

        /// <summary>
        /// Bring <paramref name="presenter"/> up to <see cref="Frame"/>, once in each of the client's frames. Returns
        /// whether it shows a different frame than the last call did.
        /// </summary>
        public bool Update(MatchPresenter presenter)
        {
            if (_advancesByItself && ShownFrame >= 0)
                Frame = ShownFrame + 1;
            _replay.SeekToFrame(Frame);
            presenter.Update(_replay, NationId);
            bool changed = ShownFrame != Frame;
            ShownFrame = Frame;
            return changed;
        }

        /// <summary>
        /// How many frames the recording has once <paramref name="presenter"/> shows it, and 0 before that. A video
        /// capture starts when this is not 0.
        /// </summary>
        public static int CountFramesWhenShown(ReplayPlayback playback, MatchPresenter presenter) =>
            playback != null && presenter != null && presenter.ShowsMatch ? playback.FrameCount : 0;

        /// <summary>
        /// The direction from the globe's centre that the camera faces a recorded match from: where the recording
        /// says (<see cref="MatchRecording.CameraLatitude"/>).
        /// </summary>
        public System.Numerics.Vector3 CameraDirection => WorldData.ComputeDirection(Recording.CameraLatitude, Recording.CameraLongitude);
    }
}
