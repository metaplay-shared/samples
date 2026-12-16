using Metaplay.Cloud.RuntimeOptions;
using Metaplay.Core;
using System;

namespace Game.Server.SeaChart
{
    [RuntimeOptions("SeaChart", isStatic: false, "How the Sea Chart sends its changes to the clients.")]
    public class SeaChartOptions : RuntimeOptionsBase
    {
        [MetaDescription("How long the chart gathers reports before it sends them to every client as one update. A session that starts gets what has gathered at once, so it finds its own ship.")]
        public TimeSpan FlushInterval { get; private set; } = TimeSpan.FromSeconds(2);

        [MetaDescription("How long a reported ship may stay on the chart without its player's session holding the chart. A ship whose player never arrives, as when the session start was refused, is removed after it.")]
        public TimeSpan SessionWait { get; private set; } = TimeSpan.FromSeconds(30);

        [MetaDescription("How long a client's connection may be closed before its player's ship leaves the chart. The session is kept longer, for the client to resume it, and the ship is back when it does.")]
        public TimeSpan ClientAwayWait { get; private set; } = TimeSpan.FromSeconds(5);

        [MetaDescription("How often an idle chart sends its clock to the clients.")]
        public TimeSpan IdleTickInterval { get; private set; } = TimeSpan.FromSeconds(5);
    }
}
