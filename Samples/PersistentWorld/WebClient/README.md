# WebClient

The game's Blazor WebAssembly app (`net10.0-browser`), laid out for a phone held upright. It runs the Metaplay client
in the browser, and builds on `WebClientBase` and `SharedCode.Client` (`../SharedCode/SharedCode.Client.csproj`).

Run these from the project root:

```bash
dotnet run --project WebClient/WebClient.csproj      # dev server on http://localhost:5290; ?offline needs no server
dotnet build WebClient/WebClient.csproj              # also generates the pre-built serializer
dotnet publish WebClient -c Release                  # the trimmed client that `metaplay deploy webclient` uploads
```

[`docs/client.md`](../docs/client.md) describes the client: the target framework, the serializer, offline
mode, the start query, the frame loop, rendering, the client service, connection handling, styles, and the development
and test URL parameters.
