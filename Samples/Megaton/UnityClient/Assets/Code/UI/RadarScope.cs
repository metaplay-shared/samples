using UnityEngine;
using UnityEngine.UIElements;

namespace Game.UnityClient.UI
{
    /// <summary>
    /// The match-finding dialog's radar: range rings and crosshairs, a beam that sweeps round, and two contacts that
    /// pulse, drawn with <see cref="Painter2D"/> and redrawn every frame while it shows. Its alphas are the web client's,
    /// converted for the panel's linear blending (<see cref="LinearBlending"/>).
    /// </summary>
    [UxmlElement]
    public partial class RadarScope : VisualElement
    {
        /// <summary>Seconds per turn of the beam.</summary>
        const float SweepPeriod = 2.4f;

        static readonly Color Blue = new Color(0.12f, 0.5f, 1f);

        public RadarScope()
        {
            pickingMode = PickingMode.Ignore;
            generateVisualContent += DrawRadar;
            schedule.Execute(RepaintIfDisplayed).Every(16);
        }

        void RepaintIfDisplayed()
        {
            if (GameUi.IsDisplayedInHierarchy(this))
                MarkDirtyRepaint();
        }

        void DrawRadar(MeshGenerationContext context)
        {
            Rect      rect    = contentRect;
            Vector2   centre  = rect.center;
            float     radius  = Mathf.Min(rect.width, rect.height) * 0.5f;
            Painter2D painter = context.painter2D;
            float     time    = Time.time;

            painter.fillColor = new Color(0.01f, 0.03f, 0.05f, LinearBlending.ConvertShadeAlpha(0.6f));
            painter.BeginPath();
            painter.Arc(centre, radius, 0f, 360f);
            painter.Fill();

            painter.lineWidth   = 1f;
            painter.strokeColor = new Color(Blue.r, Blue.g, Blue.b, LinearBlending.ConvertLightAlpha(0.3f));
            for (int ring = 1; ring <= 3; ring++)
            {
                painter.BeginPath();
                painter.Arc(centre, radius * ring / 3.2f, 0f, 360f);
                painter.Stroke();
            }
            painter.BeginPath();
            painter.MoveTo(centre + new Vector2(-radius, 0));
            painter.LineTo(centre + new Vector2(radius, 0));
            painter.MoveTo(centre + new Vector2(0, -radius));
            painter.LineTo(centre + new Vector2(0, radius));
            painter.Stroke();

            // The beam: a wedge trailing the sweep's leading edge, fading towards its tail.
            float lead = (time / SweepPeriod % 1f) * 360f;
            for (int slice = 0; slice < 12; slice++)
            {
                float from = lead - 90f + slice * 7.5f;
                painter.fillColor = new Color(0.55f, 0.82f, 1f, LinearBlending.ConvertLightAlpha(0.04f + 0.05f * slice));
                painter.BeginPath();
                painter.MoveTo(centre);
                painter.Arc(centre, radius, from, from + 7.5f);
                painter.ClosePath();
                painter.Fill();
            }

            DrawContact(painter, centre + new Vector2(0.24f, -0.4f) * radius, time);
            DrawContact(painter, centre + new Vector2(-0.24f, 0.28f) * radius, time + SweepPeriod / 2);

            painter.strokeColor = new Color(Blue.r, Blue.g, Blue.b, LinearBlending.ConvertLightAlpha(0.5f));
            painter.BeginPath();
            painter.Arc(centre, radius - 0.5f, 0f, 360f);
            painter.Stroke();
        }

        static void DrawContact(Painter2D painter, Vector2 position, float time)
        {
            float pulse = 0.5f - 0.5f * Mathf.Cos(time / SweepPeriod * 2f * Mathf.PI);
            painter.fillColor = new Color(Blue.r, Blue.g, Blue.b, LinearBlending.ConvertLightAlpha(0.15f + 0.85f * pulse));
            painter.BeginPath();
            painter.Arc(position, 2.5f + 1f * pulse, 0f, 360f);
            painter.Fill();
        }
    }
}
