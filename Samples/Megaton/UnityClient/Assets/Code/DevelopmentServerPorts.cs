using Game.ClientCore;
using Metaplay.Core.Message;
using System;
using System.Collections.Generic;
using UnityEngine;

namespace Game.UnityClient
{
    /// <summary>
    /// Points a development build at a game server on other ports than its environment's, from the command line:
    /// <c>-server-port &lt;port&gt;</c> for the game server and <c>-cdn-port &lt;port&gt;</c> for its CDN, on the
    /// environment's host. A local server started next to another one listens on free ports, as the end-to-end tests'
    /// does. Release builds ignore the command line.
    /// </summary>
    public static class DevelopmentServerPorts
    {
        /// <summary>
        /// Change the server endpoint to the ports on the command line, if it has any. Call it once the SDK is
        /// initialized and before the first connection.
        /// </summary>
        public static void ApplyFromCommandLine()
        {
#if DEBUG
            Dictionary<string, string> switches = CommandLineSwitches.Parse(Environment.GetCommandLineArgs());
            int? serverPort = CommandLineSwitches.ReadPort(switches, "server-port");
            int? cdnPort    = CommandLineSwitches.ReadPort(switches, "cdn-port");
            ServerEndpoint endpoint = MetaplayClient.Connection.Endpoint;
            if ((serverPort == null && cdnPort == null) || endpoint.IsOfflineMode)
                return;

            string cdnBaseUrl = endpoint.CdnBaseUrl;
            if (cdnPort is int port)
                cdnBaseUrl = new UriBuilder(cdnBaseUrl) { Port = port }.Uri.ToString();
            ServerEndpoint changed = new ServerEndpoint(endpoint.ServerHost, serverPort ?? endpoint.ServerPort, endpoint.EnableTls, cdnBaseUrl, endpoint.PublicWebApiUrl, endpoint.BackupGatewaySpecs);
            Debug.Log($"[Megaton] Server ports from the command line: {changed.ServerHost}:{changed.ServerPort}, CDN {changed.CdnBaseUrl}");
            MetaplayClient.ChangeServerEndpoint(changed);
#endif
        }
    }
}
