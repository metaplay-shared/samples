/** Axial hex coordinates. A position may be fractional: a point between hex centers. */
export interface Hex {
  q: number;
  r: number;
}

import type { FigureSide, FloatCls, HighlightKind, TerrainType } from './protocol.ts';

export type { FigureSide, FloatCls, HighlightKind, TerrainType };

/** One hex of the map. `spawn` marks an enemy spawn point, which is kept clear of scenery. */
export interface TerrainCell extends Hex {
  type: TerrainType;
  spawn?: boolean;
}

/** The part of a hero or enemy the board draws. */
export interface Figure extends Hex {
  /** The game's figure id. A hero's id is its seat. */
  id: number;
  side: FigureSide;
  /** The standee art: board/standees/<art>.webp. */
  art: string;
  hp: number;
  maxHp: number;
  alive: boolean;
  hitFlash?: boolean;
  /** How far the figure leans toward its target, in hexes. */
  lunge?: Hex | null;
  /** Size relative to the art's normal size. */
  scale?: number;
  /** Base rim color, instead of the art's own. */
  rim?: string | null;
  /** Draws the Four Winds circling the figure. */
  aura?: boolean;
  /** Drops the figure onto its hex from above when the board first draws it. */
  drop?: boolean;
}

/** A hex the player may pick for the current step. */
export type Highlight = Hex & { kind: HighlightKind };

/** A one-shot effect, by its type (BoardProtocol.cs, FxType). The board plays each id once. Positions are in hexes. */
export type Fx =
  | { id: number; type: 'float'; at: Hex; txt: string; cls: FloatCls }
  | { id: number; type: 'slash'; at: Hex }
  | { id: number; type: 'proj'; from: Hex; to: Hex }
  /**
   * A player's ping: the hex sends out rings in the hero's color under a pin for 3.5 s. `who` is the hero's art key, and
   * `fig` the hero's figure, who says `txt` in a speech balloon the battle screen shows over it (board-bridge.js).
   */
  | { id: number; type: 'ping'; at: Hex; txt: string; who: string; fig: number };

/** Where the partner's mouse rests, marked in the partner's hero color. `who` is the hero's art key. */
export type Pointer = Hex & { who: string };

/** The part of the game state the board draws. */
export interface BoardState {
  figs?: Figure[];
  highlights?: Highlight[];
  fx?: Fx[];
  /** The id of the figure whose turn it is, or null. */
  activeId?: number | null;
  /** The id of the hero the player controls, while it can act, or null. Marked like the active figure, with an arrow above it. */
  controlledId?: number | null;
  /** Shakes the camera each time it changes. */
  shakeTick?: number;
  /** The hex the partner's mouse rests on, or null. */
  pointer?: Pointer | null;
}
