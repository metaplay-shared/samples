#nullable enable

using System.Globalization;
using System.Net;

namespace WebClient.Services;

/// <summary>What the guest handover last did, in the tab that arms it or the installed app that exchanges it.</summary>
public enum HandoverOutcome
{
    /// <summary>The tab minted a code and wrote it into the cookie.</summary>
    Armed,
    /// <summary>The server refused to mint, and took back the code the tab held.</summary>
    Refused,
    /// <summary>The server handed over a credential, which the app stored. The code is spent.</summary>
    Adopted,
    /// <summary>The server has no such code: never minted, spent or expired. Asking again cannot change that.</summary>
    NoCode,
    /// <summary>No answer about the code: a timeout, a lost connection, or a server error. The code may still be live.</summary>
    NoAnswer,
}

/// <summary>
/// The decisions of the guest handover (docs/design/installed-web-app.md), with no browser in them, so they are unit tests
/// (WebClient.Tests, GuestHandoverRulesTests). <see cref="GuestHandover"/> does the work.
/// </summary>
public static class GuestHandoverRules
{
    /// <summary>
    /// The cookie that carries the code. The <c>__Host-</c> prefix makes the browser refuse it unless it is
    /// <c>Secure</c>, has no <c>Domain</c> and has the path <c>/</c>, so no other host can set or read it.
    /// </summary>
    public const string CookieName = "__Host-ll-handover";

    /// <summary>
    /// The cookie's whole string, for <c>document.cookie</c>. <c>SameSite=Lax</c>: no server reads the cookie, so the
    /// attribute only decides which requests carry it to the CDN, and Lax is what the sibling project's handover uses,
    /// whose copy into the installed app has been seen on a device. <c>Max-Age</c> is the code's lifetime, so the cookie
    /// is gone when the code is, and is a persistent cookie, which an installed app keeps more reliably than a session
    /// cookie.
    /// </summary>
    public static string CookieFor(string code, int maxAgeSeconds) =>
        $"{CookieName}={Uri.EscapeDataString(code)}; Max-Age={maxAgeSeconds.ToString(CultureInfo.InvariantCulture)}; Path=/; Secure; SameSite=Lax";

    /// <summary>The string that deletes the cookie.</summary>
    public static string ClearingCookie => CookieFor("", 0);

    /// <summary>
    /// Whether a page at <paramref name="page"/> can keep a <c>Secure</c> cookie: an HTTPS page, or a page on a loopback
    /// address, which browsers treat as secure. Elsewhere the browser drops the cookie without an error, so nothing is
    /// minted or exchanged there.
    /// </summary>
    public static bool CanCarryCookie(Uri page)
    {
        if (page.Scheme == Uri.UriSchemeHttps)
            return true;
        return page.Scheme == Uri.UriSchemeHttp && page.IsLoopback;
    }

    /// <summary>
    /// Whether a tab arms a handover: Safari, whose installed app gets storage of its own (an iPad, an iPhone, or a Mac's
    /// Add to Dock), on a page that can keep the cookie. Chromium's installed app shares the browser's storage and needs
    /// none, and an installed app has nothing to hand over to.
    /// </summary>
    public static bool ShouldArm(InstallRoute? route, Uri page) =>
        route is InstallRoute.HomeScreen or InstallRoute.Dock && CanCarryCookie(page);

    /// <summary>
    /// Whether the tab mints a new code. A code is replaced only when it is running out: past
    /// <paramref name="renewAfter"/>, half its lifetime, since the tab cannot know when the player installs. A deliberate
    /// arm, such as opening the install instructions, always mints, because an install from this tab may already have
    /// spent the code. A code held for another player than the session's is replaced too.
    /// </summary>
    public static bool NeedsNewCode(DateTime? renewAfter, string? heldFor, string? sessionPlayer, DateTime now, bool deliberate) =>
        deliberate || renewAfter is not DateTime renew || heldFor != sessionPlayer || now > renew;

    /// <summary>
    /// The time the install instructions state for the code the tab armed: what is left of it at <paramref name="now"/>,
    /// and null once it has expired or <paramref name="armedUntil"/> is null, which says the tab holds no code the server
    /// is known to keep. The expiry instant counts as expired, as on the server.
    /// </summary>
    public static TimeSpan? TimeLeft(DateTime? armedUntil, DateTime now) =>
        armedUntil is DateTime until && now < until ? until - now : null;

    /// <summary>When a code that lives for <paramref name="lifetime"/>, minted at <paramref name="now"/>, is replaced.</summary>
    public static DateTime RenewAfter(DateTime now, TimeSpan lifetime) => now + lifetime / 2;

    /// <summary>
    /// Whether an app with no stored credential exchanges a code before its first session: it runs installed, on a page
    /// that can keep the cookie, and the cookie holds a code. An app with a stored credential never exchanges, so the tab
    /// that armed the code never spends it, and an app that already has a guest never loses it.
    /// </summary>
    public static bool ShouldExchange(InstallRoute? route, Uri page, string? code) =>
        route == InstallRoute.Installed && CanCarryCookie(page) && !string.IsNullOrEmpty(code);

    /// <summary>
    /// Where the exchange is sent: the public web API the SDK resolved for this environment. A page on a loopback address
    /// can name the API's port with <c>?publicApiPort=</c>, which the browser tests' stacks need, since they run on free
    /// ports. The API is then reached over plain HTTP on the same loopback host.
    /// </summary>
    public static Uri? ExchangeUrl(string? publicWebApiUrl, Uri page, int? publicApiPort)
    {
        if (publicApiPort is int port && page.IsLoopback)
            return new UriBuilder(Uri.UriSchemeHttp, page.Host, port, "guest-handover/exchange").Uri;
        if (string.IsNullOrEmpty(publicWebApiUrl))
            return null;
        return new Uri(new Uri(publicWebApiUrl.TrimEnd('/') + "/"), "guest-handover/exchange");
    }

    /// <summary>
    /// What a response status says about the code, for the outcome the app reports: <see cref="HandoverOutcome.Adopted"/>
    /// for a success, once its credential is stored. A 404 is the server's own word that it has no such code. A server
    /// error, and 408 or 429, which say the request was not processed, say nothing about it.
    /// </summary>
    public static HandoverOutcome AnswerOf(HttpStatusCode status)
    {
        int code = (int)status;
        if (code >= 200 && code < 300)
            return HandoverOutcome.Adopted;
        if (code >= 500 || status == HttpStatusCode.RequestTimeout || status == HttpStatusCode.TooManyRequests)
            return HandoverOutcome.NoAnswer;
        return HandoverOutcome.NoCode;
    }
}
