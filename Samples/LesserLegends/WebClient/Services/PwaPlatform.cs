using System.Globalization;
using System.Text.RegularExpressions;

namespace WebClient.Services;

/// <summary>
/// What the browser says about itself, read in one call by <c>WebClient/scripts/pwa-install.ts</c> (<c>readPlatform</c>). The
/// property names are the module's field names, which JS interop maps by name.
/// </summary>
/// <param name="UserAgent">navigator.userAgent, or "" where the browser gives none.</param>
/// <param name="MaxTouchPoints">navigator.maxTouchPoints: what tells an iPad from the Mac it presents itself as.</param>
/// <param name="Standalone">The page runs as an installed app: a standalone or minimal-ui display mode, iOS's navigator.standalone, or the store app (<c>WebClient/scripts/native-shell.ts</c>).</param>
/// <param name="CanPrompt">The browser handed the page an install prompt to replay (Chromium's beforeinstallprompt).</param>
public sealed record PwaProbe(string UserAgent, int MaxTouchPoints, bool Standalone, bool CanPrompt);

/// <summary>How this browser installs the game, which decides what Install in the home screen's menu does.</summary>
public enum InstallRoute
{
    /// <summary>Nothing to offer: a browser that cannot install the game, or one that installs it only from its own menu.</summary>
    None,
    /// <summary>The game already runs installed. The link is hidden.</summary>
    Installed,
    /// <summary>The browser's own install prompt can be replayed (Chromium).</summary>
    Prompt,
    /// <summary>
    /// An iPad or an iPhone, which has no prompt: the link shows the Share menu, then Add to Home Screen. Safari has it,
    /// and so do Chrome, Edge and Firefox from iOS 16.4.
    /// </summary>
    HomeScreen,
    /// <summary>Safari 17 or later on a Mac, which has no prompt either: the link shows File, then Add to Dock.</summary>
    Dock,
}

/// <summary>
/// Which install route this browser has (docs/design/installed-web-app.md). A pure function of a <see cref="PwaProbe"/>, so the table of
/// real browsers is a unit test with no browser (WebClient.Tests, PwaPlatformTests).
/// </summary>
public static class PwaPlatform
{
    // What an iPhone, and an iPad in its mobile mode, put in the user agent.
    static readonly string[] AppleMobileTokens = { "iPad", "iPhone", "iPod" };

    // Markers of a browser that keeps Safari's token in its user agent but is not Safari. Every iOS browser runs on
    // Safari's engine, and the other desktop engines carry the token too.
    static readonly string[] NotSafariTokens =
    {
        "CriOS",       // Chrome on iOS
        "FxiOS",       // Firefox on iOS
        "EdgiOS",      // Edge on iOS
        "OPiOS",       // Opera on iOS
        "OPT/",        // Opera Touch on iOS
        "GSA/",        // the Google app on iOS
        "DuckDuckGo/", // DuckDuckGo on iOS and on a Mac
        "Ddg/",        // DuckDuckGo on a Mac
        "YaBrowser",   // Yandex Browser on iOS
        "Line/",       // LINE's in-app browser
        "Chrome",      // Chrome, and the browsers built on it, on a desktop or Android
        "Chromium",
        "Edg",         // Edge on a desktop or Android
        "OPR",         // Opera on a desktop or Android
        "Firefox",     // Firefox on a desktop or Android
    };

    // The browsers on an iPad or an iPhone other than Safari that add a web app to the home screen from their Share
    // menu, which iOS 16.4 opened to them.
    static readonly string[] HomeScreenBrowserTokens = { "CriOS", "EdgiOS", "FxiOS" };

    // The iOS version in an iPhone's or a mobile-mode iPad's user agent: "CPU OS 18_6" or "CPU iPhone OS 18_6".
    static readonly Regex IosVersion = new Regex(@"OS (\d+)_(\d+)", RegexOptions.CultureInvariant);

    // Safari's own version, which Safari puts in its user agent: "Version/26.0".
    static readonly Regex SafariVersion = new Regex(@"Version/(\d+)", RegexOptions.CultureInvariant);

    /// <summary>How this browser installs the game. Running installed overrides everything else.</summary>
    public static InstallRoute RouteFor(PwaProbe probe)
    {
        if (probe.Standalone)
            return InstallRoute.Installed;
        if (probe.CanPrompt)
            return InstallRoute.Prompt;
        if (IsAppleMobile(probe) && (IsSafari(probe) || IsHomeScreenBrowser(probe)))
            return InstallRoute.HomeScreen;
        if (IsMacSafari(probe))
            return InstallRoute.Dock;
        return InstallRoute.None;
    }

    /// <summary>
    /// iOS or iPadOS. An iPad in its default mode sends the same user agent as a Mac, so a Mac's user agent counts as an
    /// iPad only when the browser reports more than one touch point, which a Mac does not.
    /// </summary>
    static bool IsAppleMobile(PwaProbe probe) =>
        ContainsAny(probe.UserAgent, AppleMobileTokens) || (Contains(probe.UserAgent, "Macintosh") && probe.MaxTouchPoints > 1);

    /// <summary>Safari itself, not another browser on Safari's engine.</summary>
    static bool IsSafari(PwaProbe probe) =>
        Contains(probe.UserAgent, "Safari") && !ContainsAny(probe.UserAgent, NotSafariTokens);

    /// <summary>
    /// Chrome, Edge or Firefox on iOS 16.4 or later. A user agent without an iOS version, as an iPad sends in its
    /// desktop-class mode, comes from iPadOS 13 or later, and is taken to be recent enough.
    /// </summary>
    static bool IsHomeScreenBrowser(PwaProbe probe)
    {
        if (!ContainsAny(probe.UserAgent, HomeScreenBrowserTokens))
            return false;
        Match version = IosVersion.Match(probe.UserAgent);
        if (!version.Success)
            return true;
        int major = int.Parse(version.Groups[1].Value, CultureInfo.InvariantCulture);
        int minor = int.Parse(version.Groups[2].Value, CultureInfo.InvariantCulture);
        return major > 16 || (major == 16 && minor >= 4);
    }

    /// <summary>
    /// Safari 17 or later on a Mac, the first with Add to Dock. An iPad matches too, so <see cref="RouteFor"/> asks about
    /// an iPad first.
    /// </summary>
    static bool IsMacSafari(PwaProbe probe)
    {
        if (!Contains(probe.UserAgent, "Macintosh") || !IsSafari(probe))
            return false;
        Match version = SafariVersion.Match(probe.UserAgent);
        return version.Success && int.Parse(version.Groups[1].Value, CultureInfo.InvariantCulture) >= 17;
    }

    static bool Contains(string value, string token) => value != null && value.Contains(token, StringComparison.Ordinal);

    static bool ContainsAny(string value, string[] tokens)
    {
        foreach (string token in tokens)
        {
            if (Contains(value, token))
                return true;
        }
        return false;
    }
}
