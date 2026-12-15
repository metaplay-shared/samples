using Microsoft.Playwright;
using System.Collections;

namespace WebClient.Tests;

/// <summary>
/// Makes the test browsers draw WebGL on the GPU. Headless Chromium draws in software (SwiftShader) unless given
/// <c>--enable-gpu</c>, and with it falls back to software where there is no GPU. Switches that name a backend, such as
/// <c>--use-angle=d3d11</c>, do not fall back: without a GPU they leave the browser no WebGL.
/// Under WSL2, the GPU is reachable only through Mesa's D3D12 driver (<c>GALLIUM_DRIVER=d3d12</c>), which Chromium
/// reaches through the system's OpenGL (<c>--use-angle=gl-egl</c>).
/// </summary>
public static class BrowserGpu
{
    /// <summary>Mesa's driver directories. Declared before <see cref="HasWslGpu"/>, which reads them.</summary>
    static readonly string[] MesaDriverDirectories =
    [
        "/usr/lib/x86_64-linux-gnu/dri", "/usr/lib/aarch64-linux-gnu/dri", "/usr/lib64/dri", "/usr/lib/dri",
    ];

    /// <summary><c>E2E_SOFTWARE_WEBGL=1</c> keeps software drawing.</summary>
    public static readonly bool IsSoftwareOnly = E2EStack.Setting("E2E_SOFTWARE_WEBGL") == "1";

    /// <summary>
    /// WSL2 with the GPU passed through, Windows' D3D12 library and Mesa's D3D12 driver. Older Mesa lacks the driver,
    /// and naming a missing driver leaves no WebGL, so such a machine gets only <c>--enable-gpu</c>.
    /// </summary>
    public static readonly bool HasWslGpu =
        OperatingSystem.IsLinux()
        && File.Exists("/dev/dxg")
        && File.Exists("/usr/lib/wsl/lib/libd3d12.so")
        && MesaDriverDirectories.Any(directory => File.Exists(Path.Combine(directory, "d3d12_dri.so")));

    /// <summary>
    /// <paramref name="options"/> plus the GPU settings, as a copy because every fixture gets the same run-settings
    /// object. A given <c>Env</c> replaces the browser's whole environment, so the WSL2 one copies the process's in.
    /// </summary>
    public static BrowserTypeLaunchOptions Apply(BrowserTypeLaunchOptions options)
    {
        if (IsSoftwareOnly)
            return options;
        BrowserTypeLaunchOptions gpu = new BrowserTypeLaunchOptions(options);
        if (!HasWslGpu)
        {
            gpu.Args = [.. options.Args ?? [], "--enable-gpu"];
            return gpu;
        }
        gpu.Args = [.. options.Args ?? [], "--use-angle=gl-egl"];
        Dictionary<string, string> env = new Dictionary<string, string>();
        foreach (DictionaryEntry entry in Environment.GetEnvironmentVariables())
            env[(string)entry.Key] = (string?)entry.Value ?? "";
        foreach ((string key, string value) in options.Env ?? new Dictionary<string, string>())
            env[key] = value;
        env["GALLIUM_DRIVER"] = "d3d12";
        gpu.Env = env;
        return gpu;
    }
}
