using Microsoft.Playwright;
using Microsoft.Playwright.NUnit;

namespace WebClient.Tests;

/// <summary>
/// The base of every Playwright fixture here, which gives them all the same browser settings. They must match, because
/// Playwright reuses a worker's browser with the settings of the first fixture that ran on it.
/// </summary>
public abstract class PageTestBase : PageTest
{
    /// <summary>The run settings' launch options, on the GPU where there is one (<see cref="BrowserGpu"/>).</summary>
    public override async Task<BrowserTypeLaunchOptions?> LaunchOptionsAsync()
        => BrowserGpu.Apply(await base.LaunchOptionsAsync() ?? Microsoft.Playwright.TestAdapter.PlaywrightSettingsProvider.LaunchOptions);
}
