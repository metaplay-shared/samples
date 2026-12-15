using Microsoft.Playwright;

namespace WebClient.Tests;

/// <summary>
/// Makes a page behave as a hidden tab does in Chromium, because a headless browser never hides a tab on its own.
/// While <see cref="SetHiddenAsync"/> has the page hidden:
/// <list type="bullet">
/// <item>the page gets no animation frames, and the frames it asks for run when it is shown again;</item>
/// <item>its timers wait at least a second;</item>
/// <item><c>document.hidden</c> says that it is hidden, and a <c>visibilitychange</c> event fires on each change.</item>
/// </list>
/// Messages from the server still arrive at once, as they do in a hidden tab.
/// The SDK's frame loop (<c>BrowserFrameLoop</c>) reports a hidden page to the SDK as the game pausing.
/// <para>
/// Install it before the page first loads the client, because it replaces the page's own animation frames and timers.
/// </para>
/// </summary>
internal static class HiddenTab
{
    const string Emulation = @"(() => {
        let hidden = false;
        const held = [];
        const nativeRaf = window.requestAnimationFrame.bind(window);
        const nativeSetTimeout = window.setTimeout.bind(window);
        window.requestAnimationFrame = cb => { if (hidden) { held.push(cb); return 0; } return nativeRaf(cb); };
        window.setTimeout = (cb, ms, ...args) => nativeSetTimeout(cb, hidden ? Math.max(ms || 0, 1000) : ms, ...args);
        Object.defineProperty(document, 'hidden', { get: () => hidden });
        Object.defineProperty(document, 'visibilityState', { get: () => hidden ? 'hidden' : 'visible' });
        window.__setHidden = h => {
            hidden = h;
            document.dispatchEvent(new Event('visibilitychange'));
            if (!h) held.splice(0).forEach(cb => nativeRaf(cb));
        };
    })()";

    /// <summary>Make the page able to emulate a hidden tab when asked to. Call this before the page loads the client.</summary>
    public static Task InstallAsync(IPage page) => page.AddInitScriptAsync(Emulation);

    /// <summary>Hide the page, or show it again.</summary>
    public static Task SetHiddenAsync(IPage page, bool hidden) => page.EvaluateAsync("h => window.__setHidden(h)", hidden);
}
