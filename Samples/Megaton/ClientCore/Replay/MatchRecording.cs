using System.Collections.Generic;
using Game.Logic;
using Metaplay.Core.Model;
using Metaplay.Core.Serialization;

namespace Game.ClientCore
{
    /// <summary>
    /// A match action at a tick of a <see cref="MatchRecording"/>. The action runs right after the match has ticked to
    /// <see cref="Tick"/>, as an action the server stamps with that tick does.
    /// </summary>
    [MetaSerializable]
    public class MatchRecordingAction
    {
        [MetaMember(1)] public long        Tick    { get; private set; }
        [MetaMember(2)] public MatchAction Action  { get; private set; }

        /// <summary>
        /// For a player's launch, the tick from which the player shows the warhead armed, before the launch at
        /// <see cref="Tick"/>. Equal to <see cref="Tick"/> for an action nobody arms.
        /// </summary>
        [MetaMember(3)] public long        ArmTick { get; private set; }

        MatchRecordingAction() { }
        public MatchRecordingAction(long tick, MatchAction action, long armTick)
        {
            Tick    = tick;
            Action  = action;
            ArmTick = armTick;
        }
    }

    /// <summary>
    /// A whole match, to play back without a server (<see cref="MatchReplay"/>): the match as it starts, and the
    /// actions its players took, in order. The CPU nations play from the match's own ticks, so only the players'
    /// actions are recorded. The match logic is deterministic, so every playback of a recording shows the same match.
    /// <c>tools/MatchScript</c> writes one to <c>ClientAssets/Replays/</c>.
    /// </summary>
    [MetaSerializable]
    public class MatchRecording
    {
        /// <summary>The match at tick 0, in its briefing.</summary>
        [MetaMember(1)] public MatchModel                 InitialModel    { get; private set; }

        /// <summary>The players' actions, ordered by tick.</summary>
        [MetaMember(2)] public List<MatchRecordingAction> Actions         { get; private set; } = new List<MatchRecordingAction>();

        /// <summary>The last tick a playback shows. The round's result shows from the round's end up to it.</summary>
        [MetaMember(3)] public long                       EndTick         { get; private set; }

        /// <summary>
        /// The latitude and longitude in degrees the camera faces in a playback, so that every client shows the match
        /// from the same side of the globe. A client's camera switch (<c>megaton-camera</c>) overrides it.
        /// </summary>
        [MetaMember(4)] public float                      CameraLatitude  { get; private set; }
        [MetaMember(5)] public float                      CameraLongitude { get; private set; }

        MatchRecording() { }
        public MatchRecording(MatchModel initialModel, List<MatchRecordingAction> actions, long endTick, float cameraLatitude, float cameraLongitude)
        {
            InitialModel    = initialModel;
            Actions         = actions;
            EndTick         = endTick;
            CameraLatitude  = cameraLatitude;
            CameraLongitude = cameraLongitude;
        }

        /// <summary>Reads a recording from the bytes <see cref="Serialize"/> wrote. Needs the SDK initialized.</summary>
        public static MatchRecording Deserialize(byte[] bytes) =>
            MetaSerialization.DeserializeTagged<MatchRecording>(bytes, MetaSerializationFlags.IncludeAll, resolver: null, logicVersion: null);

        /// <summary>The bytes of the recording's file, which <see cref="Deserialize"/> reads back.</summary>
        public byte[] Serialize() =>
            MetaSerialization.SerializeTagged(this, MetaSerializationFlags.IncludeAll, logicVersion: null);

        /// <summary>
        /// Moves <paramref name="match"/> one tick forward and runs the actions recorded for its new tick, from
        /// <paramref name="nextAction"/> on, which it advances past them. A playback and the tool that records a match
        /// both step the match with this, so they run the actions at the same point of a tick.
        /// </summary>
        public static void RunTick(MatchModel match, IReadOnlyList<MatchRecordingAction> actions, ref int nextAction)
        {
            match.Tick(checksumCtx: null);
            while (nextAction < actions.Count && actions[nextAction].Tick <= match.CurrentTick)
            {
                actions[nextAction].Action.InvokeExecute(match, commit: true);
                nextAction++;
            }
        }
    }
}
