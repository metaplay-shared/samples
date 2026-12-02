using UnityEngine;
using UnityEngine.UIElements;

namespace Game.UnityClient.UI
{
    /// <summary>
    /// A ring that fills clockwise from the top as a warhead charges: a faint full track, and an arc over it for
    /// <see cref="Progress"/>, drawn with <see cref="Painter2D"/> in the theme's blue.
    /// </summary>
    [UxmlElement]
    public partial class ChargeRing : VisualElement
    {
        static readonly Color RingColor      = new Color32(0x1f, 0x7f, 0xff, 0xff);
        // The web's white at 10%.
        static readonly Color RingTrackColor = new Color(1f, 1f, 1f, LinearBlending.ConvertLightAlpha(0.1f));

        float _progress;

        /// <summary>How much of the ring is filled, from 0 to 1.</summary>
        [UxmlAttribute]
        public float Progress
        {
            get => _progress;
            set
            {
                float progress = Mathf.Clamp01(value);
                if (Mathf.Approximately(progress, _progress))
                    return;
                _progress = progress;
                MarkDirtyRepaint();
            }
        }

        /// <summary>The ring's line width, relative to the element's smaller side.</summary>
        [UxmlAttribute]
        public float LineWidth { get; set; } = 0.06f;

        public ChargeRing()
        {
            pickingMode = PickingMode.Ignore;
            generateVisualContent += DrawRing;
        }

        void DrawRing(MeshGenerationContext context)
        {
            Rect    rect   = contentRect;
            float   size   = Mathf.Min(rect.width, rect.height);
            float   width  = size * LineWidth;
            float   radius = size * 0.44f;
            Vector2 centre = rect.center;
            Painter2D painter = context.painter2D;
            painter.lineWidth = width;
            painter.lineCap   = LineCap.Round;

            painter.strokeColor = RingTrackColor;
            painter.BeginPath();
            painter.Arc(centre, radius, 0f, 360f);
            painter.Stroke();

            if (_progress <= 0f)
                return;
            // Angles run clockwise from the right in the panel's y-down space, so the top is -90 degrees.
            painter.strokeColor = RingColor;
            painter.BeginPath();
            painter.Arc(centre, radius, -90f, -90f + 360f * _progress);
            painter.Stroke();
        }
    }
}
