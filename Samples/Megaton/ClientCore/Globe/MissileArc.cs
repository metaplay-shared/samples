using System;
using System.Numerics;

namespace Game.ClientCore
{
    /// <summary>
    /// The flight of a missile over the globe, for a renderer to draw: an arc along the great circle between two
    /// cities that rises above the surface, higher the further apart the cities are. Positions are in the globe's
    /// units (<see cref="WorldData.Radius"/>), around its centre.
    /// </summary>
    public static class MissileArc
    {
        /// <summary>The number of straight segments in an arc's path (<see cref="CreatePath"/>).</summary>
        public const int SegmentCount = 72;

        /// <summary>The height of the arc's highest point above the surface, half way through the flight.</summary>
        public static float ComputeApexHeight(Vector3 from, Vector3 to) =>
            ComputeApexHeight(ComputeAngle(Vector3.Normalize(from), Vector3.Normalize(to)));

        /// <summary>The apex height of an arc that spans <paramref name="angle"/> radians of the globe.</summary>
        static float ComputeApexHeight(float angle) => WorldData.Radius * (0.05f + angle * 0.12f);

        /// <summary>The angle in radians between two unit vectors.</summary>
        static float ComputeAngle(Vector3 start, Vector3 end) => MathF.Acos(Math.Clamp(Vector3.Dot(start, end), -1f, 1f));

        /// <summary>The missile's position when <paramref name="progress"/> (0 to 1) of its flight is behind it.</summary>
        public static Vector3 ComputePosition(Vector3 from, Vector3 to, float progress)
        {
            Vector3 start     = Vector3.Normalize(from);
            Vector3 end       = Vector3.Normalize(to);
            float   t         = Math.Clamp(progress, 0f, 1f);
            float   angle     = ComputeAngle(start, end);
            float   sinAngle  = MathF.Sin(angle);
            Vector3 direction = sinAngle < 1e-5f
                ? start
                : Vector3.Normalize(start * (MathF.Sin((1f - t) * angle) / sinAngle) + end * (MathF.Sin(t * angle) / sinAngle));
            return direction * (WorldData.Radius + ComputeApexHeight(angle) * MathF.Sin(t * MathF.PI));
        }

        /// <summary>The whole arc as <see cref="SegmentCount"/> + 1 points, from the launch site to the target.</summary>
        public static Vector3[] CreatePath(Vector3 from, Vector3 to)
        {
            Vector3[] path = new Vector3[SegmentCount + 1];
            for (int i = 0; i <= SegmentCount; i++)
                path[i] = ComputePosition(from, to, i / (float)SegmentCount);
            return path;
        }

        /// <summary>
        /// How much of its flight a missile has behind it at <paramref name="currentTickFractional"/>, from 0 at launch
        /// to 1 at impact.
        /// </summary>
        public static float ComputeProgress(MissileView missile, double currentTickFractional)
        {
            double flightTicks = Math.Max(1, missile.ImpactTick - missile.LaunchTick);
            return (float)Math.Clamp((currentTickFractional - missile.LaunchTick) / flightTicks, 0.0, 1.0);
        }

        /// <summary>
        /// The scale to draw a warhead and its detonation at: from 0.88 for 10 megatons to 1.6 for 100 or more. A
        /// missile with no megatons set, as in the menu demo, counts as 20.
        /// </summary>
        public static float ComputeYieldScale(int megatons)
        {
            int effectiveMegatons = megatons > 0 ? megatons : 20;
            return 0.8f + Math.Min(effectiveMegatons, 100) / 100f * 0.8f;
        }
    }
}
