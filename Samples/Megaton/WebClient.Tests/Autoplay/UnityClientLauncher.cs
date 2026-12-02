using System.Diagnostics;

namespace WebClient.Tests.Autoplay;

/// <summary>
/// The Unity client: a development player built from <c>UnityClient/</c>, named by <c>E2E_UNITY_CLIENT</c>. It plays
/// the scenario itself (<c>UnityClient/Assets/Code/Testing/AutoplayDriver.cs</c>), in batch mode without graphics
/// unless it saves screenshots.
/// </summary>
internal sealed class UnityClientLauncher : ProcessClientLauncher
{
    public override string Name => "unity";

    public override int ShowcaseSeat => 2;

    /// <summary>The player's executable, or null. A relative path is from the sample's directory, where the harness runs.</summary>
    static readonly string? Player = E2EStack.Setting("E2E_UNITY_CLIENT") is string player
        ? Path.GetFullPath(player, MegatonStack.FindSampleRoot()?.FullName ?? Directory.GetCurrentDirectory())
        : null;

    public override string? FindUnavailableReason()
    {
        string? player = Player;
        if (player == null)
            return "E2E_UNITY_CLIENT is not set. Set it to a development player built from UnityClient/ (UnityClient/README.md, \"Tests, builds and autoplay\").";
        return File.Exists(player) ? null : $"E2E_UNITY_CLIENT names {player}, which does not exist.";
    }

    /// <summary>
    /// A Windows player started from WSL takes Windows paths, which <c>wslpath</c> gives. Elsewhere the player and
    /// the tests see the same paths.
    /// </summary>
    protected override string FormatPath(string path)
    {
        bool isWindowsPlayerOnLinux = OperatingSystem.IsLinux() && Player!.EndsWith(".exe", StringComparison.OrdinalIgnoreCase);
        if (!isWindowsPlayerOnLinux)
            return path;

        (int ExitCode, string Output)? converted = RunTool("wslpath", TimeSpan.FromSeconds(30), workingDirectory: null, "-w", path);
        if (converted is not { ExitCode: 0 } || converted.Value.Output.Length == 0)
            throw new InvalidOperationException($"wslpath could not convert '{path}' for the Windows player");
        return converted.Value.Output;
    }

    protected override ProcessStartInfo CreateStartInfo(string playerProfile, bool renders)
    {
        ProcessStartInfo info = new ProcessStartInfo(Player!);
        if (!renders)
        {
            info.ArgumentList.Add("-batchmode");
            info.ArgumentList.Add("-nographics");
        }
        else
        {
            // A window of half the size of a video's frames, which fits a landscape screen. The client saves a frame
            // of the video at twice the window's size.
            foreach (string argument in new[] { "-screen-fullscreen", "0", "-screen-width", "448", "-screen-height", "896" })
                info.ArgumentList.Add(argument);
        }
        // The player's log on its standard output, where the run's lines are read from.
        info.ArgumentList.Add("-logFile");
        info.ArgumentList.Add("-");
        // The SDK keeps a guest account's credentials for each slot name, so a new name is a new player.
        info.ArgumentList.Add("--GuestCredentialsSlot");
        info.ArgumentList.Add(playerProfile);
        info.ArgumentList.Add("-server-port");
        info.ArgumentList.Add(MegatonStack.ClientTcpPort);
        info.ArgumentList.Add("-cdn-port");
        info.ArgumentList.Add(E2EStack.CdnPort);
        return info;
    }
}
