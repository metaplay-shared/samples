using Game.ClientCore;
using UnityEngine;
using UnityEngine.UIElements;

namespace Game.UnityClient.UI
{
    /// <summary>
    /// The main menu (UI/Menu.uxml): the logo, and Play while the player is idle, with the note under it, over a shade
    /// that darkens the globe at the top and the bottom. After a press, Play waits for the server's answer; while the player is queued the match-finding dialog takes over.
    /// </summary>
    public sealed class MenuScreen
    {
        readonly ApplicationStateManager _app;
        readonly Button _play;
        readonly Label  _note;
        readonly Texture2D _shade;

        public VisualElement Root { get; }

        public MenuScreen(VisualElement root, ApplicationStateManager app)
        {
            Root  = root;
            _app  = app;
            _play = root.Q<Button>("play");
            _note = root.Q<Label>("note");
            _play.clicked += () => _app.Matchmaking.FindMatch();
            _shade = CreateShadeTexture();
            Root.style.backgroundImage = new StyleBackground(_shade);
            Root.style.backgroundSize  = new BackgroundSize(Length.Percent(100), Length.Percent(100));
        }

        /// <summary>
        /// The shade over the globe that the logo and Play read against, as the web client's menu has it: black at 50% at
        /// the top, clear from 28% to 55% of the height, and black at 70% at the bottom. The alphas are converted for the
        /// panel's linear blending (UI/Theme.uss).
        /// </summary>
        static Texture2D CreateShadeTexture()
        {
            const int height = 64;
            Texture2D texture = new Texture2D(1, height, TextureFormat.RGBA32, mipChain: false)
            {
                name       = "MenuShade",
                wrapMode   = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
                hideFlags  = HideFlags.DontSave,
            };
            for (int row = 0; row < height; row++)
            {
                // Texture rows count up from the bottom.
                float fromTop = 1f - (row + 0.5f) / height;
                float alpha   = fromTop < 0.28f ? Mathf.Lerp(0.5f, 0f, fromTop / 0.28f)
                              : fromTop < 0.55f ? 0f
                              : Mathf.Lerp(0f, 0.7f, (fromTop - 0.55f) / 0.45f);
                texture.SetPixel(0, row, new Color(0f, 0f, 0f, LinearBlending.ConvertShadeAlpha(alpha)));
            }
            texture.Apply(updateMipmaps: false, makeNoLongerReadable: true);
            return texture;
        }

        /// <summary>Destroy the shade texture, which nothing else unloads.</summary>
        public void Dispose() => UnityEngine.Object.Destroy(_shade);

        public void Update()
        {
            MatchmakingFlow matchmaking = _app.Matchmaking;

            // Hidden, not removed, so the note under it stays put.
            // Shown, disabled, before a session too, as in the other clients.
            _play.style.visibility = _app.Presenter.Screen == ClientScreen.Menu ? Visibility.Visible : Visibility.Hidden;
            _play.SetEnabled(matchmaking.CanPressPlay);
            GameUi.SetText(_play, matchmaking.PlayButtonText);
            // The hero button breathes.
            float breath = 1f + 0.03f * Mathf.Sin(Time.time * 2.6f);
            _play.style.scale = new Scale(new Vector2(breath, breath));

            string note = matchmaking.MenuNote;
            GameUi.SetText(_note, note);
            GameUi.Show(_note, note != null);
        }
    }
}
