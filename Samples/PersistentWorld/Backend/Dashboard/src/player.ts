// The parts of a player's model that the game's cards on the player's page read (PlayerModel in SharedCode/Player/PlayerModel.cs),
// from the SDK's player details. The SDK's admin API serializes the model with each member under its C# name in camelCase, an
// entity id or a string id as a string, and a time as an ISO 8601 string.

/**
 * The player's model, with only the members that the game's cards read.
 */
export interface PlayerModelJson {
  /**
   * The player's belongings at "home", in the player's model itself (PlayerModel.Belongings).
   * While a world has the belongings in custody, this holds only what reached home in the meantime.
   */
  belongings: BelongingsJson
  /** The player's side of custody (PlayerModel.Custody). */
  custody: PlayerCustodyJson
}

/**
 * A player's belongings (Belongings in SharedCode/Player/Belongings.cs): the inventory, what the player wears, and the allotments
 * the player owns.
 */
export interface BelongingsJson {
  inventory: {
    /** How many of each item type, by the item type's id. Coins are an item like any other. */
    items: Record<string, number>
  }
  outfit: {
    /** The item type of the garment worn in each clothing slot, by the slot's id. */
    worn: Record<string, string>
  }
  /** The allotments the player owns, in all worlds. */
  allotments: OwnedAllotmentJson[]
}

/**
 * One allotment that a player owns.
 */
export interface OwnedAllotmentJson {
  worldId: string
  /** The allotment's label in that world. */
  allotment: string
}

/**
 * The player's side of custody (PlayerCustody in SharedCode/Custody/CustodyModel.cs).
 */
export interface PlayerCustodyJson {
  /** The world that has the player's belongings in custody, or `None` while they are at home. */
  worldId: string
  /** That world's name as of the check-in, or null while the belongings are at home. */
  worldName: string | null
  /**
   * When the belongings were as the mirror shows them: the time of the check-in, or of the world's last save that changed them.
   * It is the epoch while the belongings are at home.
   */
  mirrorAsOf: string
  /** The "mirror": the player's copy of the belongings that the world has in custody, or null while they are at home. */
  belongingsMirror: BelongingsJson | null
}

/**
 * Returns the world that has the player's belongings in custody, or undefined while the belongings are at home.
 */
export function tryGetCustodianWorld(model: PlayerModelJson): string | undefined {
  if (model.custody.worldId === 'None') return undefined
  return model.custody.worldId
}

/**
 * An item type as the game config has it (ItemInfo in SharedCode/Items/ItemConfig.cs), with the members that the cards show.
 */
export interface ItemInfoJson {
  displayName: string
  /** A short string to show for the item, usually one emoji. */
  icon: string | null
}

/**
 * A clothing slot as the game config has it (ClothingSlotInfo in SharedCode/Appearance/ClothingSlots.cs), with the member that the
 * cards show.
 */
export interface ClothingSlotInfoJson {
  /** The slot's name, such as "Head". */
  displayName: string
}

/**
 * Returns how the cards show an item type: its icon and display name from the game config's `Items`.
 * An item type that the config doesn't have, or one shown before the config has loaded, is shown by its id, with no icon.
 * @param items The game config's `Items`, by item type id, or undefined before the config has loaded.
 * @param itemId The item type's id.
 */
export function describeItem(
  items: Record<string, ItemInfoJson> | undefined,
  itemId: string
): { displayName: string; icon: string } {
  const item = items?.[itemId]
  if (!item) return { displayName: itemId, icon: '' }
  return { displayName: item.displayName, icon: item.icon ?? '' }
}
