# Protocol and SDK Mechanics

The Metaplay SDK rules that Megaton's matchmaker, matches and player actor are built on. The game's design is in
[`design/`](design/). This page is for checking the mechanics against an SDK upgrade, and for reading before copying a
part of the sample into a game. Each rule names the code that depends on it.

## Three entities and how they talk

| Entity | Kind | Lifetime |
|---|---|---|
| Player | The SDK's persisted player entity | Persisted |
| Matchmaker | Ephemeral entity without a model, a singleton service | As long as the server runs |
| Match | Ephemeral multiplayer entity, sharded on the logic nodes | One round, plus a linger |

- **A client reaches the player actor with session messages**: Play, Leave queue, Start now and Leave match
  (`SharedCode/Matchmaking/MatchmakingMessages.cs`, routed with `MessageRoutingRuleOwnedPlayer`). They are messages
  and not player actions because they change nothing on the player model that the client sees.
- **A client reaches a match over the match's entity channel**: a launch is an action on the match's timeline.
- **No client reaches the matchmaker.** The player actor passes Play, Leave queue and Start now on to it as casts.
- **The matchmaker asks only for a match's setup.** It handles the answer when it arrives
  (`ContinueTaskOnActorContext`), so it keeps serving the queue meanwhile. No actor asks the matchmaker or the
  player actor. Two actors that ask each other can each wait on the other until both asks time out.
- **Everything else between entities is a cast**: the player actor queues and cancels, the matchmaker tells a
  player actor its seat, and a match tells its players that its round ended. A cast can be lost, so each one has
  a fallback, described below.

## The matchmaker has no model

`MatchmakerActor` is a plain entity actor (`EphemeralEntityActor`). It keeps the queue in memory
(`MatchmakingQueue`), has no timeline and no subscribers, and wakes itself with a timer when the longest-waiting
player's fill wait runs out (`ScheduleExecuteOnActorContext`).

- **The search belongs to the player actor** (`PlayerActor._isSearching`). It ends the search when the session ends
  or a new one starts, and casts a cancel to the matchmaker.
- **A lost cast is covered by the player actor.** A matchmaker that restarted has forgotten the queue, so the player
  actor ends a search that got no match within `MatchmakingOptions.SearchTimeout` and tells the client
  (`MatchmakingSearchEnded`). A lost cancel leaves a queue entry behind, and the player actor leaves the seat that
  entry later gets to the CPU.
- **A seat is taken only by a connected client.** A session outlives a closed connection for a while, so the player
  actor checks `Model.IsClientConnected` before it takes a seat.

## A model goes to every subscriber

Every subscriber of a multiplayer entity receives the whole model, apart from members marked `ServerOnly`.

- **A match has no secrets.** Every participant receives all of it, which a modified client can read.

## Who may write to a timeline

- **Server actions are `LeaderSynchronized`**, such as `MatchSetCpuControl`. The SDK refuses such an action when a
  client enqueues it.
- **A launch is `FollowerSynchronized`.** The client enqueues `MatchLaunchMissile`, and the server runs it and sends it to
  every participant. `MatchActor.ValidateClientOriginatingAction` runs first, on the server only, and writes the
  sender's id into the action's `Owner`. The value the client sent there is overwritten, so a client cannot launch
  for another nation.
- **A client checks a launch against its own copy first.** `MatchModel.TryLaunch` with `commit: false` gives the same
  verdict the server will give for the same state, so a client does not send a launch the rules refuse.
- **`ExecuteAction` only logs a warning when an action refuses.** A server action that can refuse must be one the
  actor only issues when it applies.

## Determinism

The server and every client run the same ticks and actions on their own copy of a model, and the SDK compares
checksums.

- **Match logic uses integers and fixed-point math only**, so every platform computes the same values.
- **Randomness in a tick is seeded from model state.** The CPU nations draw from a `RandomPCG` seeded with the match's
  start time, the nation's id and the tick, so every copy draws the same numbers.
- **Randomness in setup may be anything.** `MatchActor.SetUpModelAsync` splits the populations with an unseeded
  generator, because it runs once on the server before any client has a copy.
- **Time is the model's tick, never a device clock.** The round clock is a tick on the match's timeline, so a
  client's countdown agrees with the server whatever its device clock says.
- **`MultiplayerModelBase` reserves member tags 200 to 300.** The models number their members from 1.

Matches checksum every operation in local and development environments (`MatchActor.DebugOptions`), so a desync report
names the action or tick that caused it. Other environments use the SDK's periodic checksums, which cost less.

## The player's match pointer

`PlayerModel.CurrentMatch` is the match a later session rejoins. It is `ServerOnly`, so the client never receives it
and it is not checksummed. The player actor changes it directly, outside actions, and persists at once
(`PersistStateIntermediate`).

- **Persist before associating.** Taking a seat sets the pointer, persists, and only then adds the match association.
  Leaving clears the pointer, persists, and only then removes the association. A crash between the two steps leaves a
  pointer that agrees with what the client was last told.
- **Associations belong to the session.** The player actor declares the match association again on every session
  handshake, from the pointer.
- **The pointer is cleared when the round ends.** The match casts `PlayerMatchEndedMessage` to each of its players'
  actors. The player forgets the match, and the session stays in it and keeps the result screen until the player
  leaves (`PlayerActor._sessionMatch`). A later session starts on the menu.
- **A refused association is the fallback.** A match that is gone refuses the subscribe, because an ephemeral entity
  asked for by an id nobody set up starts with no model. A match that does not seat the player refuses in
  `OnClientSessionHandshake`. `PlayerActor.OnAssociatedEntityRefusalAsync` then clears the pointer. Without that,
  every later login would be refused the same way. This covers a lost `PlayerMatchEndedMessage` and a match lost to a
  deploy.
- **The refusal handler only runs for associations declared at session start.** A refusal of an association added
  during a session fails the session actor, which ends the session. The pointer still names that match, so the next
  session declares it at its start and the refusal arrives at the handler.

## Entity lifetime

- **The matchmaker never shuts down** (`AutoShutdownPolicy.ShutdownNever`). It has no subscribers, so a policy that
  waits for subscribers would stop it and lose the queue.
- **A match lingers for a round after its last player leaves**, so a player who closes the tab and returns rejoins
  it. A match waits as long for its first subscriber (`ShutdownAfterSubscribersGone(linger, initialWaitDuration)`).
- **An ended match stops ticking** (`IsTicking`) and shuts down once the round has ended and no player is in it.
  `MatchActor` checks both when the round ends and when a player leaves, then calls `RequestShutdown`.
- **Ephemeral entities are lost with their server node.** A deploy ends the rounds in progress and empties the queue.

## Creating a match

The matchmaker creates a match by sending a setup request to a random match id. A second setup of the same id is
refused, and the matchmaker then retries with a new id. Any other failure returns the players to the front of the
queue, unless they cancelled meanwhile, and forms again after a pause.

The seated players leave the queue before the setup request is sent, so the next matchmaking check cannot seat them
twice.

## Registries

- **Message codes.** The SDK reserves no message code range for games, and fails server startup on a duplicate code.
  `SharedCode/TypeCodes/MessageCodes.cs` allocates blocks of 100 from 30000 up and lists every code, including those
  whose types are declared in the server. Client-facing message types are in the shared code, and server-internal
  ones are in `Backend/Server/`.
- **Action codes** are one registry across the whole game: `MatchActionCodes` (6101 to 6199).
- **Entity kinds** for a game are in the range 100 to 299 (`EntityKindGame`). `CpuNation` is a kind with no entity
  config and no actor. It only makes a CPU nation's id distinct from every player id. Never send a message to one.
- **Client slots** (`ClientSlotGame`) connect an association on the server to the sub-client that receives the
  entity on the client. The SDK's own slots use the low numbers, so the game's start at 20.

## See also

- [`design/matchmaking.md`](design/matchmaking.md): the queue's rules as a player sees them.
- [`design/match.md`](design/match.md): the round, and what the server decides.
