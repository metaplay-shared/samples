# Worlds

A world is one shared, persistent place that players can join and do operations in. In-game, worlds are called "clearings", per the game's theme.

Objects that reside in the world are in its state, `WorldModel`: allotment ownerships, crops, items on the ground, the characters of players currently in it, ongoing trades, and so on. Some immutable data is not stored in it: the tilemap comes from the game config, and the `WorldModel` has just a `LayoutId` reference to it, which is set when the world is created and never changes.

Operations that happen in the world are `WorldAction`s: dropping an item on the ground, trade actions, digging for a hidden treasure, and so on.

Each world is a persisted multiplayer entity of the Metaplay SDK: each has a server actor that owns the authoritative `WorldModel`, keeps it in
a database row of its own, and sends every change to the clients in the world as actions, which each client runs on its own
copy.

Players come and go, but a world exists and keeps its state even after all players have left. The server-side actor stops running when nobody is in it and starts again when someone needs it. Players discover worlds based on the database without needing to wake up the actor.

This doc covers how a world is created, found, joined and left, how it
decides whether a player is allowed in, what the world does over its life, and how its actions work. What happens to the player's belongings while they are in a world is described in [`custody.md`](custody.md).

## The pieces

| Piece | Where | What it is |
| --- | --- | --- |
| `WorldModel` | [`WorldModel.cs`](../SharedCode/World/WorldModel.cs) | The world's state. The server and every client in the world each hold a copy. Parts of it are shared, parts private to one player and parts server-only. |
| `WorldActor` | [`WorldActor.cs`](../Backend/Server/World/WorldActor.cs) and its partial files | The server side: owns the authoritative model, admits players, issues the server's actions and saves. |
| `PersistedWorld` | [`WorldActor.cs`](../Backend/Server/World/WorldActor.cs) | The database row (table `Worlds`): the saved model, plus summary columns for the world list. |
| `WorldAdmissions` | [`WorldAdmissions.cs`](../Backend/Server/World/WorldAdmissions.cs) | The actor's bookkeeping for who can enter: reservations and ongoing sessions. |
| `PlayerActor` | [`PlayerActor.cs`](../Backend/Server/Player/PlayerActor.cs) | Takes the player's session into a world and out of it. |
| `WorldClient` | [`WorldClient.cs`](../WebClient/Services/WorldClient.cs) | The web client's copy of the world it is in, freshly copied from the server each time the player joins the world, and updated by `WorldAction`s while they are in it. |

The model's members fall into four kinds, by whether they are saved and which clients get them:

| Kind | Example members | Behavior |
| --- | --- | --- |
| Shared and saved | `Name`, `LayoutId`, `AllotmentOwners`, `Crops`, `Treasure`, `MerchantStock` | What the place is. Every client gets it, and it survives a restart. |
| Shared, not saved (`[Transient]`) | `Characters`, `Chat`, the trades under way | Who is here and what they are doing. A world loaded from its row starts with nobody in it, no chat and no trades. |
| Private to each player (`[ServerOnly]`) | `Custody` | The belongings of the players in the world. The server has everyone's, and each client only its own player's. |
| Server-only (`[ServerOnly]`) | `CheckOuts`, `TreasureSecrets`, `IsServerCopy` | What only the server may know, such as where the treasure is. |

To the SDK, the last two kinds are the same: `[ServerOnly]` members, which no client gets
([`hidden-information.md`](hidden-information.md#how-the-model-splits-it)). The world then gives each client its own
player's part of `Custody` itself, as the member's private state.

## Creating a world

Worlds are created on request. An operator creates one from the Worlds page of the LiveOps Dashboard, choosing a name and a layout or leaving them to chance. Where development features are on (in local and development servers, but not in production),
the player action `PlayerCreateWorld` does the same and takes the player into the new world. Both go through
`WorldCreation.CreateWorldAsync` ([`WorldCreation.cs`](../Backend/Server/World/WorldCreation.cs)):

1. If no layout or name was given, they are picked at random from the game config.
2. It creates the database row with the SDK's `DatabaseEntityUtil.CreateNewEntityAsync<PersistedWorld>`, which gives the
   world its id. Most of the row is unpopulated at this point.
3. It asks the new world to set itself up, with the SDK's `InternalEntitySetupRequest` carrying `WorldSetupParams` (name,
   layout, player limit). The actor starts, and `SetUpModelAsync` fills in the model. The SDK saves a newly set-up world at
   once, so it will show up in the world list from then on.

A row that was created but never set up has no name and no model: the list query leaves it out, and a join to it fails as
`NotFound`.

The sample does not require world names to be unique. A real game wanting that might implement it with a database table keyed by the taken names. In any case, unique names are not a technical requirement, because a world is identified by its `EntityId`, not its name.

The sample creates worlds only upon the above-mentioned explicit requests, to keep it simple. A real game might create them automatically when it detects that more are needed to accommodate players.

## Finding a world: the world list

The world list is built from the worlds' database rows, so listing worlds doesn't wake up their actors.

**Each world writes its own summary.** Besides the saved model in the `Payload` column, each row (`PersistedWorld`) has
summary columns, such as `Name`, `PlayersOnline` and `VacantAllotments`, which the actor fills in every time it saves
(`WorldActor.CreatePersisted`). The list query reads only those columns, never the potentially large `Payload`:
`QueryWorldsByVacantAllotmentsAsync` takes the worlds with the most vacant allotments from each database shard, through an
index on `VacantAllotments`. The counts are as of each world's last save, so the list is only a guide: a world listed with
room can be full by the time the player taps it, and the world itself decides, as the next section shows. A world that
stopped without a final save, such as after a crash, counts nobody online once its row is older than
`WorldList.StaleAfter`.

**A player's own worlds are always listed.** A player who owns an allotment in a world must be able to get back to it,
however few vacant allotments it has. When the client asks for the list (`PlayerRequestWorldList`), the player's actor
(`PlayerActor.SendWorldListToClient`) adds those worlds to the query's result and lists them first
([`WorldList.cs`](../Backend/Server/World/WorldList.cs)). They are never full for the player, because an owner always gets
in ([below](#capacity-owners-always-get-in)).

## Joining a world

A join takes the player's session into the world and the player's belongings into the world's custody, and the character
appears only once both have happened. The steps, with the actor that takes each:

1. **The client asks.** It runs the player action `PlayerJoinWorld`
   ([`PlayerActions.cs`](../SharedCode/Player/PlayerActions.cs)). On the server, the action triggers the joining procedure (`PlayerActor.JoinWorld`).
2. **The player's actor checks.** Before starting the joining, the server makes sure that certain preconditions are fulfilled (`PlayerActor.CanStartJoin`).
3. **The player's actor asks the world for a place** (`InternalWorldJoinRequest`). The ask starts the world if it isn't
   running.
4. **The world decides** (`WorldActor.HandleInternalWorldJoinRequest`). It refuses a visitor who doesn't fit
   ([below](#capacity-owners-always-get-in)). For a player it lets in, it reserves a place for a while
   (`WorldActor.ReservationDuration`), under a fresh token for this join.
5. **The player's actor associates the session with the world**, with the SDK's `AddEntityAssociation` carrying the
   token, and sends the player's belongings into the world's custody under the same token: the check-in
   ([`custody.md`](custody.md)).
6. **The session subscribes** to the world, and takes the place reserved for its token (`WorldAdmissions.TryEnter`). A
   session without a reservation is refused, so a join request is the only way in. The client receives the world's model.
7. **The character arrives** once the session has subscribed and the world has the belongings (`WorldActor.TryArrive`,
   with the server action `WorldPlayerArrived`). Until then the client shows the entering screen.

A join that the player's actor or the world refuses ends with a `WorldJoinFailed` message to the client, whose reason
(`WorldJoinFailure`) the world list shows. A successful join needs no message: the client sees the world arrive.

**Why a reservation and a token.** A join request isn't a subscription, so the world has to hold the place until the
session arrives, and know which arrival the place is for. Every place, session and check-in is tied to the token of one
join rather than just to the player's id, so that a reservation or a check-in left over from an earlier join of the same
player never counts for the current one. The same token is the custody token that keeps the player's belongings in one
place at a time ([`custody.md`](custody.md)).

**Who is in the world.** A player can be in one of three states, which all take up room:

| State | Recorded in | The client |
| --- | --- | --- |
| Place reserved | `WorldAdmissions` reservation | Its session hasn't subscribed to the world. |
| Session waiting for the check-in | `WorldAdmissions` session | Has the world's model, without its own character. |
| Present | `WorldModel.Characters` | Shows the world, with its character on the map. |

Only present players are counted in the row's `PlayersOnline` and seen by other players.

## Capacity: owners always get in

A world holds at most `MaxPlayersPerWorld` players, or its own limit, which only the development create sets. An owner,
a player who owns an allotment in the world, always gets in. Visitors share the rest: the player limit minus the number of
owned allotments, whether their owners are online or not (`WorldModel.GetVisitorRoom`). With a limit of 20 and 3 owned
allotments, 17 visitors fit.

Room is kept for offline owners so that visitors can never fill a world and lock an owner out of their own allotment. Only
owned allotments count, rather than all of them, so that an allotment changing hands never pushes anyone over a limit (a
buyer takes an owner's place and frees a visitor's, and a seller the reverse), and so that a world with many vacant
allotments lets in more of the visitors who might buy them.

`WorldModel.CanAdmit` decides a join, counting the other visitors who have a place, reserved or in a session. The rule lives
in the shared model, so the world list applies the same arithmetic to the row's counts. Buying and selling allotments is in
[`allotments.md`](allotments.md).

## Leaving, and coming back

**Leaving.** The client runs `PlayerLeaveWorld`, and the player's actor removes the session's association with the world.
The SDK ends the session's subscription, and the world takes the player out (`OnParticipantSessionEnded`): it removes their
character with `WorldPlayerLeft` and checks their belongings out. The client shows the leaving screen until the belongings
are home ([`custody.md`](custody.md)).

**A session that ends** in a world, because the player closed the game or the connection was gone for longer than the
session lingers, takes the same path, because the association ends with the session. While the session lingers, the
character stays, marked as away ([`presence-and-movement.md`](presence-and-movement.md#away)).

**Coming back.** Every session starts outside any world. If the last one ended in a world, the player is taken back with an
ordinary join: the player's check-in records the world in `PlayerModel.WorldToRejoin`, and once the belongings are home, the
client joins that world (`MetaplayClientService.Rejoining`, [`client.md`](client.md#the-client-service)). The
join clears `WorldToRejoin`, so a world that turns the player away isn't tried again.

A player is in at most one world at a time, and only goes into one with all of their belongings home, so a world never has
in custody the belongings of a player who is in another.

## The world's life

**It starts when something needs it.** The actor starts on the first message for the world: a join request, a player's
actor asking for its belongings back ([`custody.md`](custody.md)), or an operator's request from the dashboard. As it takes
up its model, it marks the copy as the server's (`IsServerCopy`). The SDK moves a loaded model's clock on to the present,
and nothing needs catching up tick by tick, because everything that changes with time is worked out from the time. Then
`OnEntityInitialized` deals with what the time away did: it updates the treasure, removes the ground items that have
expired, and checks out every player's belongings in custody, since nobody is in a world that is just starting.

**It ticks.** `WorldModel.TicksPerSecond` is 10, which sets the resolution of the world's time: an action is stamped with
the time of the tick it runs at. While players are in the world, the actor sends the ticks to the clients every
`GameTimings:WorldTickIntervalWithClients`, and runs and sends an action the moment it arrives. Very little happens on a tick:
characters' positions and crops' growth are worked out from the time, so the only tick work is ending a trade whose traders
walked apart ([`trading.md`](trading.md)). How the client draws between these updates is in
[`presence-and-movement.md`](presence-and-movement.md#drawing-between-updates).

**It saves often enough to keep its row fresh:**

- periodically while it runs (the SDK's periodic save, `WorldActor.SnapshotInterval`);
- soon after a player arrives or leaves, so that the row's player counts follow;
- at once on a rename;
- before custody's deliveries and answers, as custody requires ([`custody.md`](custody.md));
- and a final save as the actor stops.

After each save, the world updates the mirror of each player whose belongings in custody the save changed
(`WorldActor.TellMirrors`, [custody's mirror](custody.md#the-mirror)). A crash loses what happened since the world's last
save, and the belongings in its custody go back to that save together with the world, so nothing ends up in two places.

**It stops when it is empty,** a few seconds after its last subscriber has gone (`GameTimings:WorldEmptyLinger`). A player
whose session lingers is still a subscriber, so an away player keeps the world running, and a reserved place keeps it
running too, so that it doesn't stop under a join on its way.

**It restarts onto a new game config** when one is published, which costs the players in it a reconnect
([`content-and-config-updates.md`](content-and-config-updates.md#how-a-running-world-takes-a-new-config)).

**If it crashes,** the actor stops without a final save. The sessions in it end, and its next start is from its last save.

## World actions

Everything that changes a world's shared state is a world action ([`WorldActions.cs`](../SharedCode/World/WorldActions.cs)).
The server runs it first, and then every client in the world runs the same action on its own copy, at the same point on the
world's timeline, so every copy agrees, and the SDK's checksums catch a copy that doesn't. There are two kinds:

| Kind | Base class | Who issues it | Examples |
| --- | --- | --- | --- |
| Server action | `WorldServerAction` (the SDK's `LeaderSynchronized`) | The world's actor, with `ExecuteAction` | `WorldPlayerArrived`, `WorldPlayerLeft`, `WorldPlayerAway`, `WorldRename`, `WorldCheckOut`, `WorldPostChatMessage`, `WorldBuryTreasure`, `WorldRemoveExpiredGroundItems` |
| Client action | `WorldClientAction` (the SDK's `FollowerSynchronized`) | A player's client, with `MetaplayClientService.EnqueueWorldAction` | `WorldMoveCharacter`, `WorldDropItems`, `WorldPlantSeed`, `WorldBuyAllotment`, `WorldDig`, the trade and merchant actions |

**A client action is always its sender's.** The server prepares every client action before it runs it
(`WorldActor.ValidateClientOriginatingAction`, then the action's `ValidateOnServer`):

1. It fills in the sender, `PlayerId`, so a client can't act as another player.
2. If the sender's character is in the world, `AugmentOnServer` fills in what only the server may decide, overwriting
   anything the client put there: the route of a move ([`presence-and-movement.md`](presence-and-movement.md#click-to-move)),
   what a dig turns up ([`treasure.md`](treasure.md)), and whether a trade's confirmation completes it
   ([`trading.md`](trading.md)).

As the action runs, on every copy alike, the base class refuses it unless the sender's character is in the world.

The client doesn't run its own world action ahead of the server: its copy changes when the action comes back from the
server, a round trip after the player tapped. A refused action is sent back only to its sender, and every other client gets
a no-op in its place. The model doesn't show a refusal, so actions report what they did, or why they didn't, through the
model's client listener (`IWorldModelClientListener` in [`WorldModelListeners.cs`](../SharedCode/World/WorldModelListeners.cs)),
such as `OnMoveRefused`.

**The server's own parts.** Actions do server-only work, such as queuing a check-out or recording where the treasure is,
only on the server's copy (`IsServerCopy`). That work changes only `[ServerOnly]` state, so every copy still agrees on
everything checksummed. The actor hears of what an action did that it must react to, such as a treasure being found, through
the server listener (`IWorldModelServerListener`). Actions on the players' belongings in custody implement
`IBelongingsInCustodyAction` and follow rules of their own, in
[`hidden-information.md`](hidden-information.md#writing-a-world-action).

**Chat is a message, not an action.** A client sends a chat line as the `WorldSendChat` message, so that the world can check
it and pass it through its filter before it posts the line with a server action ([`chat.md`](chat.md)).

**Adding a world action:** derive from `WorldClientAction` (or `WorldServerAction`), give it a code in
[`ActionCodes.cs`](../SharedCode/TypeCodes/ActionCodes.cs), make all of its checks before it changes anything, and decide
in `AugmentOnServer` anything a client mustn't choose. A refusal the player should hear of needs a listener hook. An action
on the belongings in custody has more to it, in
[`hidden-information.md`](hidden-information.md#writing-a-world-action). Test it the way the feature tests do: run it on the
server's copy, send it and a copy of the model over the network's serialization, and run it on the client's copy too, as
`WorldMovementTests` does for a move.

## What the SDK gives, and what the game adds

| Concern | The SDK | The game |
| --- | --- | --- |
| The entity | `PersistedMultiplayerEntityActorBase`, `PersistedEntityConfig`, the setup request, saving and loading, the final save, stopping when empty, wakelocks | The setup parameters, the summary columns (`CreatePersisted`), when to save, the tick and linger settings (`GameTimingOptions`) |
| Getting a session into a world | Associations (`AddEntityAssociation`, `removeOnSessionEnd`), client slots, the session's subscription, `OnClientSessionStart` and `OnParticipantSessionEnded`, `MultiplayerEntityClientBase` on the client | The join request, reservations and custody tokens, refusing a session without a place, a character only once the check-in is accepted (`WorldAdmissions`) |
| Shared state | `MultiplayerModelBase`, ticks, server and client actions, `ValidateClientOriginatingAction`, checksums, `[ServerOnly]` and `[Transient]`, member private state and `ExecuteActionPerMember` | `WorldClientAction` (the sender, `AugmentOnServer`, the presence check), the listener hooks, `IsServerCopy` |
| A client's state | App status notifications (`OnClientAppStatusChanged`), the session linger | The away flag on the character |
| Finding worlds | The database shards and Dapper access | The world list: columns, index, query across shards, list rules |
| Config updates | Publishing a config, the "game config updated" end of session | The world's check, and the restart that ends its sessions with that reason |

The SDK's guide to multiplayer entities,
[Introduction to Multiplayer Entities](https://docs.metaplay.io/feature-cookbooks/custom-multiplayer-features/introduction-to-multiplayer-entities),
builds a smaller entity on the same parts.

## Adapting it

- **A world is as big as a client can hold.** Every client in a world has the whole model, every character, crop and ground
  stack included. Keep worlds small enough for that, or split a large place into several worlds.
- **Joining goes through the player's actor,** because that is where the player's own state is: it refuses a join that the
  player's state doesn't allow, and associates the session only once the world has said yes. A game with parties or
  invitations would add its checks there.

## Tests

- [`WorldCapacityTests`](../Backend/SharedCode.Tests/WorldCapacityTests.cs) and
  [`WorldModelTests`](../Backend/SharedCode.Tests/WorldModelTests.cs): the capacity rule and the model.
- [`WorldAdmissionsTests`](../Backend/Server.Tests/WorldAdmissionsTests.cs): reservations, tokens, sessions and arrivals.
- [`WorldListTests`](../Backend/Server.Tests/WorldListTests.cs): list entries, staleness and order.
- End-to-end: [`WorldTests`](../WebClient.Tests/WorldTests.cs) (create, list, join, leave, full worlds, reloads),
  [`RejoinTests`](../WebClient.Tests/RejoinTests.cs), [`WorldConfigRestartTests`](../WebClient.Tests/WorldConfigRestartTests.cs)
  and [`WorldCrashTests`](../WebClient.Tests/WorldCrashTests.cs).

## See also

- [`presence-and-movement.md`](presence-and-movement.md): the characters in a world, and how they move.
- [`custody.md`](custody.md): the belongings that a world has in custody while their players are in it.
- [`dashboard.md`](dashboard.md): the operators' Worlds pages.
- [`client.md`](client.md): the client's screens for the world list, entering, leaving and rejoining.
