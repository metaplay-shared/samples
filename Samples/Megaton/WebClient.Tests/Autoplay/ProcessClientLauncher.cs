using Game.ClientTesting;
using System.Diagnostics;
using System.Globalization;

namespace WebClient.Tests.Autoplay;

/// <summary>
/// A client that is a program of its own, such as an engine's: it plays the scenario itself, on
/// <c>megaton-autoplay</c> on its command line (<see cref="AutoplayOptions.TryParse"/>), writes the run's lines to
/// its output, and exits with 0 when the scenario passed. A launcher says where the program is and how it takes
/// its arguments.
/// </summary>
internal abstract class ProcessClientLauncher : ClientLauncher
{
    /// <summary>How much longer than the scenario's own timeout the client gets before it is stopped.</summary>
    static readonly TimeSpan TimeoutMargin = TimeSpan.FromSeconds(30);

    /// <summary>How long a client may take to exit after its verdict, so one that hangs on quit does not hold the test.</summary>
    static readonly TimeSpan QuitGrace = TimeSpan.FromSeconds(30);

    /// <summary>The showcase recording's file, which a client of the video scenario is started with.</summary>
    static string FindShowcaseRecording()
    {
        DirectoryInfo sample = MegatonStack.FindSampleRoot()
            ?? throw new DirectoryNotFoundException("The Megaton sample was not found above the test assembly.");
        return Path.Combine(sample.FullName, "ClientAssets", "Replays", "showcase.bin");
    }

    /// <summary>
    /// Run a tool, such as one a launcher needs before it can start its client, and return its exit code with what it wrote.
    /// Returns null when the tool is not on this machine. Throws <see cref="TimeoutException"/> when it does not
    /// finish in <paramref name="timeout"/>.
    /// </summary>
    internal static (int ExitCode, string Output)? RunTool(string fileName, TimeSpan timeout, string? workingDirectory, params string[] arguments)
    {
        ProcessStartInfo info = new ProcessStartInfo(fileName) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
        if (workingDirectory != null)
            info.WorkingDirectory = workingDirectory;
        foreach (string argument in arguments)
            info.ArgumentList.Add(argument);

        Process? process;
        try
        {
            process = Process.Start(info);
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return null;
        }
        if (process == null)
            return null;
        using (process)
        {
            // Both streams are read to their ends, so that a full pipe cannot block the tool.
            Task<string> output = process.StandardOutput.ReadToEndAsync();
            Task<string> errors = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(timeout))
            {
                process.Kill(entireProcessTree: true);
                throw new TimeoutException($"{fileName} {string.Join(' ', arguments)} did not finish in {timeout.TotalSeconds:F0} s");
            }
            return (process.ExitCode, (output.Result + errors.Result).Trim());
        }
    }

    /// <summary>A path of this machine as the client's command line takes it.</summary>
    protected virtual string FormatPath(string path) => path;

    /// <summary>
    /// The program and the arguments that start the client as a new player against the stack under test
    /// (<see cref="E2EStack"/>). The autoplay options are appended to them.
    /// </summary>
    protected abstract ProcessStartInfo CreateStartInfo(string playerProfile, bool renders);

    public override async Task RunAsync(AutoplayOptions options, AutoplayReport report, ClientRunContext context)
    {
        Directory.CreateDirectory(context.OutputDirectory);
        string logPath = Path.Combine(context.OutputDirectory, "client.log");

        ProcessStartInfo info = CreateStartInfo(playerProfile: $"e2e-{Guid.NewGuid():N}", renders: options.CaptureDirectory != null);
        info.UseShellExecute        = false;
        info.RedirectStandardOutput = true;
        info.RedirectStandardError  = true;
        foreach (string argument in FormatOptions(options, context))
            info.ArgumentList.Add(argument);

        TestContext.Progress.WriteLine($"[{Name}] {info.FileName} {string.Join(' ', info.ArgumentList)} (output in {logPath})");
        TaskCompletionSource verdictWritten = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using StreamWriter log = new StreamWriter(logPath) { AutoFlush = true };
        using Process process = new Process { StartInfo = info };
        bool started = false;
        void OnLine(string? line)
        {
            if (line == null)
                return;
            lock (log)
                log.WriteLine(line);
            report.AddLine(line);
            if (report.Passed != null)
                verdictWritten.TrySetResult();
        }
        process.OutputDataReceived += (_, e) => OnLine(e.Data);
        process.ErrorDataReceived  += (_, e) => OnLine(e.Data);

        try
        {
            process.Start();
            started = true;
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();

            Task exited   = process.WaitForExitAsync();
            Task deadline = double.IsPositiveInfinity(options.TimeoutSeconds)
                ? Task.Delay(Timeout.Infinite)
                : Task.Delay(TimeSpan.FromSeconds(options.TimeoutSeconds) + TimeoutMargin);
            Task first = await Task.WhenAny(exited, verdictWritten.Task, deadline);
            if (first == verdictWritten.Task)
                first = await Task.WhenAny(exited, Task.Delay(QuitGrace));

            if (first == exited)
            {
                // The verdict line and the exit code say the same thing in a client that works.
                await exited;
                if (process.ExitCode != 0 && report.Passed == true)
                    report.Fail($"the client reported a pass and exited with code {process.ExitCode}");
                else if (process.ExitCode == 0 && report.Passed == null)
                    report.Fail("the client exited with code 0 without a verdict");
                report.End($"the client exited with code {process.ExitCode} without a verdict; its output is in {logPath}");
            }
            else if (report.Passed != null)
            {
                TestContext.Progress.WriteLine($"[{Name}] the client did not exit within {QuitGrace.TotalSeconds:F0} s of its verdict; stopping it");
                report.End();
            }
            else
                report.End($"the client wrote no verdict in time; its output is in {logPath}");
        }
        finally
        {
            // A program that did not start has no process to stop.
            if (started && !process.HasExited)
            {
                process.Kill(entireProcessTree: true);
                await process.WaitForExitAsync();
            }
            report.End($"the client could not be run; its output is in {logPath}");
        }
    }

    IEnumerable<string> FormatOptions(AutoplayOptions options, ClientRunContext context)
    {
        foreach (string arg in options.FormatArguments(FormatPath))
            yield return arg;
        if (options.Scenario == "video")
        {
            // The client's own switches for showing a recorded match (ClientCore's ReplayOptions).
            yield return "--megaton-replay";
            yield return FormatPath(FindShowcaseRecording());
            yield return "--megaton-replay-seat";
            yield return ShowcaseSeat.ToString(CultureInfo.InvariantCulture);
            if (context.ReplayCamera != null)
            {
                yield return "--megaton-camera";
                yield return context.ReplayCamera;
            }
        }
    }
}
