# Chat

Each world has a chat: players in it send short lines that everyone in the world sees, both in a chat sheet and as speech
bubbles over the characters. Three things make it worth a look. A message goes to the world as a plain message rather than a
world action, so nothing of it reaches the other clients until the world has checked it. The server passes every message
through an asynchronous filter hook (`IChatFilter`) before posting it, and keeps each sender's messages in order even when
filtering finishes out of order; the sample's filter lets everything through. And the chat is part of the world's model,
sent to clients and checksummed like the rest of it, but never saved.

## The pieces

| Where | What |
| --- | --- |
| [`ChatMessages.cs`](../SharedCode/Chat/ChatMessages.cs) | `WorldSendChat`, the message a client sends. |
| [`ChatActions.cs`](../SharedCode/Chat/ChatActions.cs) | `WorldPostChatMessage` and `WorldChatRefused`, the server actions that post a message or tell its sender why not. |
| [`WorldChat.cs`](../SharedCode/Chat/WorldChat.cs) | The world's recent messages (`WorldModel.Chat`). |
| [`ChatText.cs`](../SharedCode/Chat/ChatText.cs), [`ChatRateLimit.cs`](../SharedCode/Chat/ChatRateLimit.cs) | The rules for a message's text, and the rate limit, shared by the server, the web client and the bots. |
| [`WorldActor.Chat.cs`](../Backend/Server/Chat/WorldActor.Chat.cs) | The world's actor: checks, rate limit, filter, post. |
| [`ChatFilter.cs`](../Backend/Server/Chat/ChatFilter.cs) | The filter hook, `IChatFilter`, and the stub that passes everything, `PassThroughChatFilter`. |
| [`ChatFilterQueue.cs`](../Backend/Server/Chat/ChatFilterQueue.cs), [`ChatRateLimits.cs`](../Backend/Server/Chat/ChatRateLimits.cs) | Per-sender ordering, and the per-player rate limiters. |
| [`WebClient/Components/Chat/`](../WebClient/Components/Chat/) | The chat sheet, the unread count and the speech bubbles. |

## Sending a message, step by step

1. **The client checks the text** (`ChatText.Check`) and its own rate limit. If either says no, it sends nothing and tells
   the player why.
2. **The client sends `WorldSendChat`**, a message to the world's actor.
3. **The world's actor checks it again** (`WorldActor.HandleWorldSendChat`). It drops a message whose text breaks the rules
   or whose sender isn't in the world, and refuses one over the sender's rate limit.
4. **The filter runs.** The actor starts `IChatFilter.FilterAsync` and doesn't wait for it: the filter's answer comes back as
   a message of its own, and the actor handles other messages meanwhile.
5. **The world posts it, or refuses it.** If the filter returns a text, the actor posts it with the server action
   `WorldPostChatMessage`, which every client in the world runs. If the filter refuses the message, or throws, the message is
   refused.

A refusal is a `WorldChatRefused` action that only the sender's client runs (`ExecuteActionPerMember`), so no other client
learns of the message. It carries the text back, so that the player can send it again.

**Why a message and not an action.** A world client action reaches every client once the world accepts it, carrying what the
sender wrote. A chat message has to be checked first by a filter that may take its time, for example asking an external
service, and what is posted may differ from what was written. As a message, it stays on the server until the world has
decided, and only the text the filter returned ever reaches other clients.

## Order

A filter may finish a sender's second message before their first. `ChatFilterQueue` holds each sender's messages in the
order they were sent, and a message still being filtered holds back the messages sent after it. Messages from different
senders don't wait for each other.

## Who sees what

| Who | Sees |
| --- | --- |
| Everyone in the world | Every posted message: who sent it, under what name, the text and the time. Also the world's own "system lines", such as who found a treasure ([`treasure.md`](treasure.md)). |
| A player who arrives | The recent messages, which come with the rest of the world's model. |
| The sender alone | Why their message was refused, for the rate limit or the filter. |
| Nobody | A message the world drops or the filter refuses. |
| Operators | The recent messages, on the world's page in the LiveOps Dashboard. |

## The chat's state

`WorldChat` ([`WorldChat.cs`](../SharedCode/Chat/WorldChat.cs)) holds the last `ChatRecentMessages` messages. Each
`WorldChatMessage` has a numbered id, which lets a client tell which messages it has seen, and keeps the sender's name as it
was when they sent it, so a message reads the same after the sender has left or renamed themselves.

The chat is `[Transient]` on the model: it goes to clients and into the checksums like any other state, but it is never saved.
A world that stops and starts again has an empty chat. A lost message is fine for a casual chat. There is one chat per world,
with no private messages or chat between worlds, to keep the sample simple.

## The rate limit

The rate limit (`ChatRateLimit`) is a token bucket ([`TokenBucket.cs`](../SharedCode/TokenBucket.cs)) of
`ChatMessagesPerMinute` messages a minute, in bursts of `ChatBurst`: a player can send `ChatBurst` messages at once, and
after that keeps to `ChatMessagesPerMinute`. The bucket uses exact integer arithmetic, so it gives the same answer
everywhere. Three parties keep one:

- **The world's actor** keeps one per player (`ChatRateLimits`), and its answer is the one that counts. It keeps a player's
  bucket after they leave, so leaving and coming back doesn't refill it.
- **The web client** keeps its own, so that it can tell the player at once that a message is too soon.
- **Each bot** keeps its own, so that it doesn't send messages the world would refuse ([`bots.md`](bots.md#chat)).

## The filter hook

`IChatFilter` ([`ChatFilter.cs`](../Backend/Server/Chat/ChatFilter.cs)) is the place to check what players write before it is
posted:

```csharp
public interface IChatFilter
{
    Task<string> FilterAsync(EntityId sender, string text);
}
```

It returns the text to post, or null to refuse the message. The text may differ from what the player wrote, for example with
offensive words masked, but it must still pass `ChatText.Check`: the world posts what the filter returns as it is. It is
asynchronous so that it can ask an external moderation service without holding up the world's actor.

The sample's filter is a stub, `PassThroughChatFilter`, which allows every message as it is. The world's actor creates it in
[`WorldActor.Chat.cs`](../Backend/Server/Chat/WorldActor.Chat.cs) (`_chatFilter`); a game replaces it there with its own.

## No moderation

To keep the sample simple, the chat has no moderation: no reporting, muting or blocking, no removing a message, and no record of
what was said beyond the world's last few messages. Operators can read a world's recent chat, but can't act on it.

A real game would add, as it needs:

- a real filter behind `IChatFilter`, with a word list or a moderation service;
- a check of which characters a text has, and normalizing its Unicode form, in `ChatText.Check`;
- a saved log of messages for moderators, since the world keeps only the last few;
- reporting, muting and chat bans, with the check for a ban in `HandleWorldSendChat`.

## The web client

[`ChatHud.razor`](../WebClient/Components/Chat/ChatHud.razor) is the Chat button, with a count of unread messages, and the chat
sheet it opens: the messages, with each sender's name in a colour of its own ([`ChatStyle.cs`](../WebClient/Components/Chat/ChatStyle.cs)),
and a field to write in, with a note when a message is refused.

- **The unread count** ([`ChatReadMarker.cs`](../WebClient/Components/Chat/ChatReadMarker.cs)) counts the messages that
  the player hasn't seen, the world's system lines included but not their own: those since they entered the world and
  since the chat sheet was last open.
- **Speech bubbles** ([`ChatBubbles.cs`](../WebClient/Components/Chat/ChatBubbles.cs)) show each sender's newest message over
  their character for `ChatBubbles.ShownFor`. They are worked out from the world's chat and the time alone, so they keep no
  state of their own.

## Operators

The world's page in the LiveOps Dashboard has a read-only Chat card
([`WorldChatCard.vue`](../Backend/Dashboard/src/views/WorldChatCard.vue)) with the world's recent messages, each sender linked
to their player page. The messages come with the rest of the world's details (`GET /api/worlds/{id}`,
[`WorldController.Page.cs`](../Backend/Server/AdminApi/Controllers/WorldController.Page.cs)), which take the `api.worlds.view`
permission. More on the dashboard is in [`dashboard.md`](dashboard.md).

## Config

In [`Global.csv`](../GameConfigSource/Global.csv), checked at build by
[`ChatConfigValidation.cs`](../SharedCode/Chat/ChatConfigValidation.cs):

| Member | Meaning |
| --- | --- |
| `ChatMaxMessageLength` | The longest message, in characters, once trimmed. |
| `ChatRecentMessages` | How many messages a world keeps. |
| `ChatMessagesPerMinute` | The long-run rate limit. |
| `ChatBurst` | How many messages a player can send at once. |

## Tests

- [`ChatTests.cs`](../Backend/SharedCode.Tests/ChatTests.cs) (shared-code unit tests): posting, the sender's name, a client's
  copy that agrees, a sender who left while the filter worked, a refusal that only the sender hears, the text's length, the
  window of recent messages, and a saved world with no chat.
- [`ChatFilterQueueTests.cs`](../Backend/Server.Tests/ChatFilterQueueTests.cs) and
  [`ChatRateLimitsTests.cs`](../Backend/Server.Tests/ChatRateLimitsTests.cs) (server unit tests): the ordering, and the
  per-player limiters.
- Browser tests: [`ChatTests.cs`](../WebClient.Tests/ChatTests.cs) for players chatting,
  [`DashboardChatTests.cs`](../WebClient.Tests/DashboardChatTests.cs) and
  [`WorldChatAdminApiTests.cs`](../WebClient.Tests/WorldChatAdminApiTests.cs) for the dashboard.
  [`ChatBubblesTests.cs`](../WebClient.Tests/ChatBubblesTests.cs) and
  [`ChatReadMarkerTests.cs`](../WebClient.Tests/ChatReadMarkerTests.cs) test the bubbles and the unread count without a browser
  ([`testing.md`](testing.md#client-tests-without-a-browser)).

## See also

- [`worlds.md`](worlds.md): world actions, and why the server's own actions reach every client.
- [`hidden-information.md`](hidden-information.md): per-member actions, which only one client runs.
- [`bots.md`](bots.md#chat): bots that chat.
- [`dashboard.md`](dashboard.md): the world's page.
