using Metaplay.Cloud.RuntimeOptions;
using Metaplay.Server.PublicWebApi;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Primitives;
using System;
using System.IO;
using System.Text;
using System.Threading.Tasks;

namespace Game.Server.GuestHandover
{
    /// <summary>
    /// The exchange half of the guest handover (docs/design/installed-web-app.md): an installed web app's first launch trades the code
    /// its cookie carried for the guest credential parked under it. The mint half runs over the session
    /// (<see cref="SessionActor"/>).
    ///
    /// <para>
    /// The code arrives as the request's plain-text body, which keeps the request CORS-simple: the browser sends it
    /// without a preflight, so the boot that waits on it pays one round trip, not two. Who may call the endpoint is not
    /// a question CORS answers here: the code is the authority, and whoever holds it can trade it. CORS decides only
    /// which pages may read the answer, so the grant names the page origins the client is served from.
    /// </para>
    /// </summary>
    [Route("guest-handover")]
    public class GuestHandoverController : PublicWebApiController
    {
        /// <summary>The most of the body that is read. A code is 32 characters, so anything longer is no code.</summary>
        const int MaxBodyChars = 64;

        [HttpPost("exchange")]
        public async Task<IActionResult> Exchange()
        {
            GuestHandoverOptions options = RuntimeOptionsRegistry.Instance.GetCurrent<GuestHandoverOptions>();
            GrantReadingTheAnswer(options);

            // A body that is not the plain text of a code is answered as an unknown code.
            string code = await ReadBodyAsync();
            GuestHandoverCredential credential = options.Enabled && code != null ? await GuestHandovers.InDatabase().ExchangeAsync(code) : null;
            if (credential == null)
                return NotFound();

            // The answer is a credential, so nothing between here and the page may keep a copy.
            Response.Headers.CacheControl = "no-store";
            return Ok(new { deviceId = credential.DeviceId, authToken = credential.AuthToken, playerId = credential.PlayerId });
        }

        async Task<string> ReadBodyAsync()
        {
            using StreamReader reader = new StreamReader(Request.Body, Encoding.UTF8);
            char[] buffer = new char[MaxBodyChars + 1];
            int    read   = await reader.ReadBlockAsync(buffer, 0, buffer.Length);
            return read <= MaxBodyChars ? new string(buffer, 0, read).Trim() : null;
        }

        /// <summary>
        /// Let the page read the answer, when its origin is admitted (<see cref="GuestHandoverCors.IsAdmitted"/>). The
        /// origin is echoed as the browser sent it, never as a wildcard, and no <c>Access-Control-Allow-Credentials</c>
        /// is sent: the request needs no cookie, and the page sends none.
        /// </summary>
        void GrantReadingTheAnswer(GuestHandoverOptions options)
        {
            Response.Headers.Vary = "Origin";
            if (!Request.Headers.TryGetValue("Origin", out StringValues origins) || origins.Count != 1)
                return;
            if (!Uri.TryCreate(origins[0], UriKind.Absolute, out Uri origin))
                return;
            if (GuestHandoverCors.IsAdmitted(origin, Request.Host.Host, options.AllowedOrigins.IsAllowed, options.AllowLoopbackOrigins))
                Response.Headers.AccessControlAllowOrigin = origins[0];
        }
    }
}
