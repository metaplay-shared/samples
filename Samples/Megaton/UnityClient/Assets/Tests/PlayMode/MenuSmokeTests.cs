using Game.ClientCore;
using Game.UnityClient.Globe;
using Metaplay.Core.Client;
using NUnit.Framework;
using System.Collections;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

namespace Game.UnityClient.Tests
{
    /// <summary>
    /// The client starts from its scene, in offline mode so no server is needed, and reaches the main menu over the
    /// globe with its ambient missile traffic.
    /// </summary>
    public class MenuSmokeTests
    {
        [UnityTest]
        public IEnumerator TheClientReachesTheMenu()
        {
            DefaultEnvironmentConfigProvider.Instance.SetActiveEnvironmentIdRuntimeOverride("offline");
            try
            {
                yield return SceneManager.LoadSceneAsync("Main", LoadSceneMode.Single);

                ApplicationStateManager app = Object.FindAnyObjectByType<ApplicationStateManager>();
                Assert.That(app, Is.Not.Null);

                float deadline = Time.realtimeSinceStartup + 60f;
                while (app.SessionLoop.State != SessionLoopState.Connected && Time.realtimeSinceStartup < deadline)
                    yield return null;
                Assert.That(app.SessionLoop.State, Is.EqualTo(SessionLoopState.Connected), app.SessionLoop.OverlayText);
                Assert.That(app.Presenter.Screen, Is.EqualTo(ClientScreen.Menu));

                // The menu shows its Play button, disabled offline, and the globe's demo feed launches missiles.
                VisualElement root = Object.FindAnyObjectByType<UIDocument>().rootVisualElement;
                Button play = root.Q<Button>("play");
                deadline = Time.realtimeSinceStartup + 10f;
                GlobeRenderer globe = Object.FindAnyObjectByType<GlobeRenderer>();
                while (globe.MissileCount == 0 && Time.realtimeSinceStartup < deadline)
                    yield return null;
                Assert.That(play.resolvedStyle.display, Is.EqualTo(DisplayStyle.Flex));
                Assert.That(play.enabledSelf, Is.False, "offline mode has no matches");
                Assert.That(globe.MissileCount, Is.GreaterThan(0));
            }
            finally
            {
                DefaultEnvironmentConfigProvider.Instance.SetActiveEnvironmentIdRuntimeOverride(null);
            }
        }
    }
}
