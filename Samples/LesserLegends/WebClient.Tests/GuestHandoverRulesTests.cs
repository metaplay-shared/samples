using System.Net;
using WebClient.Services;

namespace WebClient.Tests;

/// <summary>
/// The guest handover's decisions in the client (docs/design/installed-web-app.md): where a tab arms, when it replaces its code, when an
/// installed app exchanges one, and what the server's answer says. A wrong one either never carries a guest over, which
/// looks exactly like an ordinary new guest, or spends the code in the tab that armed it.
/// </summary>
[TestFixture]
public class GuestHandoverRulesTests
{
    static readonly Uri Cdn       = new Uri("https://lesser-legends-assets.p1.metaplay.io/");
    static readonly Uri Localhost = new Uri("http://localhost:5290/");
    static readonly Uri Lan       = new Uri("http://192.168.1.10:5290/");

    [Test]
    public void ACookieNeedsAnHttpsOrLoopbackPage()
    {
        Assert.That(GuestHandoverRules.CanCarryCookie(Cdn), "an HTTPS page");
        Assert.That(GuestHandoverRules.CanCarryCookie(Localhost), "localhost");
        Assert.That(GuestHandoverRules.CanCarryCookie(new Uri("http://127.0.0.1:5290/")), "127.0.0.1");
        Assert.That(GuestHandoverRules.CanCarryCookie(new Uri("http://[::1]:5290/")), "IPv6 loopback");
        Assert.That(GuestHandoverRules.CanCarryCookie(Lan), Is.False, "a LAN address over plain HTTP");
        Assert.That(GuestHandoverRules.CanCarryCookie(new Uri("http://example.com/")), Is.False, "a host over plain HTTP");
    }

    [TestCase(InstallRoute.HomeScreen, true)]
    [TestCase(InstallRoute.Dock, true)]
    [TestCase(InstallRoute.Prompt, false, TestName = "Chromium, whose installed app shares the browser's storage")]
    [TestCase(InstallRoute.Installed, false)]
    [TestCase(InstallRoute.None, false)]
    public void ATabArmsOnlyWhereSafariCanInstallIt(InstallRoute route, bool arms)
    {
        Assert.That(GuestHandoverRules.ShouldArm(route, Cdn), Is.EqualTo(arms));
        Assert.That(GuestHandoverRules.ShouldArm(route, Lan), Is.False, "a page that cannot keep the cookie");
    }

    [Test]
    public void ATabReplacesItsCodeOnlyWhenItRunsOut()
    {
        DateTime now   = new DateTime(2026, 12, 5, 12, 0, 0, DateTimeKind.Utc);
        DateTime renew = GuestHandoverRules.RenewAfter(now, TimeSpan.FromMinutes(30));

        Assert.That(GuestHandoverRules.NeedsNewCode(null, null, "Player:a", now, deliberate: false), "no code held");
        Assert.That(GuestHandoverRules.NeedsNewCode(renew, "Player:a", "Player:a", now, deliberate: false), Is.False, "a fresh code");
        Assert.That(GuestHandoverRules.NeedsNewCode(renew, "Player:a", "Player:a", now + TimeSpan.FromMinutes(15), deliberate: false), Is.False,
            "a code with half its lifetime left");
        Assert.That(GuestHandoverRules.NeedsNewCode(renew, "Player:a", "Player:a", now + TimeSpan.FromMinutes(16), deliberate: false),
            "a code with less than half its lifetime left");
        Assert.That(GuestHandoverRules.NeedsNewCode(renew, "Player:a", "Player:b", now, deliberate: false), "a code held for another player");
        Assert.That(GuestHandoverRules.NeedsNewCode(renew, "Player:a", "Player:a", now, deliberate: true),
            "opening the install instructions, after which an earlier install may have spent the code");
    }

    [Test]
    public void TheInstructionsPromiseOnlyALiveCode()
    {
        DateTime now      = new DateTime(2026, 12, 5, 12, 0, 0, DateTimeKind.Utc);
        TimeSpan lifetime = TimeSpan.FromMinutes(30);
        DateTime until    = now + lifetime;

        Assert.That(GuestHandoverRules.TimeLeft(until, now), Is.EqualTo(lifetime), "a code just minted");
        Assert.That(GuestHandoverRules.TimeLeft(until, until - TimeSpan.FromMinutes(1)), Is.EqualTo(TimeSpan.FromMinutes(1)), "a code about to expire");
        Assert.That(GuestHandoverRules.TimeLeft(until, until), Is.Null, "a code at its expiry, which the server refuses");
        Assert.That(GuestHandoverRules.TimeLeft(until, until + TimeSpan.FromMinutes(1)), Is.Null, "an expired code");
        Assert.That(GuestHandoverRules.TimeLeft(null, now), Is.Null, "no code armed, a refused mint, or one whose answer was lost");
    }

    [Test]
    public void OnlyAnInstalledAppExchanges()
    {
        Assert.That(GuestHandoverRules.ShouldExchange(InstallRoute.Installed, Cdn, "ABC"), "a first launch");
        Assert.That(GuestHandoverRules.ShouldExchange(InstallRoute.HomeScreen, Cdn, "ABC"), Is.False, "the tab that armed the code");
        Assert.That(GuestHandoverRules.ShouldExchange(InstallRoute.Installed, Cdn, null), Is.False, "no cookie");
        Assert.That(GuestHandoverRules.ShouldExchange(InstallRoute.Installed, Lan, "ABC"), Is.False, "a page that cannot keep the cookie");
    }

    [Test]
    public void TheCookieIsHostOnlySecureAndLivesAsLongAsTheCode()
    {
        Assert.That(GuestHandoverRules.CookieFor("0123ABCD", 1800),
            Is.EqualTo("__Host-ll-handover=0123ABCD; Max-Age=1800; Path=/; Secure; SameSite=Lax"));
        Assert.That(GuestHandoverRules.ClearingCookie, Does.Contain("Max-Age=0"));
        Assert.That(GuestHandoverRules.ClearingCookie, Does.Not.Contain("Domain"));
    }

    [Test]
    public void TheExchangeGoesToThePublicWebApi()
    {
        Assert.That(GuestHandoverRules.ExchangeUrl("https://lesser-legends-public.p1.metaplay.io", Cdn, null)!.ToString(),
            Is.EqualTo("https://lesser-legends-public.p1.metaplay.io/guest-handover/exchange"));
        Assert.That(GuestHandoverRules.ExchangeUrl("http://localhost:5560/", Localhost, 41000)!.ToString(),
            Is.EqualTo("http://localhost:41000/guest-handover/exchange"), "a local page naming the API's port");
        Assert.That(GuestHandoverRules.ExchangeUrl("https://lesser-legends-public.p1.metaplay.io", Cdn, 41000)!.ToString(),
            Is.EqualTo("https://lesser-legends-public.p1.metaplay.io/guest-handover/exchange"), "a deployed page ignores the port");
        Assert.That(GuestHandoverRules.ExchangeUrl("https://lan-public.example", new Uri("https://192.168.1.20/"), 41000)!.ToString(),
            Is.EqualTo("https://lan-public.example/guest-handover/exchange"), "a page on a LAN address ignores the port");
        Assert.That(GuestHandoverRules.ExchangeUrl(null, Cdn, null), Is.Null, "no public web API");
    }

    [TestCase(HttpStatusCode.OK, HandoverOutcome.Adopted)]
    [TestCase(HttpStatusCode.NotFound, HandoverOutcome.NoCode)]
    [TestCase(HttpStatusCode.BadRequest, HandoverOutcome.NoCode)]
    [TestCase(HttpStatusCode.RequestTimeout, HandoverOutcome.NoAnswer)]
    [TestCase(HttpStatusCode.TooManyRequests, HandoverOutcome.NoAnswer)]
    [TestCase(HttpStatusCode.InternalServerError, HandoverOutcome.NoAnswer)]
    [TestCase(HttpStatusCode.BadGateway, HandoverOutcome.NoAnswer)]
    public void WhatAnAnswerSaysAboutTheCode(HttpStatusCode status, HandoverOutcome answer)
    {
        Assert.That(GuestHandoverRules.AnswerOf(status), Is.EqualTo(answer));
    }
}
