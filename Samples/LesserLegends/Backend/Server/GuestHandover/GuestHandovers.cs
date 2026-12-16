using Dapper;
using Game.Logic;
using Metaplay.Cloud.Persistence;
using Metaplay.Core;
using Metaplay.Server.Authentication;
using System;
using System.Linq;
using System.Security.Cryptography;
using System.Threading.Tasks;

namespace Game.Server.GuestHandover
{
    /// <summary>Where handover codes are kept. The database in the server, a dictionary in the unit tests.</summary>
    public interface IGuestHandoverStore
    {
        Task InsertAsync(PersistedGuestHandover handover);

        /// <summary>The row under <paramref name="code"/>, or null.</summary>
        Task<PersistedGuestHandover> TryGetAsync(string code);

        /// <summary>Delete the row under <paramref name="code"/>. False when there was none, such as when another request deleted it first.</summary>
        Task<bool> RemoveAsync(string code);

        /// <summary>Delete every row parked for <paramref name="playerId"/>.</summary>
        Task RemoveForPlayerAsync(string playerId);
    }

    /// <summary>The handover codes in the game's database, one row each, spread over the shards by code.</summary>
    public sealed class DatabaseGuestHandoverStore : IGuestHandoverStore
    {
        public Task InsertAsync(PersistedGuestHandover handover) => MetaDatabase.Get().InsertAsync(handover);
        public Task<PersistedGuestHandover> TryGetAsync(string code) => MetaDatabase.Get().TryGetAsync<PersistedGuestHandover>(code);
        public Task<bool> RemoveAsync(string code) => MetaDatabase.Get().RemoveAsync<PersistedGuestHandover>(code);

        /// <summary>Rows are spread over the shards by code, so every shard is asked, through the player's index.</summary>
        public Task RemoveForPlayerAsync(string playerId)
        {
            MetaDatabase database = MetaDatabase.Get();
            string       table    = DatabaseTypeRegistry.GetItemSpec<PersistedGuestHandover>().TableName;
            string       query    = $"DELETE FROM {table} WHERE {nameof(PersistedGuestHandover.PlayerId)} = @PlayerId";
            return Task.WhenAll(Enumerable.Range(0, database.NumActiveShards).Select(shard =>
                database.Backend.DapperExecuteAsync(database.Throttle, DatabaseReplica.ReadWrite, table, shard, "RemoveGuestHandoversOfPlayer",
                    conn => conn.ExecuteAsync(query, new { PlayerId = playerId }))));
        }
    }

    /// <summary>The credential an exchange hands over.</summary>
    public sealed record GuestHandoverCredential(string DeviceId, string AuthToken, string PlayerId);

    /// <summary>
    /// The rules of the guest handover's codes (docs/design/installed-web-app.md). A session mints a code for its own player's
    /// credential, and an installed app exchanges the code for the credential once, before it expires.
    /// <list type="bullet">
    /// <item>A code is 128 random bits, so it cannot be guessed, and it is single use: the exchange deletes it, and only
    /// the request whose delete removed the row gets the credential.</item>
    /// <item>A mint is refused unless the credential authenticates as the player the session runs as.</item>
    /// <item>A mint deletes the code it replaces, whether it succeeds or is refused, so a refusal takes back the code the
    /// client held. A mint that succeeds also deletes every other code of its player, so a player has at most one live
    /// code whatever its clients send.</item>
    /// <item>An expired code is refused and deleted. The boundary counts as expired.</item>
    /// </list>
    /// </summary>
    public sealed class GuestHandovers
    {
        /// <summary>A code's length: 16 bytes as hexadecimal digits.</summary>
        public const int CodeLength = 32;

        readonly IGuestHandoverStore _store;
        readonly Func<DateTime>      _utcNow;

        /// <param name="utcNow">
        /// The wall clock. Not <c>MetaTime</c>, which a developer can move forward: the mint, the exchange and the sweeper
        /// must agree on when a plaintext credential expires.
        /// </param>
        public GuestHandovers(IGuestHandoverStore store, Func<DateTime> utcNow)
        {
            _store  = store;
            _utcNow = utcNow;
        }

        /// <summary>The handovers in the game's database, on the wall clock.</summary>
        public static GuestHandovers InDatabase() => new GuestHandovers(new DatabaseGuestHandoverStore(), () => DateTime.UtcNow);

        /// <summary>
        /// Answer a session's <see cref="GuestHandoverMintRequest"/>: park the credential it carries under a new code if
        /// <paramref name="authenticate"/> finds it is <paramref name="sessionPlayer"/>'s. The session is the one place that
        /// knows both who the client is and which credential it holds. Refused when <paramref name="enabled"/> is false
        /// or <paramref name="lifetime"/> is not positive, when the credential is another player's or does not authenticate, and when anything throws, so a database
        /// error never escapes the session's message handler, which would end the session.
        /// </summary>
        /// <param name="authenticate">The player a device id and auth token authenticate as. Throws <see cref="AuthenticationError"/> when they do not.</param>
        public async Task<GuestHandoverMintResponse> MintForSessionAsync(EntityId sessionPlayer, GuestHandoverMintRequest request, bool enabled, TimeSpan lifetime,
            Func<string, string, Task<EntityId>> authenticate, IMetaLogger log)
        {
            try
            {
                bool     minting          = enabled && lifetime > TimeSpan.Zero;
                EntityId credentialPlayer = EntityId.None;
                if (minting)
                {
                    try
                    {
                        credentialPlayer = await authenticate(request.DeviceId, request.AuthToken);
                    }
                    catch (AuthenticationError)
                    {
                        // Refused below, as a credential of no player. Its message can hold the token, so it is not logged.
                    }
                }

                if (!minting)
                    lifetime = TimeSpan.Zero;
                string code = await MintAsync(sessionPlayer, credentialPlayer, request.DeviceId, request.AuthToken, request.ReplacesCode, lifetime);
                if (code == null)
                {
                    if (minting)
                        log.Warning("Refused a guest handover: the credential authenticates as {CredentialPlayer}, not as this session's player (None when it did not authenticate)", credentialPlayer);
                    return GuestHandoverMintResponse.Refused;
                }
                // Rounded up, so a lifetime under a second is not answered as zero, which the client reads as a refusal.
                return new GuestHandoverMintResponse(code, (int)Math.Min(int.MaxValue, Math.Ceiling(lifetime.TotalSeconds)));
            }
            catch (Exception ex)
            {
                // The exception's message names no token.
                log.Warning("Refused a guest handover: the mint failed with {ExceptionType}: {Message}", ex.GetType().Name, ex.Message);
                return GuestHandoverMintResponse.Refused;
            }
        }

        /// <summary>
        /// Park <paramref name="deviceId"/>'s credential under a new code that lives for <paramref name="lifetime"/>, and
        /// delete <paramref name="replacesCode"/>. Returns the new code, or null when the credential does not belong to
        /// <paramref name="sessionPlayer"/>: <paramref name="credentialPlayer"/> is who it authenticated as, or
        /// <see cref="EntityId.None"/> when it did not authenticate.
        /// </summary>
        public async Task<string> MintAsync(EntityId sessionPlayer, EntityId credentialPlayer, string deviceId, string authToken, string replacesCode, TimeSpan lifetime)
        {
            // Anyone holding a code can exchange it, so deleting the one the caller names takes nothing from anyone else.
            if (IsWellFormedCode(replacesCode))
                await _store.RemoveAsync(Normalize(replacesCode));

            if (!sessionPlayer.IsValid || credentialPlayer != sessionPlayer || lifetime <= TimeSpan.Zero)
                return null;

            await _store.RemoveForPlayerAsync(sessionPlayer.ToString());
            DateTime now  = _utcNow();
            string   code = Convert.ToHexString(RandomNumberGenerator.GetBytes(CodeLength / 2));
            await _store.InsertAsync(new PersistedGuestHandover
            {
                Code      = code,
                DeviceId  = deviceId,
                AuthToken = authToken,
                PlayerId  = sessionPlayer.ToString(),
                CreatedAt = now,
                ExpiresAt = now + lifetime,
            });
            return code;
        }

        /// <summary>
        /// Trade <paramref name="code"/> for the credential it stands for, once. Null for a malformed, unknown, spent or
        /// expired code.
        /// </summary>
        public async Task<GuestHandoverCredential> ExchangeAsync(string code)
        {
            if (!IsWellFormedCode(code))
                return null;
            string key = Normalize(code);

            PersistedGuestHandover handover = await _store.TryGetAsync(key);
            if (handover == null)
                return null;

            // The delete is what makes a code single use: of two requests racing for one code, only one removes the row.
            bool removed = await _store.RemoveAsync(key);
            if (!removed || _utcNow() >= handover.ExpiresAt)
                return null;

            return new GuestHandoverCredential(handover.DeviceId, handover.AuthToken, handover.PlayerId);
        }

        /// <summary>Whether <paramref name="code"/> has the shape of a code: 32 hexadecimal digits.</summary>
        public static bool IsWellFormedCode(string code)
        {
            if (code == null || code.Length != CodeLength)
                return false;
            foreach (char c in code)
            {
                if (!Uri.IsHexDigit(c))
                    return false;
            }
            return true;
        }

        /// <summary>
        /// Codes are minted in upper case. The key comparison's case sensitivity is the database's, so a code is
        /// looked up in the case it was minted in.
        /// </summary>
        static string Normalize(string code) => code.ToUpperInvariant();
    }
}
