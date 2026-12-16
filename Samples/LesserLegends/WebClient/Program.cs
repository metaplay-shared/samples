using Game.Logic;
using WebClient.Services;
using WebClientBase.Components;
using WebClientBase.Services;
using WebClientBase.Startup;

await WebClientHostBuilder<App, PlayerModel, MetaplayClientService>
    .Create(args, appTitle: "Lesser Legends", logoEmoji: "⚔️")
    .ConfigureBuilder(builder => builder.Services
        .AddSingleton<InstallService>()
        .AddSingleton<GuestHandover>()
        .AddSingleton<StoreAppUpdate>())
    .RunAsync();
