using Metaplay.Cloud.RuntimeOptions;
using Metaplay.Cloud.Utility;
using Metaplay.Core;
using System;

namespace Game.Server.GuestHandover
{
    /// <summary>
    /// Options for the guest handover into an installed web app (docs/design/installed-web-app.md): whether it runs, how long a code
    /// lives, how often expired codes are deleted, and which page origins may read the exchange's answer.
    /// </summary>
    [RuntimeOptions("GuestHandover", isStatic: false, "Options for carrying a guest from a browser tab into the installed web app.")]
    public class GuestHandoverOptions : RuntimeOptionsBase
    {
        [MetaDescription("Whether codes are minted and exchanged. When false, a mint is refused and the exchange answers 404. The sweeper runs either way.")]
        public bool Enabled { get; private set; } = true;

        [MetaDescription("How long a code can be exchanged, and how long the cookie that carries it lives. It covers adding the game to the home screen and opening it, not a player who returns days later. The cookie rides on every request the page makes to its own host while it lives, so keep it short.")]
        public TimeSpan CodeLifetime { get; private set; } = TimeSpan.FromMinutes(30);

        [MetaDescription("How often expired codes are deleted from the database. Read when the sweeper starts. Values below a second are raised to a second.")]
        public TimeSpan SweepInterval { get; private set; } = TimeSpan.FromMinutes(15);

        [MetaDescription("Page origins, beside the default one, that may read the exchange's answer, as 'https://host/'. The default admits the CDN host next to the public web API's own host ('<environment>-assets.<domain>' for '<environment>-public.<domain>'), which is where 'metaplay deploy webclient' puts the client.")]
        public UrlWhitelist AllowedOrigins { get; private set; } = UrlWhitelist.DenyAll;

        [MetaDescription("Whether a page on a loopback address (localhost, 127.0.0.1, [::1]) on any port may read the exchange's answer. On in local development, where the dev client and the browser tests' stacks run, and off elsewhere.")]
        public bool AllowLoopbackOrigins { get; private set; } = IsLocalEnvironment;
    }
}
