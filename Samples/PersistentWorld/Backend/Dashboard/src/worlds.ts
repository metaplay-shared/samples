// The data of the worlds, from the game's admin API (Backend/Server/AdminApi/Controllers/WorldController.cs and its other parts).
import {
  type SubscriptionOptions,
  getCacheRetentionPolicyKeepForever,
  getCacheRetentionPolicyTimed,
  getFetcherPolicyGet,
  getPollingPolicyOnceOnly,
  getPollingPolicyTimer,
} from '@metaplay/subscriptions'

import type { WorldChat } from './chat'
import type { MapCharacter, MapCrop, MapStack } from './map'
import type { TreasureView } from './treasure'

/**
 * One world in the list, read from the world's database row.
 */
export interface WorldListItem {
  worldId: string
  name: string
  layoutId: string
  /** How many players are in the world, as of its last save; 0 if it isn't running. */
  playersOnline: number
  playerLimit: number
  /** The world's own player limit, or 0 if it uses the configured one. */
  playerLimitOverride: number
  allotmentCount: number
  vacantAllotments: number
  /** When the world last wrote its row. */
  lastUpdatedAt: string
}

/**
 * One allotment of a world, and who owns it.
 */
export interface WorldAllotmentItem {
  /** The allotment's label (case-sensitive), by which the layout's `tileAllotments` names it. */
  label: string
  numTiles: number
  /** The owner's player id, or null while the allotment is vacant. */
  ownerId: string | null
  ownerName: string | null
  boughtAt: string | null
  /** How many crops grow on it. */
  numCrops: number
}

/**
 * Everything that a world's page shows apart from its layout: what the world says about itself, its map, its treasure and its
 * chat.
 * The server asks the world for it, which starts the world if it isn't running.
 */
export interface WorldDetails {
  worldId: string
  name: string
  layoutId: string
  /** The most players that the world holds at once: its own limit, or the configured one. */
  playerLimit: number
  /** The world's own player limit, or 0 if it uses the configured one. */
  playerLimitOverride: number
  createdAt: string
  /** When the world last saved: its own last save since it started, or, before that, the last save in its database row. */
  lastSavedAt: string
  /** Every allotment of the world's layout, in the layout's order, with its owner. */
  allotments: WorldAllotmentItem[]
  /** The characters in the world, by name. */
  characters: MapCharacter[]
  /** The stacks on the ground that haven't expired. */
  groundStacks: MapStack[]
  crops: MapCrop[]
  /** The growth stage of a ripe crop. */
  ripeStage: number
  treasure: TreasureView
  chat: WorldChat
}

/**
 * The answer to creating a world.
 */
export interface CreateWorldResponse {
  worldId: string
  name: string
  /** The id of the map layout the world got: the one asked for, or the one picked at random. */
  layoutId: string
}

/**
 * The answer to renaming a world.
 */
export interface RenameWorldResponse {
  worldId: string
  /** The world's name before the rename. */
  oldName: string
  /** The world's name now: the name that was asked for, trimmed. */
  name: string
}

/**
 * The answer to checking a world's new name, which the rename checks as the operator types it.
 */
export interface ValidateWorldNameResponse {
  nameWasValid: boolean
  /** Why the name can't be the world's new name, such as that it is too long, or null when it can. */
  reason: string | null
}

/**
 * The rules for what an operator can create a world with.
 */
export interface CreateWorldRules {
  maxNameLength: number
  /** The ids of the map layouts in game config, in its order, which a world can be created with. */
  layoutIds: string[]
}

/**
 * The subscription to the list of worlds, with the most vacant allotments first.
 * The server lists at most 1000 worlds (WorldController.MaxListedWorlds), leaving out those with the fewest vacant
 * allotments.
 */
export function getAllWorldsSubscriptionOptions(): SubscriptionOptions<WorldListItem[]> {
  return {
    permission: 'api.worlds.view',
    pollingPolicy: getPollingPolicyTimer(5000),
    fetcherPolicy: getFetcherPolicyGet('/worlds'),
    cacheRetentionPolicy: getCacheRetentionPolicyKeepForever(),
  }
}

/**
 * The subscription to the rules for creating a world.
 * It fetches them only once. The name limit is fixed, but the layouts come from the active game config, so the form shows a newly
 * published config's layouts only after the dashboard is reloaded.
 */
export function getCreateWorldRulesSubscriptionOptions(): SubscriptionOptions<CreateWorldRules> {
  return {
    permission: 'api.worlds.create',
    pollingPolicy: getPollingPolicyOnceOnly(),
    fetcherPolicy: getFetcherPolicyGet('/worlds/createRules'),
    cacheRetentionPolicy: getCacheRetentionPolicyKeepForever(),
  }
}

/**
 * The subscription to everything that a world's page shows apart from its layout.
 * Each card on the page subscribes to it, and they share its polling.
 * The server keeps the world running while the page polls it.
 * @param worldId The world's entity id, such as `World:0123456789`.
 */
export function getSingleWorldSubscriptionOptions(worldId: string): SubscriptionOptions<WorldDetails> {
  return {
    permission: 'api.worlds.view',
    pollingPolicy: getPollingPolicyTimer(5000),
    fetcherPolicy: getFetcherPolicyGet(`/worlds/${worldId}`),
    cacheRetentionPolicy: getCacheRetentionPolicyTimed(10000),
  }
}
