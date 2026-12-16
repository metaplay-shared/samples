using WebClient.Services;

namespace WebClient.Tests;

/// <summary>
/// How a browser installs the game, decided from what it says about itself. Every row is a real browser's user agent.
/// A wrong answer either hides the only way an iPad player learns that installing is possible, or names a command the
/// browser does not have. Neither shows in any browser test.
/// </summary>
[TestFixture]
public class PwaPlatformTests
{
    /// <summary>One browser and the route it must get. Named, so a failure names the browser.</summary>
    public sealed record Browser(string Name, string UserAgent, int MaxTouchPoints, bool Standalone, bool CanPrompt, InstallRoute Expected)
    {
        public override string ToString() => Name;
    }

    // An iPad in its default desktop-class mode and Safari on a Mac send the same user agent. Only the touch points
    // tell them apart.
    internal const string DesktopClassSafari =
        "Mozilla/5.0 (Macintosh; Intel Mac OS X 10_15_7) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/26.0 Safari/605.1.15";

    const string IpadMobileSafari =
        "Mozilla/5.0 (iPad; CPU OS 18_6 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/26.0 Mobile/15E148 Safari/604.1";

    const string IphoneSafari =
        "Mozilla/5.0 (iPhone; CPU iPhone OS 18_6 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/26.0 Mobile/15E148 Safari/604.1";

    const string AndroidTabletChrome =
        "Mozilla/5.0 (Linux; Android 15; SM-X710) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/138.0.0.0 Safari/537.36";

    const string MacChrome =
        "Mozilla/5.0 (Macintosh; Intel Mac OS X 10_15_7) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/138.0.0.0 Safari/537.36";

    static IEnumerable<Browser> Browsers()
    {
        // Safari on an iPad or iPhone: the Share menu, then Add to Home Screen.
        yield return new Browser("iPad Safari, desktop-class", DesktopClassSafari, 5, false, false, InstallRoute.HomeScreen);
        yield return new Browser("iPad Safari, mobile mode", IpadMobileSafari, 5, false, false, InstallRoute.HomeScreen);
        yield return new Browser("iPhone Safari", IphoneSafari, 5, false, false, InstallRoute.HomeScreen);

        // Installed: nothing to offer, even where Safari would otherwise show its command.
        yield return new Browser("iPad, installed", DesktopClassSafari, 5, true, false, InstallRoute.Installed);

        // Safari on a Mac: File, then Add to Dock. A single reported touch point does not make a Mac an iPad.
        yield return new Browser("Mac Safari", DesktopClassSafari, 0, false, false, InstallRoute.Dock);
        yield return new Browser("Mac Safari, one touch point", DesktopClassSafari, 1, false, false, InstallRoute.Dock);
        // Add to Dock came with Safari 17: Safari 16 on a Mac has nothing to offer.
        yield return new Browser("Mac Safari 16",
            "Mozilla/5.0 (Macintosh; Intel Mac OS X 10_15_7) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/16.6 Safari/605.1.15",
            0, false, false, InstallRoute.None);

        // Chromium: its own prompt, once the browser has handed one over, and nothing before. Chrome on a Mac carries the
        // Safari and Macintosh tokens, and still gets the prompt.
        yield return new Browser("Android tablet Chrome, prompt kept", AndroidTabletChrome, 5, false, true, InstallRoute.Prompt);
        yield return new Browser("Android tablet Chrome, no prompt yet", AndroidTabletChrome, 5, false, false, InstallRoute.None);
        yield return new Browser("Mac Chrome, prompt kept", MacChrome, 0, false, true, InstallRoute.Prompt);
        yield return new Browser("Mac Chrome, no prompt", MacChrome, 0, false, false, InstallRoute.None);
        yield return new Browser("Mac Firefox",
            "Mozilla/5.0 (Macintosh; Intel Mac OS X 10.15; rv:141.0) Gecko/20100101 Firefox/141.0", 0, false, false, InstallRoute.None);

        // Chrome, Edge and Firefox on an iPad or iPhone add a web app from their Share menu from iOS 16.4, and not before.
        yield return new Browser("Chrome on iPad",
            "Mozilla/5.0 (iPad; CPU OS 18_6 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) CriOS/138.0.7204.101 Mobile/15E148 Safari/604.1",
            5, false, false, InstallRoute.HomeScreen);
        yield return new Browser("Firefox on iPhone",
            "Mozilla/5.0 (iPhone; CPU iPhone OS 18_6 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) FxiOS/141.0 Mobile/15E148 Safari/605.1.15",
            5, false, false, InstallRoute.HomeScreen);
        yield return new Browser("Edge on iPad",
            "Mozilla/5.0 (iPad; CPU OS 18_6 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) EdgiOS/138.0.3351.99 Mobile/15E148 Safari/605.1.15",
            5, false, false, InstallRoute.HomeScreen);
        yield return new Browser("Chrome on iPad, iPadOS 16.3",
            "Mozilla/5.0 (iPad; CPU OS 16_3 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) CriOS/110.0.5481.114 Mobile/15E148 Safari/604.1",
            5, false, false, InstallRoute.None);

        // Other apps on an iPad or iPhone run on Safari's engine and carry its token, but cannot add a web app.
        yield return new Browser("The Google app on iPhone",
            "Mozilla/5.0 (iPhone; CPU iPhone OS 18_6 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) GSA/380.0.762004218 Mobile/15E148 Safari/604.1",
            5, false, false, InstallRoute.None);
        yield return new Browser("DuckDuckGo on a Mac",
            "Mozilla/5.0 (Macintosh; Intel Mac OS X 10_15_7) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/18.6 Safari/605.1.15 Ddg/18.6",
            0, false, false, InstallRoute.None);
        // An in-app webview that carries no Safari token at all.
        yield return new Browser("Facebook's in-app browser on iPhone",
            "Mozilla/5.0 (iPhone; CPU iPhone OS 18_6 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) Mobile/15E148 [FBAN/FBIOS;FBAV/500.0.0.0]",
            5, false, false, InstallRoute.None);
    }

    [TestCaseSource(nameof(Browsers))]
    public void EachBrowserGetsItsInstallRoute(Browser browser)
    {
        PwaProbe probe = new PwaProbe(browser.UserAgent, browser.MaxTouchPoints, browser.Standalone, browser.CanPrompt);
        Assert.That(PwaPlatform.RouteFor(probe), Is.EqualTo(browser.Expected));
    }
}
