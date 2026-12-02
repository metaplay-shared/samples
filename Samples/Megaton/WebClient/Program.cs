using Game.Logic;
using WebClient.Services;
using WebClientBase.Components;
using WebClientBase.Configuration;
using WebClientBase.Startup;

// Megaton's war-room palette: a deep navy, which globe.js also uses for the globe's background, and a command-blue
// accent, so the menu, the dialogs and the match HUD read as one surface. The gold hero tokens are in app.css.
// wwwroot/index.html repeats BgPrimary and TextSecondary for the page before the client starts, and
// wwwroot/manifest.webmanifest repeats BgPrimary for the installed app's window: change them with it.
ThemeColors theme = new ThemeColors
{
    BgPrimary     = "#02060a",
    BgSecondary   = "#070d15",
    BgCard        = "#0c141f",
    BgHover       = "#16202e",
    BorderColor   = "rgba(255, 255, 255, 0.08)",
    TextPrimary   = "#f4f4f5",
    TextSecondary = "#a1a1aa",
    TextMuted     = "#71717a",
    AccentBlue    = "#1f7fff",
    // The armed warhead and its targets; globe.js reads it for the target reticles.
    AccentAmber   = "#f5a623",
};

await WebClientHostBuilder<App, PlayerModel, MetaplayClientService>
    .Create(args, appTitle: new GlobalOptions().Options.ProjectName, logoEmoji: "☢️", theme: theme)
    .RunAsync();
