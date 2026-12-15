namespace WebClient.Components;

/// <summary>
/// A short note that a sheet shows for a while, such as why a message wasn't sent: its text, and the timer that clears it.
/// Showing another note replaces the one that is up, with its own time.
/// The notes over the map are a different thing, with a list of their own (<see cref="MapNotes"/>).
/// <para>
/// The component renders <see cref="Text"/> into a live region that is always on the page, so that screen readers announce it.
/// The component renders again after <see cref="Show"/>, and disposes of the note when it is disposed itself.
/// </para>
/// </summary>
public sealed class TimedNote : IDisposable
{
    readonly TimeSpan                _duration;
    readonly Func<Action, Task>      _invokeAsync;
    readonly Action                  _stateHasChanged;
    readonly CancellationTokenSource _disposed = new CancellationTokenSource();
    int                              _shown;

    /// <param name="duration">How long a note stays up.</param>
    /// <param name="invokeAsync">The component's <c>InvokeAsync</c>, through which the timer changes the note.</param>
    /// <param name="stateHasChanged">
    /// The component's <c>StateHasChanged</c>, which the timer calls after it changes the note.
    /// </param>
    public TimedNote(TimeSpan duration, Func<Action, Task> invokeAsync, Action stateHasChanged)
    {
        _duration        = duration;
        _invokeAsync     = invokeAsync;
        _stateHasChanged = stateHasChanged;
    }

    /// <summary>The note's text, or null while none is up.</summary>
    public string? Text { get; private set; }

    /// <summary>Shows <paramref name="text"/> for the note's duration. The component renders after the call.</summary>
    public void Show(string text)
    {
        int shown = ++_shown;
        Text = text;
        _ = ClearLaterAsync(shown);
    }

    /// <summary>Takes the note down now. The component renders after the call.</summary>
    public void Clear() => Text = null;

    public void Dispose()
    {
        _disposed.Cancel();
        _disposed.Dispose();
    }

    /// <summary>After the note's duration, takes the note down and renders, unless another note was shown meanwhile.</summary>
    async Task ClearLaterAsync(int shown)
    {
        try
        {
            await Task.Delay(_duration, _disposed.Token);
        }
        catch (TaskCanceledException)
        {
            return;
        }
        catch (ObjectDisposedException)
        {
            return;
        }
        await _invokeAsync(() =>
        {
            if (_shown != shown || _disposed.IsCancellationRequested)
                return;
            Text = null;
            _stateHasChanged();
        });
    }
}
