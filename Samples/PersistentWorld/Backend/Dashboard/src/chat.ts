// The data of a world's recent chat, which comes with the rest of the world's details (worlds.ts), from the game's admin API
// (Backend/Server/AdminApi/Controllers/WorldController.Page.cs).

/**
 * One message in a world's chat.
 */
export interface ChatMessageItem {
  /** The message's number in the world's chat, counting from 1 each time the world starts. */
  id: number
  /** The sender's player id, or null for a line the world adds itself. */
  senderId: string | null
  /** The sender's name when they sent it, or null for a line the world adds itself. */
  senderName: string | null
  text: string
  /** When the world received the message. */
  sentAt: string
  /** Whether the world added this line itself, such as who found a treasure, rather than a player sending it. */
  isSystemLine: boolean
}

/**
 * A world's recent chat: the messages that the world keeps.
 * Chat isn't saved, so it has none from before the world last started.
 */
export interface WorldChat {
  /** How many of its most recent messages a world keeps. */
  recentMessages: number
  /** The messages, oldest first. */
  messages: ChatMessageItem[]
}
