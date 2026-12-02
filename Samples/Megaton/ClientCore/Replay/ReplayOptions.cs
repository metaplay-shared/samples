using System;
using System.Collections.Generic;
using System.Globalization;

namespace Game.ClientCore
{
    /// <summary>
    /// The recorded match an engine client's command line asks it to show in place of a live one
    /// (<c>docs/video-capture.md</c>): which recording to play back (<see cref="MatchReplay"/>), and from which seat's
    /// side. The web client takes the same switches from its page's query.
    /// </summary>
    public sealed class ReplayOptions
    {
        /// <summary>The recording's file, a <see cref="MatchRecording"/>.</summary>
        public string RecordingPath;

        /// <summary>The seat whose nation the screens show the match from, from 0.</summary>
        public int SeatIndex;

        /// <summary>
        /// The options on a client's command line (<see cref="CommandLineSwitches"/>), or null when it has no
        /// <c>megaton-replay</c>: <c>megaton-replay &lt;file&gt;</c> and <c>megaton-replay-seat &lt;n&gt;</c>. <c>megaton-camera</c> is read
        /// apart from these (<see cref="FindCameraSwitch"/>).
        /// Throws <see cref="ArgumentException"/> for a value that is missing or does not parse.
        /// </summary>
        public static ReplayOptions TryParse(string[] args)
        {
            Dictionary<string, string> switches = CommandLineSwitches.Parse(args);
            bool hasReplay = switches.TryGetValue("megaton-replay", out string recording);
            bool hasSeat   = switches.TryGetValue("megaton-replay-seat", out string seat);

            if (!hasReplay)
                return null;
            if (recording == null)
                throw new ArgumentException("megaton-replay takes the recording's file");
            if (hasSeat && seat == null)
                throw new ArgumentException("megaton-replay-seat takes a seat number from 0");
            return new ReplayOptions { RecordingPath = recording, SeatIndex = ParseSeat(seat) };
        }

        /// <summary>
        /// The value of <c>megaton-camera &lt;lat&gt;,&lt;lon&gt;</c> on a client's command line, or null without the
        /// switch or its value. It works without <c>megaton-replay</c> too.
        /// </summary>
        public static string FindCameraSwitch(string[] args) =>
            CommandLineSwitches.Parse(args).TryGetValue("megaton-camera", out string value) ? value : null;

        /// <summary>
        /// The direction from the globe's centre that the camera faces in a match in place of the player's own cities,
        /// or null to face those. It is where <paramref name="cameraSwitch"/> says (the value of <c>megaton-camera</c>),
        /// or else where the recording of <paramref name="playback"/> says. Both may be null.
        /// </summary>
        /// <param name="warning">Why a given <paramref name="cameraSwitch"/> was ignored, or null.</param>
        public static System.Numerics.Vector3? ComputeCameraDirection(string cameraSwitch, ReplayPlayback playback, out string warning)
        {
            warning = null;
            if (cameraSwitch != null)
            {
                if (WorldData.TryParseLatLon(cameraSwitch, out float latitude, out float longitude))
                    return WorldData.ComputeDirection(latitude, longitude);
                warning = $"Ignoring megaton-camera '{cameraSwitch}': it takes a latitude and longitude in degrees, such as 15,-10";
            }
            return playback?.CameraDirection;
        }

        /// <summary>
        /// The seat of a <c>megaton-replay-seat</c> switch's value, or seat 0 for null. A video capture passes each
        /// client its own engine's seat. Throws <see cref="ArgumentException"/> for a value that is not a seat number.
        /// </summary>
        public static int ParseSeat(string value)
        {
            if (value == null)
                return 0;
            if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int seatIndex))
                throw new ArgumentException($"megaton-replay-seat takes a seat number from 0, not '{value}'");
            return seatIndex;
        }
    }
}
