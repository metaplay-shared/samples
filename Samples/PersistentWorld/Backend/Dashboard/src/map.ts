// The data of a world's map: its layout, from the game config (the SDK's game data, `MapLayouts`), and what lies, grows and
// stands on it, which comes with the rest of the world's details from the game's admin API (worlds.ts,
// Backend/Server/AdminApi/Controllers/WorldController.Page.cs).

export interface MapTile {
  x: number
  y: number
}

/**
 * One stack of items on the ground.
 */
export interface MapStack {
  id: number
  x: number
  y: number
  itemId: string
  name: string
  icon: string
  count: number
  droppedBy: string
  /** The name of the player who dropped the stack, if the world knows it. */
  droppedByName: string | null
  /** When the stack expires, or null on an owned allotment, where stacks never expire. */
  expiresAt: string | null
}

/**
 * One crop, named after the produce it is harvested into.
 */
export interface MapCrop {
  x: number
  y: number
  seedId: string
  produceId: string
  name: string
  icon: string
  /** The crop's growth stage, from 0 up to the world details' `ripeStage`, which it reaches when it is ripe. */
  stage: number
  isRipe: boolean
  plantedBy: string
  plantedAt: string
  ripeAt: string
}

/**
 * One character, at the tile it stands on.
 */
export interface MapCharacter {
  playerId: string
  name: string
  x: number
  y: number
  isAway: boolean
  isMoving: boolean
}

/**
 * A tile where a treasure can be buried, and the label of the hints that point to it.
 */
export interface MapTreasureSpot {
  tile: MapTile
  label: string
}

/**
 * A map layout as the game config has it (`MapLayoutInfo` in SharedCode/World/MapLayout.cs), with the members the map card
 * uses.
 * It doesn't change while a world runs.
 */
export interface MapLayoutConfig {
  id: string
  width: number
  height: number
  /** Each tile's type, such as `Grass`, row by row from the top: the tile at (x, y) is element `y * width + x`. */
  tiles: string[]
  /** Which allotment each tile is on, laid out like `tiles`: the allotment's label, or null for a tile on no allotment. */
  tileAllotments: Array<string | null>
  spawn: MapTile
  /**
   * The tiles a treasure can be buried on.
   * They are server-only config: game clients don't get them, but the dashboard reads the server's copy of the config.
   */
  treasureSpots: MapTreasureSpot[]
}
