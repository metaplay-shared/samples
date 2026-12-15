using System.Diagnostics;
using System.Net;
using System.Net.Sockets;

namespace WebClient.Tests;

/// <summary>
/// A game server that one test fixture starts and controls, for a test that restarts or stops the server, or that
/// needs runtime options no other fixture may have. It listens on free ports, so it runs next to the shared server.
/// While it runs, it is <see cref="Current"/>, and <see cref="E2EStack"/> points pages at it, so the fixture that starts
/// it must be <c>[NonParallelizable]</c>. Under the harness, it gets the shared server's arguments and environment
/// (<c>E2E_SERVER_ARGS</c>, <c>E2E_SERVER_ENV</c>). Its database starts empty and survives restarts.
/// </summary>
public sealed class GameServerProcess : IAsyncDisposable
{
    /// <summary>The server that a running fixture started, or null when none runs.</summary>
    public static GameServerProcess? Current { get; private set; }

    /// <summary>The arguments the harness started the shared server with.</summary>
    static readonly string[] ServerArgs = SettingLines("E2E_SERVER_ARGS");

    /// <summary>The environment variables the harness started the shared server with, as <c>NAME=value</c> lines.</summary>
    static readonly string[] ServerEnvironment = SettingLines("E2E_SERVER_ENV");

    static readonly string OutputDir = E2EStack.Setting("E2E_OUTPUT_DIR") ?? Path.Combine(Path.GetTempPath(), "e2e-owned-server");

    static readonly HttpClient Http = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };

    /// <summary>The port the web client connects to.</summary>
    public string WebSocketPort { get; }

    /// <summary>The port of the server's asset CDN, which serves the game config.</summary>
    public string CdnPort { get; }

    /// <summary>The port of the server's TCP listener for clients, which engine clients connect to.</summary>
    public string ClientTcpPort { get; }

    /// <summary>The query that points a client at this server.</summary>
    public string EndpointQuery => $"wsPort={WebSocketPort}&cdnPort={CdnPort}";

    /// <summary>The file that the server's output goes to. A failed start's exception names it.</summary>
    readonly string _logPath;

    /// <summary>The system HTTP server, for <c>/isReady</c> and <c>/gracefulShutdown</c>.</summary>
    readonly string _systemUrl;

    /// <summary>
    /// Every argument after <c>dotnet run --</c>: the listeners, the database, the harness's arguments and the options
    /// that <see cref="StartAsync"/> took, in that order, so the options win.
    /// </summary>
    readonly string[] _args;

    /// <summary>The writer for the log file, shared by every start of this server.</summary>
    readonly StreamWriter _log;

    Process? _process;

    GameServerProcess(string[] options)
    {
        // Each listener gets a different port, as the harness's allocate_ports gives them: the system can hand out a
        // port again once its probe socket is closed.
        HashSet<int> taken = new HashSet<int>();
        int FreePort(ProtocolType protocol = ProtocolType.Tcp)
        {
            int port;
            do port = FindFreePort(protocol); while (!taken.Add(port));
            return port;
        }

        int webSocketPort = FreePort();
        int cdnPort       = FreePort();
        int clientTcpPort = FreePort();
        int systemPort    = FreePort();
        WebSocketPort = webSocketPort.ToString();
        CdnPort       = cdnPort.ToString();
        ClientTcpPort = clientTcpPort.ToString();
        _systemUrl    = $"http://127.0.0.1:{systemPort}";

        string name        = $"owned-server-{webSocketPort}";
        string databaseDir = Path.Combine(OutputDir, name + "-db");
        _logPath           = Path.Combine(OutputDir, name + ".log");

        if (Directory.Exists(databaseDir))
            Directory.Delete(databaseDir, recursive: true);
        Directory.CreateDirectory(databaseDir);

        // The same listeners as the harness's shared server (run_e2e.py, server_port_args).
        string[] listeners =
        {
            $"--WebSockets:ListenPorts:0={webSocketPort}",
            $"--System:ClientPorts:0={clientTcpPort}",
            $"--CdnEmulator:ListenPort={cdnPort}",
            $"--AdminApi:ListenPort={FreePort()}",
            $"--PublicWebApi:ListenPort={FreePort()}",
            $"--Clustering:RemotingPort={FreePort()}",
            $"--Environment:MetricPort={FreePort()}",
            $"--DirectTransport:PublicUdpPort={FreePort(ProtocolType.Udp)}",
            "--Environment:EnableSystemHttpServer=true",
            $"--Environment:SystemHttpPort={systemPort}",
            // A local server polls standard input for console shortcuts, and with redirected input the poll can block,
            // after which the server never handles a shutdown request.
            "--Environment:EnableKeyboardInput=false",
        };
        _args = listeners
            .Append($"--Database:SqliteDirectory={databaseDir}")
            .Concat(ServerArgs)
            .Concat(options.Select(option => $"--{option}"))
            .ToArray();

        // The output is read into a file because a full, unread pipe would block the server's console writes.
        _log = new StreamWriter(_logPath, append: false) { AutoFlush = true };
    }

    bool IsRunning => _process != null && !_process.HasExited;

    /// <summary>
    /// Start a server with an empty database, wait until it is ready, and make it <see cref="Current"/>.
    /// <para>
    /// <paramref name="options"/> are runtime options for this server only, such as
    /// <c>Session:SessionLingerDuration=00:00:00</c>, without the leading dashes. They come last on the command line,
    /// so they win over the harness's arguments and over every options file. Every later start keeps them.
    /// </para>
    /// </summary>
    public static async Task<GameServerProcess> StartAsync(params string[] options)
    {
        if (Current != null)
            throw new InvalidOperationException("A fixture's own game server is already running. A fixture that starts one must be [NonParallelizable].");

        // Another process can take a port between the probe and the server's bind, so a failed start is retried on fresh
        // ports, as the harness retries its own bring-up.
        for (int attempt = 1; ; attempt++)
        {
            GameServerProcess server = new GameServerProcess(options);
            Current = server;
            try
            {
                await server.StartAgainAsync();
                return server;
            }
            catch (InvalidOperationException) when (attempt < 3)
            {
                await server.DisposeAsync();
            }
            catch
            {
                // The fixture gets no handle to dispose if the start fails.
                await server.DisposeAsync();
                throw;
            }
        }
    }

    /// <summary>Stop the server gracefully and start it again on the same database, as a deploy does.</summary>
    public async Task RestartAsync()
    {
        await StopAsync();
        await StartAgainAsync();
    }

    /// <summary>Start the stopped server again on the same ports and database, and wait until it is ready.</summary>
    public async Task StartAgainAsync()
    {
        if (IsRunning)
            return;

        // --no-build, because the harness or the developer built the server. --no-launch-profile, so that a profile in
        // launchSettings.json cannot override the ports. The working directory is the test assembly's output
        // directory, WebClient.Tests/bin/Debug/net10.0, four levels below the sample's root.
        ProcessStartInfo info = new ProcessStartInfo("dotnet")
        {
            UseShellExecute        = false,
            RedirectStandardInput  = true,
            RedirectStandardOutput = true,
            RedirectStandardError  = true,
        };
        foreach (string arg in new[] { "run", "--no-build", "--no-launch-profile", "--project", "../../../../Backend/Server", "--" }.Concat(_args))
            info.ArgumentList.Add(arg);

        foreach (string line in ServerEnvironment)
        {
            int equals = line.IndexOf('=');
            if (equals > 0)
                info.Environment[line.Substring(0, equals)] = line.Substring(equals + 1);
        }

        _process?.Dispose();
        _process = Process.Start(info) ?? throw new InvalidOperationException("Could not start the game server");
        _process.OutputDataReceived += (_, line) => { if (line.Data != null) lock (_log) _log.WriteLine(line.Data); };
        _process.ErrorDataReceived  += (_, line) => { if (line.Data != null) lock (_log) _log.WriteLine(line.Data); };
        _process.BeginOutputReadLine();
        _process.BeginErrorReadLine();

        await WaitUntilReadyAsync(TimeSpan.FromMinutes(2));
    }

    /// <summary>
    /// Stop the server gracefully, as a deploy does, so that it saves its state. The request goes to
    /// <c>/gracefulShutdown</c> on the system HTTP server, which works on every platform. A server that has not exited
    /// within 60 s is killed.
    /// </summary>
    public async Task StopAsync()
    {
        if (!IsRunning)
            return;

        // A failed or timed-out request is only logged, because the wait below kills a server that does not exit.
        try
        {
            using HttpResponseMessage response = await Http.PostAsync($"{_systemUrl}/gracefulShutdown", content: null);
            response.EnsureSuccessStatusCode();
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            TestContext.Out.WriteLine($"The shutdown request failed ({ex.Message}). Waiting for the game server to exit before killing it.");
        }

        using (CancellationTokenSource drain = new CancellationTokenSource(TimeSpan.FromSeconds(60)))
        {
            try
            {
                await _process!.WaitForExitAsync(drain.Token);
            }
            catch (OperationCanceledException)
            {
                TestContext.Out.WriteLine("The game server did not exit within 60 s of a graceful shutdown. Killing it.");
                _process!.Kill(entireProcessTree: true);
                await _process.WaitForExitAsync();
            }
        }
    }

    async Task WaitUntilReadyAsync(TimeSpan timeout)
    {
        DateTime deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            if (!IsRunning)
                throw new InvalidOperationException($"The game server exited while starting. Its output is in {_logPath}");

            try
            {
                using HttpResponseMessage response = await Http.GetAsync($"{_systemUrl}/isReady");
                if (response.IsSuccessStatusCode)
                    return;
            }
            catch (Exception)
            {
                // Not listening yet.
            }

            await Task.Delay(100);
        }

        throw new TimeoutException($"The game server did not report ready within {timeout}. Its output is in {_logPath}");
    }

    /// <summary>
    /// A port that is free on every interface, as the harness picks them: the CDN emulator listens on all interfaces,
    /// so a port that is free only on the loopback interface is not usable.
    /// </summary>
    static int FindFreePort(ProtocolType protocol)
    {
        SocketType socketType = protocol == ProtocolType.Udp ? SocketType.Dgram : SocketType.Stream;
        using Socket socket = new Socket(AddressFamily.InterNetwork, socketType, protocol);
        socket.Bind(new IPEndPoint(IPAddress.Any, 0));
        return ((IPEndPoint)socket.LocalEndPoint!).Port;
    }

    /// <summary>The lines of a harness setting that holds one value per line, or none when it is unset.</summary>
    static string[] SettingLines(string name) =>
        E2EStack.Setting(name)?.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) ?? [];

    /// <summary>Kill the server without a graceful stop, because the test is over and nothing reads its state.</summary>
    public async ValueTask DisposeAsync()
    {
        if (IsRunning)
        {
            _process!.Kill(entireProcessTree: true);
            await _process.WaitForExitAsync();
        }

        _process?.Dispose();
        _process = null;
        lock (_log)
            _log.Dispose();
        if (Current == this)
            Current = null;
    }
}
