using System;
using System.Numerics;

namespace Game.ClientCore
{
    /// <summary>
    /// How far the camera sits from the globe at the default zoom: at the distance where the atmosphere (a sphere of
    /// <see cref="AtmosphereRadius"/>) spans <see cref="FramedShare"/> of the narrower side of the area the globe is
    /// framed in. Each client shifts its projection on its own so that the globe's centre shows at the area's centre.
    /// The web client computes the same distance in <c>globe.js</c>.
    /// </summary>
    public static class GlobeFraming
    {
        /// <summary>The radius of the atmosphere around the globe, which the framing fits in the area.</summary>
        public const float AtmosphereRadius = WorldData.Radius * 1.18f;

        /// <summary>How much of the area's narrower side the atmosphere spans at the default zoom.</summary>
        public const float FramedShare = 0.95f;

        /// <summary>
        /// The camera's distance from the globe's centre that frames the globe in an area whose narrower side is
        /// <paramref name="areaSide"/>, in a view <paramref name="viewHeight"/> high (in the same units) with a vertical
        /// field of view of <paramref name="verticalFovDegrees"/>.
        /// </summary>
        public static float ComputeFramedDistance(float areaSide, float viewHeight, float verticalFovDegrees)
        {
            // A sphere of radius r at distance d covers r / sqrt(d² - r²) of the image plane at unit distance, where the
            // view's height spans 2 tan(fov / 2).
            float tanRadius = FramedShare * areaSide / viewHeight * MathF.Tan(verticalFovDegrees * MathF.PI / 360f);
            return AtmosphereRadius * MathF.Sqrt(1f + 1f / (tanRadius * tanRadius));
        }
    }

    /// <summary>
    /// Where a camera that orbits the globe looks from: two angles, and the limits every engine client's camera keeps
    /// to. A direction is a point on the unit sphere around the globe's centre, in the client's own space, with Y up.
    /// Each client turns the orbit by its own drag and inertia, and places its camera at
    /// <see cref="ComputeDirection"/> times its distance.
    /// </summary>
    public sealed class GlobeOrbit
    {
        /// <summary>The nearest and the farthest the camera gets to the globe's centre, at any zoom.</summary>
        public const float MinDistance = 150f;
        public const float MaxDistance = 900f;

        /// <summary>How fast the globe drifts on the menu, in radians a second.</summary>
        public const float AutoRotateSpeed = 0.037f;

        /// <summary>How near a pole the camera gets, in radians, so that it never looks straight down the axis.</summary>
        const float PolarMargin = 0.15f;

        /// <summary>The angle around the globe's axis, in radians.</summary>
        public float Azimuth;

        /// <summary>The angle from the north pole, in radians.</summary>
        public float Polar;

        public void Turn(float azimuth, float polar)
        {
            Azimuth += azimuth;
            Polar    = Math.Clamp(Polar + polar, PolarMargin, MathF.PI - PolarMargin);
        }

        /// <summary>Look at the globe from <paramref name="direction"/>, which need not be of unit length.</summary>
        public void FocusOn(Vector3 direction)
        {
            direction = Vector3.Normalize(direction);
            Azimuth   = MathF.Atan2(direction.X, direction.Z);
            Polar     = Math.Clamp(MathF.Acos(direction.Y), PolarMargin, MathF.PI - PolarMargin);
        }

        public Vector3 ComputeDirection()
        {
            float sinPolar = MathF.Sin(Polar);
            return new Vector3(sinPolar * MathF.Sin(Azimuth), MathF.Cos(Polar), sinPolar * MathF.Cos(Azimuth));
        }
    }
}
