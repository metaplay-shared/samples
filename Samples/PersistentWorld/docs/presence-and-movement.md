# Presence and movement

Each player in a world is a character on the world's tile map. The player taps a tile, the client sends only where to go,
and the server finds the route and sends it to every client in the world. From then on, every copy of the world works out
where the character is at any moment from its route and the time, with the same fixed-point arithmetic, so a walking character
changes nothing in the model while it walks, and the server checks the rules that depend on position with the same function
that the clients draw with. The parts worth a look are movement that costs one small action per tap, with no stream of
positions and no route search on the clients; a client that draws smooth movement between the world's once-a-second updates;
and presence that follows the player's session, with the character shown as away while the session waits for the player to
come back. How a player gets into a world in the first place is in [`worlds.md`](worlds.md#joining-a-world).

## The map

A world's map is one of the map layouts in the game config, chosen when the world is created and kept for its whole life
([`worlds.md`](worlds.md#creating-a-world)). The world's model holds only the layout's id, and every client has the whole
layout, because it comes with the config. The layout is `MapLayoutInfo` ([`MapLayout.cs`](../SharedCode/World/MapLayout.cs)):
a grid of tiles, which allotment each tile is on, the merchant, the spawn point, the props, and the tiles where a treasure can
be buried.

A layout is authored in the `MapLayouts` sheet as the map itself, one cell per tile (`MapLayoutSourceItem`), and the config
build parses and checks it (`MapLayoutParser`). The tile codes, and the rules the build checks a layout against, are in
[`GameConfigSource/README.md`](../GameConfigSource/README.md#map-layouts), and content as data in
[`content-and-config-updates.md`](content-and-config-updates.md).

**Movement needs only to know which tiles can be walked on** (`MapTileCodes`). Grass, paths and allotment soil can be;
obstacles, water and the merchant's tiles can't. A prop, such as a boulder or a big tree, is only a picture: the client draws
it as one sprite over its footprint ([`MapProps.cs`](../SharedCode/World/MapProps.cs)), but the tiles under it are
obstacles, and it is those tiles that block movement. So movement and the game's rules never look at props. The build makes
sure that every place that matters can be walked to from the spawn point.

**Characters never block each other.** Whether a tile can be walked on depends only on the layout. Any number of characters can
stand on one tile.

## Arriving and leaving

A player's character exists only while the player has a session in the world and the world has their belongings in custody.
Three server actions, which the world's actor issues and every client runs, cover its presence
([`WorldActions.cs`](../SharedCode/World/WorldActions.cs)):

- **`WorldPlayerArrived`** puts the character on the layout's spawn point, once the player's session has entered the world
  and the world has their belongings ([`worlds.md`](worlds.md#joining-a-world)). The character has the player's name, and
  the outfit from the belongings in custody ([`inventory-and-outfit.md`](inventory-and-outfit.md)).
- **`WorldPlayerAway`** marks the character as away or back ([below](#away)).
- **`WorldPlayerLeft`** removes the character, when the player leaves the world or their session ends. It also ends the
  player's trade ([`trading.md`](trading.md)).

The characters are `WorldModel.Characters`, a `[Transient]` member: sent to clients, never saved. A client that joins gets the
characters already there with the rest of the model, routes included, so it sees each of them where the server does, even
mid-walk. The client shows the world only once its own character is in its copy (`WorldClient.HasOwnCharacter`).

## Click-to-move

1. **The tap.** The world view (`WorldView.OnTileTapped` in [`WorldView.razor`](../WebClient/Components/WorldView.razor))
   puts the destination marker ([`DestinationMarker.cs`](../WebClient/Components/DestinationMarker.cs)) on the tapped tile
   and sends `WorldMoveCharacter` with the tile. A tap on the merchant goes to the walkable tile beside it that is nearest
   the tapped tile, from where the player can deal with the merchant.
2. **The route.** On the server, the action's `AugmentOnServer` searches for a route from where the sender's character is
   to the destination (`RouteFinder.Find`), and fills it in, overwriting anything a client put there.
3. **The move.** The action is refused unless the search found a route ([below](#what-the-server-checks)). Otherwise it
   gives the character the new route, starting at the world's current time.
4. **Every client** gets the action with its route and runs the same code, so every copy gives the character the same
   route, from the same moment. That includes the sender's: its character starts walking a round trip after the tap,
   while the marker shows at once ([`worlds.md`](worlds.md#world-actions)).

**A refusal reaches only the sender** ([`worlds.md`](worlds.md#world-actions)), through the model's client listener
(`OnMoveRefused`). The client takes the marker down and says "Can't go there", and the character carries on as it was.

**A new move replaces the current one mid-walk.** A character between two tiles finishes the step it is on and follows the new
route from there: the move puts the step's start in front of the new route and backdates the route's start by how far into
the step the character is, so the character carries on smoothly from exactly where it was.

**One small action per tap.** The traffic is one request with a tile in it, and one action with a handful of turning points to
each client, however long the walk. There is no stream of positions to send, to rate-limit, or to check for speed hacks: a
client never says where its character is.

### The route

`RouteFinder` ([`RouteFinder.cs`](../SharedCode/World/RouteFinder.cs)) is an A* search over the layout's grid:

- A step goes to one of the eight neighbouring tiles. A diagonal step is allowed only where both tiles beside it are walkable,
  so a route never cuts a corner.
- A straight step costs 10 and a diagonal one 14, and a diagonal step takes longer to walk by the same ratio, so the cheapest
  route is also the quickest.
- It is fully deterministic, with integer costs and a fixed order for neighbours and ties, so the same request always finds
  the same route.
- It is bounded, so that one move costs the server a bounded amount of work: it gives up after looking at
  `RouteFinder.MaxSearchedTiles` tiles, and refuses a route of more than `MaxRouteSteps` steps. Both are well beyond
  what the shipped layouts need; a much larger layout (the build allows sides up to `MapLayoutParser.MaxMapSide`) needs
  them raised.

Only the server searches. The route travels in the action as turning points (`WorldMoveCharacter.TurningPoints`): the first
tile, each tile where the direction changes, and the last. The character keeps them, with the time the route started, as its
`CharacterRoute`. Every client walks exactly the route that the server found.

### Where a character is

A character's state is its route, when the route started, and which way it faced at the start (`WorldCharacter` in
[`WorldCharacter.cs`](../SharedCode/World/WorldCharacter.cs)). Everything else is worked out by `CharacterMotion.PoseAt`, for
any moment:

- **The step times** come from the walking speed in the `Global` sheet (`WalkingSpeed`, tiles per second) as whole
  milliseconds (`WalkTiming`), a diagonal step taking 1.4 times as long as a straight one.
- **The position** is in fixed-point numbers (`F64Vec2`), so the server and every client get exactly the same answer.
- **The tile** a character is on is the nearer one during a step: the tile it left for the first half of the step, and the
  tile it is stepping onto from halfway on. Rules that depend on position use it.

So nothing in the model changes while a character walks, and the world needs no tick to move it. A walk is "over" when the
time has passed its last step, on every copy at once.

### Facing

A character faces one of four directions, the directions its art is drawn in. While it walks it faces the way of its current
step, and a diagonal step faces east or west. Once it stops, it keeps facing the way it last stepped. A route with no steps
keeps the facing that the character had when the route started (`WorldCharacter.StartFacing`), so a character arrives facing
south.

## What the server checks

- **The move.** The destination must be inside the map, walkable, reachable from where the character is, and within the
  search's bounds. The sender must have a character in the world, and can move only their own: the server fills in the sender
  ([`worlds.md`](worlds.md#world-actions)).
- **Position rules.** The rules that depend on where a character is judge it at the world's current time as the action
  runs, on the character's pose at that moment, mostly through `PositionRules`
  ([`PositionRules.cs`](../SharedCode/World/PositionRules.cs)):

| Rule | Where the character must be | Used by |
| --- | --- | --- |
| `IsWithinTradingReach` | On the same tile as the other trader or next to it | [`trading.md`](trading.md) |
| `IsNearMerchant` | On a tile next to any of the merchant's tiles | [`merchant.md`](merchant.md) |
| `IsWithinPickUpReach` | On the stack's tile or next to it | [`inventory-and-outfit.md`](inventory-and-outfit.md) |
| `DropTileOf` | A drop lands on the tile the character stands on, or is stepping onto | [`inventory-and-outfit.md`](inventory-and-outfit.md) |
| `AllotmentRules.IsWithinReach` | On the allotment or next to it | [`allotments.md`](allotments.md) |
| `CropRules.IsWithinReach` | On the crop's tile or next to it, as for picking up | [`crops.md`](crops.md) |
| `TreasureRules.CheckDigger` | A dig is on the tile the character is on | [`treasure.md`](treasure.md) |

A rule that picks one neighbouring tile, such as the allotment to offer (`MapLayoutInfo.TryGetAllotmentInReach`), takes
the first that fits in the order of `PositionRules.Neighbours`, so every copy picks the same one. The client runs the
same rules against the time it draws at, to offer only what will pass ([`client.md`](client.md#pages-and-rendering) has
examples), but the server's judgement is the one that counts.

## The SDK tick is the timing model

The world's time is the SDK's model time (`CurrentTime`), which moves on in ticks, 10 a second (`WorldModel.TicksPerSecond`).
An action is stamped with the time of the tick it runs at, and the game does no timing of its own below a tick: clients
don't stamp their moves, and several moves that the server runs within one tick all start at the same moment. The ticks
decide only the resolution of the world's time, not how often clients get updates ([`worlds.md`](worlds.md#the-worlds-life)).

Why so fine a resolution: a move starts at the time of the tick that it runs at, which can be up to a tick before the server
ran it. At a coarse tick rate a new route would start well in the past, and a character whose route changed would jump onto
it; at 10 ticks a second the difference is at most 100 ms of walking. Starting each move at an exact time of its own would
take timing of the game's own, which the sample leaves out to keep it simple.

## Drawing between updates

A client plays each of the world's updates out as soon as it arrives, so its model's time moves in steps of up to a
second. Drawing the characters at the model's time would make them jump once a second. So the client draws the world at
a time of its own, the drawing time ([`WorldDrawingTime.cs`](../WebClient/Services/WorldDrawingTime.cs)), which
extrapolates from the newest tick received by the client's own clock, and smooths out the jitter in when updates arrive.
The extrapolation is a prediction: a character whose route has changed is drawn on its old route until the new one
arrives, and then jumps onto it, by at most the connection latency's worth of walking.
[`client.md`](client.md#pages-and-rendering) lists its rules.

Because a position is a function of the route and the time, drawing between updates needs no interpolation of positions, only
a time to evaluate them at. Each frame:

1. `WorldView.Refresh` works out each character's pose at the drawing time with `CharacterMotion.PoseAt`, the same function
   the server's rules use, and turns it into what the map draws
   ([`WorldPresentation.cs`](../WebClient/Components/Map/WorldPresentation.cs)).
2. `WorldMapView` ([`WorldMapView.razor`](../WebClient/Components/Map/WorldMapView.razor)) passes the characters to the
   JavaScript renderer, only when they have changed.
3. The renderer ([`world-map.js`](../WebClient/wwwroot/js/world-map.js)) draws them. It has no access to the game's model.

The renderer adds presentation only: depth order for characters and props, with the name tags over everything, a bob for a
walking character, and characters standing on one tile spread out over it.

The `/dev/map` preview draws the renderer with stand-ins on scripted routes, without a world
([`client.md`](client.md#development-and-test-url-parameters)).

## Away

A player is away while their connection is lost or their game is in the background, and their session waits on the server
for them to come back. The SDK tells the world when a client is disconnected or paused (`OnClientAppStatusChanged`), and the
world issues `WorldPlayerAway` when the player becomes away or comes back.

An away character stays in the world where it was, or finishes its walk, and is drawn faded. Going away ends the player's
trade, since a trade needs both players there ([`trading.md`](trading.md)). The player's belongings stay in the world's
custody, and the world keeps running while the session lasts.

**How long the character stays** is how long the session lasts. The server keeps a session whose connection is lost for the
session linger (`Session:SessionLingerDuration`). A game in the background keeps its connection a while first, so its
character stays that much longer.
[`client.md`](client.md#frame-loop) says how the web client goes into the background and how it comes back. When the
session ends, the world removes the character with `WorldPlayerLeft` and checks the belongings out.

## Coming back

- **Back within the session linger,** the client reconnects or comes out of the background, the SDK reports it connected
  and running, and the world issues `WorldPlayerAway` with the player back. The character is where it was, and the
  client plays out what the world did meanwhile.
- **Back later,** the session has ended, or the client ends it as it comes back ([`client.md`](client.md#frame-loop)),
  and the character is gone. The player's next session starts outside any world and takes them back with an ordinary
  join once their belongings are home ([`worlds.md`](worlds.md#leaving-and-coming-back)), and the character arrives on
  the spawn point again. Where the character stood isn't kept once it has gone, to keep the sample simple; a game that
  wants players to come back where they were could keep each player's last tile in the world's saved state.

## Tests

- Shared-code unit tests: [`CharacterMotionTests`](../Backend/SharedCode.Tests/CharacterMotionTests.cs) (timing, position,
  tile, facing), [`RouteFinderTests`](../Backend/SharedCode.Tests/RouteFinderTests.cs),
  [`WorldMovementTests`](../Backend/SharedCode.Tests/WorldMovementTests.cs) (arrivals, moves, refusals, moves mid-walk, away,
  position rules), [`MapLayoutTests`](../Backend/SharedCode.Tests/MapLayoutTests.cs),
  [`ShippedLayoutTests`](../Backend/SharedCode.Tests/ShippedLayoutTests.cs) and
  [`PropTests`](../Backend/SharedCode.Tests/PropTests.cs).
- Client tests without a browser: [`WorldDrawingTimeTests`](../WebClient.Tests/WorldDrawingTimeTests.cs),
  [`WorldPresentationTests`](../WebClient.Tests/WorldPresentationTests.cs) and
  [`DestinationMarkerTests`](../WebClient.Tests/DestinationMarkerTests.cs).
- Browser tests: [`WalkingTests`](../WebClient.Tests/WalkingTests.cs) (two players seeing each other arrive and walk, a
  walk drawn between updates, blocked tiles, the merchant), [`HiddenTabTests`](../WebClient.Tests/HiddenTabTests.cs)
  (away and back) and [`BigPropTests`](../WebClient.Tests/BigPropTests.cs).

## See also

- [`worlds.md`](worlds.md): the world that the characters are in, joining and leaving it, and world actions.
- [`client.md`](client.md): the frame loop, the drawing time's rules, and the screen around the map.
