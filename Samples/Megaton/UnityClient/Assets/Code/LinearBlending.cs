using UnityEngine;

namespace Game.UnityClient
{
    /// <summary>
    /// The alphas that give a colour the look the web client's alpha gives it. The web client blends in sRGB, and Unity
    /// in linear space (the project's colour space), where the same alpha shows a light layer brighter and a dark layer
    /// fainter. The conversions hold over the game's near-black backgrounds.
    /// </summary>
    public static class LinearBlending
    {
        /// <summary>The alpha for a layer lighter than what is under it, such as a glow or a blue line.</summary>
        public static float ConvertLightAlpha(float webAlpha) => Mathf.Pow(webAlpha, 2.2f);

        /// <summary>The alpha for a layer darker than what is under it, such as a shade.</summary>
        public static float ConvertShadeAlpha(float webAlpha) => 1f - Mathf.Pow(1f - webAlpha, 2.2f);
    }
}
