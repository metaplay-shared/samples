using Game.Logic;
using Game.Server.GuestHandover;
using Metaplay.Cloud;
using Metaplay.Core;
using Metaplay.Server.Authentication;
using NUnit.Framework;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Game.Server.Tests
{
    /// <summary>
    /// The rules of the guest handover's codes (docs/design/installed-web-app.md): a code carries only its own session's player, is
    /// exchanged once, expires, and is replaced by the next one its client mints. Run against a store with the
    /// database's semantics, on a clock the test moves.
    /// </summary>
    [TestFixture]
    public class GuestHandoverTests
    {
        /// <summary>The database's semantics: a key lookup, and a delete that says whether it removed a row.</summary>
        sealed class MemoryStore : IGuestHandoverStore
        {
            public readonly Dictionary<string, PersistedGuestHandover> Rows = new Dictionary<string, PersistedGuestHandover>();

            public Task InsertAsync(PersistedGuestHandover handover)
            {
                Rows.Add(handover.Code, handover);
                return Task.CompletedTask;
            }

            public Task<PersistedGuestHandover> TryGetAsync(string code) => Task.FromResult(Rows.GetValueOrDefault(code));
            public Task<bool> RemoveAsync(string code) => Task.FromResult(Rows.Remove(code));

            public Task RemoveForPlayerAsync(string playerId)
            {
                foreach (string code in Rows.Where(row => row.Value.PlayerId == playerId).Select(row => row.Key).ToList())
                    Rows.Remove(code);
                return Task.CompletedTask;
            }
        }

        static readonly EntityId Player      = EntityId.Create(EntityKindCore.Player, 1);
        static readonly EntityId OtherPlayer = EntityId.Create(EntityKindCore.Player, 2);
        static readonly TimeSpan Lifetime    = TimeSpan.FromMinutes(30);

        MemoryStore    _store;
        DateTime       _now;
        GuestHandovers _handovers;

        [SetUp]
        public void SetUp()
        {
            _store     = new MemoryStore();
            _now       = new DateTime(2026, 12, 5, 12, 0, 0, DateTimeKind.Utc);
            _handovers = new GuestHandovers(_store, () => _now);
        }

        Task<string> MintAsync(string replacesCode = null) =>
            _handovers.MintAsync(Player, Player, "device", "token", replacesCode, Lifetime);

        [Test]
        public async Task ACodeIsExchangedOnce_ForTheCredentialItParked()
        {
            string code = await MintAsync();
            Assert.That(GuestHandovers.IsWellFormedCode(code), $"a minted code has a code's shape: {code}");

            GuestHandoverCredential credential = await _handovers.ExchangeAsync(code);
            Assert.That(credential, Is.EqualTo(new GuestHandoverCredential("device", "token", Player.ToString())));
            Assert.That(await _handovers.ExchangeAsync(code), Is.Null, "a second exchange of the same code");
            Assert.That(_store.Rows, Is.Empty, "the exchange deleted the code");
        }

        [Test]
        public async Task ACodeIsLookedUpWhateverItsCase()
        {
            string code = await MintAsync();
            Assert.That(await _handovers.ExchangeAsync(code.ToLowerInvariant()), Is.Not.Null);
        }

        [Test]
        public async Task EachMintIsADifferentCode()
        {
            HashSet<string> codes = new HashSet<string>();
            for (int i = 0; i < 100; i++)
                codes.Add(await MintAsync());
            Assert.That(codes, Has.Count.EqualTo(100));
        }

        [Test]
        public async Task ACodeExpiresAtTheEndOfItsLifetime_AndIsDeletedWhenPresented()
        {
            string live = await MintAsync();
            string late = await _handovers.MintAsync(OtherPlayer, OtherPlayer, "device", "token", null, Lifetime);

            _now += Lifetime - TimeSpan.FromSeconds(1);
            Assert.That(await _handovers.ExchangeAsync(live), Is.Not.Null, "a second before it expires");

            _now += TimeSpan.FromSeconds(1);
            Assert.That(await _handovers.ExchangeAsync(late), Is.Null, "at the instant it expires");
            Assert.That(_store.Rows, Is.Empty, "the expired code was deleted");
        }

        [Test]
        public async Task AnUnknownOrMalformedCodeGetsNothing()
        {
            await MintAsync();
            Assert.That(await _handovers.ExchangeAsync(new string('A', GuestHandovers.CodeLength)), Is.Null, "a code never minted");
            Assert.That(await _handovers.ExchangeAsync(null), Is.Null, "no code");
            Assert.That(await _handovers.ExchangeAsync(""), Is.Null, "an empty code");
            Assert.That(await _handovers.ExchangeAsync(new string('G', GuestHandovers.CodeLength)), Is.Null, "a code with a letter past F");
            Assert.That(await _handovers.ExchangeAsync(new string('A', GuestHandovers.CodeLength + 1)), Is.Null, "a code too long");
            Assert.That(_store.Rows, Has.Count.EqualTo(1), "the minted code is untouched");
        }

        [Test]
        public async Task ANewCodeReplacesTheOneItsClientHeld()
        {
            string first  = await MintAsync();
            string second = await MintAsync(replacesCode: first);

            Assert.That(await _handovers.ExchangeAsync(first), Is.Null, "the replaced code");
            Assert.That(await _handovers.ExchangeAsync(second), Is.Not.Null, "the new code");
        }

        [Test]
        public async Task ANewCodeReplacesEveryCodeItsPlayerHeld_EvenOnesItDoesNotName()
        {
            string first  = await MintAsync();
            string second = await MintAsync();

            Assert.That(await _handovers.ExchangeAsync(first), Is.Null, "the code the mint did not name");
            Assert.That(await _handovers.ExchangeAsync(second), Is.Not.Null, "the new code");
        }

        [Test]
        public async Task ACredentialOfAnotherPlayerIsRefused_AndTheHeldCodeTakenBack()
        {
            string held = await MintAsync();

            string refused = await _handovers.MintAsync(Player, OtherPlayer, "device", "token", held, Lifetime);
            Assert.That(refused, Is.Null, "a credential that authenticates as another player");
            Assert.That(await _handovers.MintAsync(Player, EntityId.None, "device", "token", null, Lifetime), Is.Null,
                "a credential that did not authenticate");
            Assert.That(_store.Rows, Is.Empty, "the refusal took back the code the client held, and parked nothing");
        }

        [Test]
        public async Task NothingIsParkedWithNoLifetime()
        {
            Assert.That(await _handovers.MintAsync(Player, Player, "device", "token", null, TimeSpan.Zero), Is.Null);
            Assert.That(_store.Rows, Is.Empty);
        }

        static readonly IMetaLogger Log = MetaLogger.ForContext<GuestHandoverTests>();

        Task<GuestHandoverMintResponse> MintForSessionAsync(Func<string, string, Task<EntityId>> authenticate, string replacesCode = null, bool enabled = true, TimeSpan? lifetime = null) =>
            _handovers.MintForSessionAsync(Player, new GuestHandoverMintRequest("device", "token", replacesCode), enabled, lifetime ?? Lifetime, authenticate, Log);

        static Task<EntityId> AuthenticatesAs(EntityId player) => Task.FromResult(player);

        [Test]
        public async Task ASessionMintsOnlyForACredentialThatAuthenticatesAsItsPlayer()
        {
            GuestHandoverMintResponse minted = await MintForSessionAsync((_, _) => AuthenticatesAs(Player));
            Assert.That(minted.LifetimeSeconds, Is.EqualTo((int)Lifetime.TotalSeconds));
            Assert.That(await _handovers.ExchangeAsync(minted.Code), Is.Not.Null, "the minted code");

            string held = (await MintForSessionAsync((_, _) => AuthenticatesAs(Player))).Code;
            Assert.That((await MintForSessionAsync((_, _) => AuthenticatesAs(OtherPlayer), held)).Code, Is.Null, "another player's credential");
            Assert.That((await MintForSessionAsync((_, _) => throw new AuthenticationError("bad token"))).Code, Is.Null, "a credential that does not authenticate");
            Assert.That(_store.Rows, Is.Empty, "the refusal took back the held code");
        }

        [Test]
        public async Task ADisabledHandoverRefuses_WithoutAuthenticating_AndTakesBackTheHeldCode()
        {
            string held = await MintAsync();
            GuestHandoverMintResponse refused = await MintForSessionAsync((_, _) => throw new InvalidOperationException("authenticated"), held, enabled: false);
            Assert.That(refused.Code, Is.Null);
            Assert.That(_store.Rows, Is.Empty);
        }

        [Test]
        public async Task NoLifetimeRefuses_WithoutAuthenticating()
        {
            GuestHandoverMintResponse refused = await MintForSessionAsync((_, _) => throw new InvalidOperationException("authenticated"), lifetime: TimeSpan.Zero);
            Assert.That(refused.Code, Is.Null);
        }

        [Test]
        public async Task AFailingMintIsRefused_NotThrown()
        {
            GuestHandoverMintResponse refused = await MintForSessionAsync((_, _) => throw new InvalidOperationException("database down"));
            Assert.That(refused.Code, Is.Null);
            Assert.That(refused.LifetimeSeconds, Is.Zero);
        }

        [Test]
        public async Task ALifetimeUnderASecondIsAnsweredAsOneSecond()
        {
            GuestHandoverMintResponse minted = await MintForSessionAsync((_, _) => AuthenticatesAs(Player), lifetime: TimeSpan.FromMilliseconds(300));
            Assert.That(minted.LifetimeSeconds, Is.EqualTo(1));
        }

        [TestCase("https://lesser-legends-assets.p1.metaplay.io", "lesser-legends-public.p1.metaplay.io", false, true, TestName = "The CDN beside the API")]
        [TestCase("https://LESSER-LEGENDS-ASSETS.p1.metaplay.io", "lesser-legends-public.p1.metaplay.io", false, true, TestName = "The CDN beside the API, in capitals")]
        [TestCase("http://lesser-legends-assets.p1.metaplay.io", "lesser-legends-public.p1.metaplay.io", false, false, TestName = "The CDN's host over plain HTTP")]
        [TestCase("https://lesser-legends-assets.p1.metaplay.io:8443", "lesser-legends-public.p1.metaplay.io", false, false, TestName = "The CDN's host on another port")]
        [TestCase("https://other-assets.p1.metaplay.io", "lesser-legends-public.p1.metaplay.io", false, false, TestName = "Another environment's CDN")]
        [TestCase("https://lesser-legends-assets.p1.metaplay.io", "lesser-legends.p1.metaplay.io", false, false, TestName = "An API host not named -public")]
        [TestCase("http://localhost:5290", "localhost", true, true, TestName = "localhost, in local development")]
        [TestCase("http://127.0.0.1:41000", "localhost", true, true, TestName = "127.0.0.1, in local development")]
        [TestCase("http://[::1]:41000", "localhost", true, true, TestName = "IPv6 loopback, in local development")]
        [TestCase("http://localhost:5290", "lesser-legends-public.p1.metaplay.io", false, false, TestName = "localhost, in a deployment")]
        [TestCase("http://192.168.1.10:5290", "localhost", true, false, TestName = "A LAN address")]
        [TestCase("https://example.com", "lesser-legends-public.p1.metaplay.io", false, false, TestName = "Any other page")]
        public void ThePagesThatMayReadTheExchange(string origin, string apiHost, bool allowLoopback, bool admitted)
        {
            Assert.That(GuestHandoverCors.IsAdmitted(new Uri(origin), apiHost, _ => false, allowLoopback), Is.EqualTo(admitted));
        }

        [Test]
        public void AListedOriginIsAdmitted()
        {
            Uri origin = new Uri("https://play.example.com");
            Assert.That(GuestHandoverCors.IsAdmitted(origin, "lesser-legends-public.p1.metaplay.io", listed => listed == origin, allowLoopback: false));
        }
    }
}
