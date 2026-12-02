# WebClient (Blazor WebAssembly)

Megaton's Blazor WebAssembly app, built on the Blazor starter project's web client. The frame loop, the client
service, connection handling and publishing work as the starter project's
[web client guide](https://github.com/metaplay-shared/blazor-starter-project/blob/main/docs/web-client.md) and
[publishing guide](https://github.com/metaplay-shared/blazor-starter-project/blob/main/docs/publishing.md) describe.
This file maps Megaton's own code. What the screens show is in
[`docs/design/presentation.md`](../docs/design/presentation.md).

Run these from the project root:

```bash
dotnet run --project WebClient/WebClient.csproj      # dev server on http://localhost:5290; ?offline needs no server
dotnet publish WebClient -c Release                  # the trimmed client that `metaplay deploy webclient` uploads
```

## Screens

`Components/Pages/Home.razor` is the one routed page. Which screen it shows is `MatchPresenter.Screen`. On the menu
it shows the logo and Play over a rotating globe (`Components/Globe/MenuGlobeBackground.razor`), and the
match-finding dialog while the player is queued. In a match it shows `Components/Match/MatchView.razor`, which shows
the briefing, the round, or the result. The startup splash stays up until the first session has started and the
baked globe has loaded.

## Code shared with other clients

What the screens decide is in [`ClientCore/`](../ClientCore/), and this client draws it. [`AGENTS.md`](../AGENTS.md#code-shared-between-engines) lists what each part decides.

The baked globe and the logo come from [`ClientAssets/`](../ClientAssets/), which `WebClient.csproj` links into
`wwwroot/` as `globe/world.bin` and `images/logo.png`. The display font comes from `WebClientBase/`.

## The queue and the match

`Services/MetaplayClientService.cs` owns the matchmaking flow, with the match's multiplayer sub-client
(`SharedCode/Match/MatchModel.cs`), and the presenter, which it brings up to date at the start of every frame. The
queue is on the server: the flow knows the player is queued from the server's answer to Play. The SDK attaches the
sub-client when the server associates the player with a match, so the flow's `Match` is null when the player is not in
one. The pages read the flow and the presenter directly.

A launch is a client action on the match model (`MatchLaunchMissile`). It runs only when the server echoes it back, so the
match view shows the launch at once (`GlobeView.ShowLaunchAsync`), and `MatchHud` treats the warhead as spent until
the echo arrives.

## The globe

`Components/Globe/GlobeView.razor` hosts the three.js renderer in `wwwroot/js/globe.js`.
`Globe/WorldDataLoader.cs` reads `globe/world.bin` with `WorldData.Deserialize`, and `Globe/GlobeWorld.cs` hands the renderer its geometry once per page. .NET keeps only the
globe's topology, which places a match's nations on regions and cities (`ClientCore/Globe/MatchGlobeLayout.cs`). The
menu's and the match's globes each mount their own `GlobeView`, which takes the presenter's scene when it has a new
one, and its current scene when the view is new, as its renderer starts empty. A new match mounts a new match view,
so its globe starts over.

## Video capture

With `?offline&megaton-replay=replays/showcase.bin`, the page shows the recorded match in `ClientAssets/Replays/`
instead of the player's own (`ReplayPlayback` in `ClientCore/Replay/MatchReplay.cs`), on a clock that a capture sets one frame at a time. The
video scenario steps it through `Testing/TestStateHook.cs` and `wwwroot/js/capture.js`, and `globe.js` then draws only
when asked, at the capture's time. Nothing of it runs without the switch. See
[`docs/video-capture.md`](../docs/video-capture.md).
