using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;
using UnityEngine.UIElements.Experimental;

namespace Game.UnityClient.UI
{
    /// <summary>
    /// The screens' pops: an element jumps to a start scale and opacity, and eases back to its own past them and back
    /// (ease-out-back), as a dialog that appears or the briefing's count on each second does.
    ///
    /// They run on the engine's clock, <see cref="Time.time"/>, not as USS transitions, which run on the panel's real
    /// time. A capture of a recorded match advances the engine's clock by exactly one frame per frame
    /// (<see cref="ApplicationStateManager.Replay"/>), so it shows each pop in the same frames every run.
    /// </summary>
    public sealed class PopAnimations
    {
        struct Pop
        {
            public VisualElement Element;
            public float         StartTime;
            public float         Duration;
            public float         FromScale;
            public float         FromOpacity;
        }

        readonly List<Pop> _pops = new List<Pop>();

        /// <summary>
        /// Pop <paramref name="element"/> from <paramref name="fromScale"/> and <paramref name="fromOpacity"/> back to its
        /// own over <paramref name="duration"/> seconds, starting over if it is already popping.
        /// </summary>
        public void Start(VisualElement element, float fromScale, float fromOpacity, float duration)
        {
            _pops.RemoveAll(pop => pop.Element == element);
            Pop started = new Pop { Element = element, StartTime = Time.time, Duration = duration, FromScale = fromScale, FromOpacity = fromOpacity };
            _pops.Add(started);
            Apply(started, 0f);
        }

        /// <summary>Show each pop as of this frame, and give each finished element its own scale and opacity back.</summary>
        public void Update()
        {
            int kept = 0;
            for (int ndx = 0; ndx < _pops.Count; ndx++)
            {
                Pop   pop      = _pops[ndx];
                float progress = (Time.time - pop.StartTime) / pop.Duration;
                if (progress >= 1f)
                {
                    pop.Element.style.scale   = StyleKeyword.Null;
                    pop.Element.style.opacity = StyleKeyword.Null;
                    continue;
                }
                Apply(pop, progress);
                _pops[kept++] = pop;
            }
            _pops.RemoveRange(kept, _pops.Count - kept);
        }

        static void Apply(Pop pop, float progress)
        {
            float eased = Easing.OutBack(progress);
            float scale = Mathf.LerpUnclamped(pop.FromScale, 1f, eased);
            pop.Element.style.scale   = new Scale(new Vector2(scale, scale));
            pop.Element.style.opacity = Mathf.Clamp01(Mathf.LerpUnclamped(pop.FromOpacity, 1f, eased));
        }
    }
}
