using Game.Logic;
using Microsoft.Extensions.DependencyInjection;
using WebClient.Services;
using WebClientBase.Components;
using WebClientBase.Startup;

await WebClientHostBuilder<App, PlayerModel, MetaplayClientService>
    .Create(args, appTitle: new GlobalOptions().Options.ProjectName)
    .ConfigureBuilder(builder =>
    {
        // The subsystem services live on the client service, which is the observer hub their models dispatch through.
        builder.Services.AddSingleton(sp => sp.GetRequiredService<MetaplayClientService>().Collection);
        builder.Services.AddSingleton(sp => sp.GetRequiredService<MetaplayClientService>().Match);
        builder.Services.AddSingleton(sp => sp.GetRequiredService<MetaplayClientService>().Matchmaking);
        builder.Services.AddSingleton(sp => sp.GetRequiredService<MetaplayClientService>().Community);
    })
    .RunAsync();
