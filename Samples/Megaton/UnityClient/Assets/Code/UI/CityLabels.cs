using Game.ClientCore;
using Game.UnityClient.Globe;
using UnityEngine;
using UnityEngine.UIElements;

namespace Game.UnityClient.UI
{
    /// <summary>
    /// The cities' labels, as UI Toolkit labels laid over the globe: each one follows its city on the screen, shows its
    /// name on the menu and its remaining population in a match, and hides when its city is hidden, destroyed, or
    /// turning away towards the globe's far side.
    ///
    /// Each label sits in an anchor of no size that moves by its translation, which does not lay the panel out again,
    /// and the label centres itself over the anchor in USS.
    /// </summary>
    public sealed class CityLabels
    {
        /// <summary>How far above the surface, relative to the globe's radius, a label's anchor is.</summary>
        const float LabelLift = 1.02f;

        /// <summary>How directly a city must face the camera for its label to show, as the cosine of the angle.</summary>
        const float MinFacing = 0.28f;

        readonly GlobeRenderer _renderer;
        readonly Camera        _camera;
        readonly VisualElement _layer;
        readonly VisualElement[] _anchors;
        readonly Label[]         _labels;

        public CityLabels(VisualElement layer, GlobeRenderer renderer, Camera camera)
        {
            _layer    = layer;
            _renderer = renderer;
            _camera   = camera;
            _anchors  = new VisualElement[renderer.Cities.Count];
            _labels   = new Label[renderer.Cities.Count];
            for (int ndx = 0; ndx < _labels.Length; ndx++)
            {
                VisualElement anchor = new VisualElement { pickingMode = PickingMode.Ignore };
                anchor.AddToClassList("city-label-anchor");
                Label label = new Label { pickingMode = PickingMode.Ignore };
                label.AddToClassList("city-label");
                label.AddToClassList("font-bold");
                label.style.color = renderer.Cities[ndx].Color;
                anchor.Add(label);
                _anchors[ndx] = anchor;
                _labels[ndx]  = label;
                layer.Add(anchor);
            }
        }

        public void Update()
        {
            IPanel  panel     = _layer.panel;
            Vector3 cameraDir = _camera.transform.position.normalized;
            for (int ndx = 0; ndx < _labels.Length; ndx++)
            {
                CityMarker    city   = _renderer.Cities[ndx];
                VisualElement anchor = _anchors[ndx];
                bool visible = panel != null && city.IsShown && city.IsAlive && Vector3.Dot(city.Normal, cameraDir) > MinFacing;
                GameUi.Show(anchor, visible);
                if (!visible)
                    continue;

                Vector2 position = RuntimePanelUtils.CameraTransformWorldToPanel(panel, city.Normal * WorldData.Radius * LabelLift, _camera);
                anchor.style.translate = new Translate(position.x, position.y);
                GameUi.SetText(_labels[ndx], city.LabelText);
            }
        }
    }
}
