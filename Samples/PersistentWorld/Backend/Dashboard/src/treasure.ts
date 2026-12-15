// The data of a world's buried treasure, which comes with the rest of the world's details (worlds.ts) and as the answer to the
// treasure's controls, from the game's admin API (Backend/Server/AdminApi/Controllers/WorldController.Treasure.cs).

/**
 * A tile of a world's map.
 */
export interface TreasureTile {
  x: number
  y: number
}

/**
 * One item type a treasure holds, and how many.
 */
export interface TreasureContentItem {
  itemId: string
  name: string
  icon: string
  count: number
}

/**
 * A world's treasure, including what players never see, such as its tile.
 */
export interface TreasureView {
  isBuried: boolean
  treasureId: number
  hintLabel: string | null
  /** The hint as players read it. */
  hintText: string | null
  /** The part of the world the treasure is in, such as `NorthWest`. */
  region: string | null
  buriedAt: string | null
  tile: TreasureTile | null
  contents: TreasureContentItem[]
  /**
   * When the next treasure will be buried, while none is waiting to be found.
   * Null while one is waiting, or before the first one is scheduled.
   */
  nextBurialAt: string | null
  /**
   * The world's own interval, or null when it uses the one in game config.
   * Like the other durations here, it is in the admin API's format, `d.hh:mm:ss.fffffff`, which `parseDotnetTimeSpanToLuxon`
   * reads.
   */
  intervalOverride: string | null
  /** The interval in game config. */
  interval: string
  /** The most time that game config adds at random to the interval. */
  spread: string
  /** How many tiles of the map a treasure can be buried on. */
  numCandidates: number
}
