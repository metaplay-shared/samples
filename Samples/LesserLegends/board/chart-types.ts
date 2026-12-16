// The Sea Chart's types: the state the web client sends it (WebClient/Services/SeaChartState.cs), its options and what
// createSeaChart returns. scene.ts exports them with the rest of board.js.
import type { Inset } from './marker.ts';
import type { ChartTier, ShipState } from './protocol.ts';

/** A ship on the sea chart: one online player. */
export interface ChartShip {
  id: string;
  name: string;
  /** The hero's standee art key, such as thessa or evadne. */
  hero: string;
  level: number;
  /** In port, waiting outside it for a partner, or in a battle. */
  state: ShipState;
  /** The battle's id while state is battle. */
  battle: string | null;
  /** Seconds until the CPU sidekick joins, while searching. Drives the countdown ring. */
  searchLeft: number | null;
  /** The whole wait in seconds, while searching: the countdown ring is full at this many seconds left. */
  searchWait: number | null;
  /** The island the ship waits at while searching for a battle on one island. Without one it waits outside the port. */
  island?: string | null;
  /** The tier of the player's last battle, flown as a pennant at the masthead for a while after it. */
  pennant: Exclude<ChartTier, 'None'> | null;
}

export interface ChartPartyMember {
  name: string;
  hero: string;
  sidekick: boolean;
  /** The member's ship id while that player is online; null for a sidekick or an offline player, drawn as a plain ship. */
  ship: string | null;
}

export interface ChartBattle {
  id: string;
  /** The island's id. */
  island: string;
  /** Counted from 1. */
  round: number;
  score: number;
  /** Enemies taken down so far. Each increase sends up a puff of smoke. */
  kills: number;
  /** The tier the score has reached so far: the color of the battle's banner. */
  tier: ChartTier;
  /** Per party member: that hero's flag flies at half mast. */
  down: boolean[];
  /** King Braggas is on the island: his flagship lies off the anchorage. */
  boss: boolean;
  /** Turning true plays the battle's end over its banner, won or lost by `won` (battle-life.ts). */
  ended: boolean;
  /** The battle has ended in a win: it lasted to the round cap or retreated, rather than being wiped or abandoned. */
  won: boolean;
  party: ChartPartyMember[];
}

/**
 * An island of the chart. The chart reads its id; the web client's name plate and flare name it, and the plate's seal
 * shows the level it needs and how it stands for the selected hero (chart-bridge.js).
 */
export interface ChartIsland {
  id: string;
  name: string;
  /** The hero level the island needs. */
  level: number;
  /** The selected hero's level is below the island's. */
  locked: boolean;
}

/** What the sea chart draws. Where everything goes is a pure function of this, ordered by id. */
export interface ChartState {
  /** The player's own ship id, marked with a gold ring and arrow. */
  me: string | null;
  /** The islands in the game config's order. Their places are fixed when the chart is created. */
  islands: ChartIsland[];
  ships: ChartShip[];
  battles: ChartBattle[];
  /**
   * The player's own search, from the press of Play until the battle takes the screen, as the client knows it ahead of
   * the chart. The camera frames the player's ship and where it waits, or, once the search has found its battle, that
   * battle and its party's ships.
   */
  search?: ChartSearch | null;
  /** The island the camera flies in to as the battle on it opens: a close-up, in about a second. */
  enter?: string | null;
  /** The island of the battle the player came back from: a chart just shown starts over it and eases back out. */
  back?: string | null;
}

export interface ChartSearch {
  /** The island the search asks for, or null for any. */
  island: string | null;
  /** The ship of the partner the search found, while it is shown: its name shows like the player's own. */
  partner: string | null;
}

export type ChartKind = 'ship' | 'battle' | 'island';

export interface ChartLabel {
  kind: ChartKind;
  id: string;
  /**
   * Client pixels (as clientX/clientY), where a label's bottom middle goes: above a ship's card, at the top of a battle's
   * banner pole, or on an island's shore nearest the viewer, where its name plate goes.
   */
  x: number;
  y: number;
  /** On screen. */
  visible: boolean;
  /** Ships only: sailing between places, so the anchor moves every frame. */
  moving?: boolean;
  /**
   * Ships waiting for a partner only: where the label goes once the ship lies at its waiting place, off the island it
   * waits at or outside the port, also while it still sails there. It holds still as the ship sails in.
   */
  rest?: { x: number; y: number; visible: boolean };
}

export interface SeaChartOptions {
  /** Called every frame; return the latest state. */
  getState?: () => ChartState;
  /**
   * A click (not a drag) on a ship, a battle or an island of a kind in `pickable`. Ships win over battles, battles over
   * islands.
   */
  onPick?: (kind: ChartKind, id: string, ev: PointerEvent) => void;
  /** Called when the pointer moves onto another thing, with nulls when it leaves them all. */
  onHover?: ((kind: ChartKind | null, id: string | null, ev: PointerEvent) => void) | null;
  /** The kinds a click picks and the pointer hovers. Unset: every kind. */
  pickable?: ChartKind[];
  /**
   * Frames drawn a second at most. 0 or unset: the display's rate while anything moves besides the water, and 30
   * while only the water moves.
   */
  fps?: number;
  /** Draw this one moment, in seconds: nothing moves, and changes jump into place. For screenshots and reduced motion. */
  still?: number;
  /** False draws no ink outlines. */
  ink?: boolean;
  /** False draws no shadows. */
  shadows?: boolean;
  /** False draws no finish over the picture: the haze, the sun's warmth, the vignette and the clouds. */
  finish?: boolean;
  /**
   * Draw a frame only when the state, the canvas size, the inset or the hovered thing changes, and no more often
   * than fps allows. Meant with still, where nothing moves between changes: browser tests, whose software WebGL
   * makes every frame costly.
   */
  onDemand?: boolean;
  /** Look test only: a close-up, [x, z, distance, pitch in degrees (default 54)]. */
  at?: [number, number, number, number?];
  /** Look test only: with still, effects of a state change are drawn at this age in seconds. */
  fxAge?: number;
  /** Measure the GPU's time per frame into stats.gpuMs, where the browser allows it. For the look test. */
  gpuTimer?: boolean;
  /** False keeps the full render scale however slow frames are, as for measurements. */
  adaptive?: boolean;
}

export interface SeaChart {
  /** ms: script time per frame; gpuMs: GPU time per frame, with the gpuTimer option, else 0; scale: the render scale. */
  stats: {
    calls: number;
    triangles: number;
    frames: number;
    ms: number;
    gpuMs: number;
    scale: number;
  };
  /** The label anchor of one ship or battle, in client pixels, or null. */
  screenOf(kind: ChartKind, id: string): { x: number; y: number } | null;
  /** Label anchors of every ship, battle and island, as of the last frame drawn. */
  labels(): ChartLabel[];
  /** Where a click picks a ship, battle or island, in client pixels, or null when it is not on screen. */
  pickPointOf(kind: ChartKind, id: string): { x: number; y: number } | null;
  /** Set the screen pixels the interface panels cover, as when they change size, and frame the chart in the rest. */
  setInset(inset: Partial<Inset>): void;
  /** Whether show() can draw this state: false when it has an island the chart was not made with. */
  fits(state: ChartState): boolean;
  /**
   * Show the chart in an element, started over from the latest state, and framed inside the screen pixels the interface
   * panels cover on each side. Its frame count (stats.frames) starts again from 0.
   */
  show(host: HTMLElement, inset?: Partial<Inset>): void;
  /** Take the chart off the page; it draws nothing until shown again. */
  hide(): void;
  /** Free what the chart built. The page's renderer stays. */
  dispose(): void;
}
