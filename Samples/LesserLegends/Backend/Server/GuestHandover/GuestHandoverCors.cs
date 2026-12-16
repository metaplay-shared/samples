using System;

namespace Game.Server.GuestHandover
{
    /// <summary>
    /// Which page origins may read the exchange's answer. The client is served from the environment's CDN and the
    /// exchange answers on the public web API's own host, so every exchange is a cross-origin request.
    /// </summary>
    public static class GuestHandoverCors
    {
        /// <summary>
        /// Whether a page at <paramref name="origin"/> may read the answer of an exchange that arrived at
        /// <paramref name="apiHost"/>: the CDN host beside the API's host, an origin the environment lists, or with
        /// <paramref name="allowLoopback"/>, a loopback page on any port.
        /// </summary>
        public static bool IsAdmitted(Uri origin, string apiHost, Func<Uri, bool> isListed, bool allowLoopback)
        {
            if (origin == null || !(origin.Scheme == Uri.UriSchemeHttps || origin.Scheme == Uri.UriSchemeHttp))
                return false;
            if (allowLoopback && origin.IsLoopback)
                return true;
            if (origin.Scheme == Uri.UriSchemeHttps && origin.IsDefaultPort && CdnHostBeside(apiHost) is string cdnHost
                && string.Equals(origin.Host, cdnHost, StringComparison.OrdinalIgnoreCase))
                return true;
            return isListed(origin);
        }

        /// <summary>
        /// The environment's CDN host for its public web API host: <c>&lt;environment&gt;-assets.&lt;domain&gt;</c> for
        /// <c>&lt;environment&gt;-public.&lt;domain&gt;</c>, the SDK's naming for both. Null for a host not named so.
        /// The host comes from the request, but a browser always sends the host it called, so a page can only ever be
        /// admitted by the API host it really called.
        /// </summary>
        public static string CdnHostBeside(string apiHost)
        {
            if (string.IsNullOrEmpty(apiHost))
                return null;
            int dot = apiHost.IndexOf('.');
            const string publicSuffix = "-public";
            if (dot <= publicSuffix.Length || !apiHost.Substring(0, dot).EndsWith(publicSuffix, StringComparison.OrdinalIgnoreCase))
                return null;
            return apiHost.Substring(0, dot - publicSuffix.Length) + "-assets" + apiHost.Substring(dot);
        }
    }
}
