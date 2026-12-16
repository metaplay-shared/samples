using System;
using System.Collections.Generic;

namespace WebClient.Components
{
    /// <summary>
    /// Where one card of the hand fan sits, relative to the fan's bottom centre, in card widths: its sideways offset
    /// (negative to the left), its lift above the fan's ends, and its tilt in degrees (negative anticlockwise).
    /// </summary>
    public readonly record struct FanPlacement(double OffsetX, double OffsetY, double RotationDeg);

    /// <summary>
    /// The hand fan's layout, a pure function of the number of cards. The cards are points on one circle whose centre
    /// is far below the tray, so each card's tilt and lift both follow from where it sits on that circle. The radius
    /// is chosen so that the widest fan's outermost card tilts exactly <see cref="MaxRotationDeg"/>: no fan tilts
    /// further, and a small hand stands nearly upright.
    /// </summary>
    public static class HandFanGeometry
    {
        /// <summary>How far apart neighbouring cards sit, in card widths, until the fan would grow past <see cref="MaxWidth"/>.</summary>
        public const double Spread = 0.82;

        /// <summary>The widest the fan gets, from the first card's centre to the last's, in card widths. Past it, cards overlap more.</summary>
        public const double MaxWidth = 6.4;

        /// <summary>How far the outermost card of the widest fan tilts.</summary>
        public const double MaxRotationDeg = 10.0;

        /// <summary>The circle's radius in card widths: a chord of <see cref="MaxWidth"/> spans <see cref="MaxRotationDeg"/> each side of the centre.</summary>
        public static readonly double ArcRadius = MaxWidth / 2.0 / Math.Sin(MaxRotationDeg * Math.PI / 180.0);

        /// <summary>The placement of each card, in hand order, left to right.</summary>
        public static List<FanPlacement> Layout(int cardCount)
        {
            List<FanPlacement> placements = new List<FanPlacement>(Math.Max(cardCount, 0));
            double step     = Step(cardCount);
            double centre   = (cardCount - 1) / 2.0;
            // Lifts are measured from the outermost card, so the ends of the fan sit at zero.
            double edgeDrop = Math.Cos(AngleAt(centre * step));
            for (int ndx = 0; ndx < cardCount; ndx++)
            {
                double offsetX = (ndx - centre) * step;
                double angle   = AngleAt(offsetX);
                placements.Add(new FanPlacement(offsetX, ArcRadius * (Math.Cos(angle) - edgeDrop), angle * 180.0 / Math.PI));
            }
            return placements;
        }

        /// <summary>How far apart neighbouring cards sit in a hand of this many, in card widths.</summary>
        public static double Step(int cardCount) => cardCount < 2 ? Spread : Math.Min(Spread, MaxWidth / (cardCount - 1));

        /// <summary>Where on the circle a card this far from the centre sits, in radians.</summary>
        static double AngleAt(double offsetX) => Math.Asin(offsetX / ArcRadius);
    }
}
