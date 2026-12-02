using Game.ClientTesting;

namespace WebClient.Tests.Autoplay;

/// <summary>
/// What one client's autoplay run wrote (<see cref="AutoplayLog"/>): its lines as they come, the milestones a test
/// waits for, the facts, and the verdict. The lines are all a test knows of a client in another process, so the web
/// client's run, which is in this process, reports the same way.
/// </summary>
internal sealed class AutoplayReport(string clientName)
{
    readonly object                                        _gate       = new object();
    readonly List<string>                                  _lines      = new List<string>();
    readonly Dictionary<string, string>                    _facts      = new Dictionary<string, string>();
    readonly Dictionary<string, TaskCompletionSource<bool>> _milestones = new Dictionary<string, TaskCompletionSource<bool>>();
    bool                                                   _ended;

    public string ClientName { get; } = clientName;

    /// <summary>Whether the run passed, or null while it has written no verdict.</summary>
    public bool? Passed { get; private set; }

    /// <summary>The verdict's detail: the scenario's summary, or why it failed.</summary>
    public string? Detail { get; private set; }

    public IReadOnlyList<string> Lines
    {
        get { lock (_gate) return _lines.ToArray(); }
    }

    /// <summary>Take one line of the client's output. Lines that are not autoplay lines are ignored.</summary>
    public void AddLine(string line)
    {
        if (!line.Contains(AutoplayLog.Prefix, StringComparison.Ordinal))
            return;

        TestContext.Progress.WriteLine($"[{ClientName}] {line.Trim()}");
        TaskCompletionSource<bool>? reached = null;
        lock (_gate)
        {
            _lines.Add(line.Trim());
            if (AutoplayLog.TryParseVerdict(line, out bool passed, out string detail))
            {
                Passed = passed;
                Detail = detail;
            }
            else if (AutoplayLog.TryParseFact(line, out string fact, out string value))
                _facts[fact] = value;
            else if (AutoplayLog.TryParseMilestone(line, out string milestone))
                reached = GetMilestone(milestone);
        }
        reached?.TrySetResult(true);
    }

    /// <summary>
    /// The run is over, with or without a verdict, so no more lines come. A client that stopped without a verdict
    /// failed, for the reason given.
    /// </summary>
    public void End(string? failureWithoutVerdict = null)
    {
        TaskCompletionSource<bool>[] waiting;
        lock (_gate)
        {
            _ended = true;
            if (Passed == null)
            {
                Passed = false;
                Detail = failureWithoutVerdict ?? "the run ended without a verdict";
            }
            waiting = _milestones.Values.ToArray();
        }
        foreach (TaskCompletionSource<bool> milestone in waiting)
            milestone.TrySetResult(false);
    }

    /// <summary>Fail a run that reported a pass, for something only the test process sees, such as the client's exit code.</summary>
    public void Fail(string reason)
    {
        lock (_gate)
        {
            Detail = Passed == false ? $"{Detail}; {reason}" : reason;
            Passed = false;
        }
    }

    /// <summary>Wait for the run to reach a milestone. False when the run ended without reaching it.</summary>
    public Task<bool> WaitForMilestoneAsync(string name)
    {
        lock (_gate)
        {
            TaskCompletionSource<bool> milestone = GetMilestone(name);
            if (_ended)
                milestone.TrySetResult(false);
            return milestone.Task;
        }
    }

    public string? FindFact(string name)
    {
        lock (_gate)
            return _facts.GetValueOrDefault(name);
    }

    TaskCompletionSource<bool> GetMilestone(string name)
    {
        if (!_milestones.TryGetValue(name, out TaskCompletionSource<bool>? milestone))
            _milestones[name] = milestone = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        return milestone;
    }

    /// <summary>The run's result and its lines, for a failure message.</summary>
    public string Describe() =>
        $"The {ClientName} client {(Passed == true ? "passed" : "failed")}: {Detail}{Environment.NewLine}" +
        string.Join(Environment.NewLine, Lines.Select(line => "  " + line));
}
