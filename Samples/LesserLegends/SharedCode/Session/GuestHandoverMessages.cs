using Metaplay.Core;
using Metaplay.Core.Message;
using Metaplay.Core.Model;

namespace Game.Logic
{
    /// <summary>
    /// Ask the server to park this device's guest credential under a fresh single-use handover code, for an installed
    /// web app to exchange on its first launch (docs/design/installed-web-app.md). Sent over the session, so the server knows which
    /// player the session runs as. The server answers with <see cref="GuestHandoverMintResponse"/>.
    /// </summary>
    [MetaSerializableDerived(RequestCodes.GuestHandoverMintRequest)]
    public class GuestHandoverMintRequest : MetaRequest
    {
        /// <summary>The device id of the credential the client keeps, which the server authenticates.</summary>
        public string DeviceId     { get; private set; }
        /// <summary>The auth token of the same credential. Hidden from pretty-printed and JSON logs, as the SDK's login hides it.</summary>
        [Sensitive]
        public string AuthToken    { get; private set; }
        /// <summary>
        /// The code the client's handover cookie carries, or null. The server deletes it whatever it answers: a new
        /// code replaces it, and a refusal takes it back.
        /// </summary>
        [Sensitive]
        public string ReplacesCode { get; private set; }

        GuestHandoverMintRequest() { }

        public GuestHandoverMintRequest(string deviceId, string authToken, string replacesCode)
        {
            DeviceId     = deviceId;
            AuthToken    = authToken;
            ReplacesCode = replacesCode;
        }
    }

    /// <summary>
    /// The answer to <see cref="GuestHandoverMintRequest"/>: a code and how many seconds it can be exchanged for, or no
    /// code when the server refused. A lifetime rather than an instant, so the client times the code on its own clock.
    /// </summary>
    [MetaSerializableDerived(RequestCodes.GuestHandoverMintResponse)]
    public class GuestHandoverMintResponse : MetaResponse
    {
        /// <summary>
        /// The handover code, or null when the server refused to park the credential. Whoever holds it can trade it for the
        /// credential, so logs hide it.
        /// </summary>
        [Sensitive]
        public string Code            { get; private set; }
        /// <summary>How many seconds the code can be exchanged for. Zero with no code.</summary>
        public int    LifetimeSeconds { get; private set; }

        GuestHandoverMintResponse() { }

        public GuestHandoverMintResponse(string code, int lifetimeSeconds)
        {
            Code            = code;
            LifetimeSeconds = lifetimeSeconds;
        }

        public static GuestHandoverMintResponse Refused => new GuestHandoverMintResponse(null, 0);
    }
}
