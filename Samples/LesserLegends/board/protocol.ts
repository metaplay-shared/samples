// The names the web client sends the board and the sea chart (types.ts, scene.ts), and the board's table for each.
// The client's enums in WebClient/Services/BoardProtocol.cs and SeaChartState.cs are the other side.
// protocol-contract.gen.ts is a sample of every name the client can send, and protocol.test.ts checks that each is here.
// Each type here is derived from its list or table, so a name is written once on this side.
import type { Fx } from './types.ts';

/** A hex mark: a highlight's kind, the board's own hover and selection, the partner's pointer or a ping. */
export type MarkMode = HighlightKind | 'hover' | 'selected' | 'partner' | 'ping';

/** The kinds of mark a highlight can ask for, by the op of the step it is picked for (BoardProtocol.cs, HighlightKind). */
export const HIGHLIGHT_KINDS = ['move', 'attack', 'heal'] as const;
export type HighlightKind = (typeof HIGHLIGHT_KINDS)[number];
/** Each mark's style in the marks' shader, and its color. */
export const MODE: Record<MarkMode, number> = {
  move: 0,
  heal: 0,
  attack: 1,
  hover: 2,
  selected: 3,
  partner: 4,
  ping: 5,
};
/** The partner's pointer and a ping take the color of the hero who made them instead. */
export const COLOR: Record<Exclude<MarkMode, 'partner' | 'ping'>, [number, number, number]> = {
  move: [0.03, 0.42, 1],
  heal: [0.1, 0.85, 0.2],
  attack: [1, 0.07, 0.04],
  hover: [1, 1, 1],
  selected: [1, 0.72, 0.05],
};

/** A floating word's color, by its cls (BoardProtocol.cs, FloatStyle). */
export const FLOAT_COLOR = {
  dmg: '#ff5a3c',
  heal: '#5fe04a',
  miss: '#cfc9e6',
  info: '#fff0c9',
  step: '#ffd24a',
} as const satisfies Record<string, string>;
export type FloatCls = keyof typeof FLOAT_COLOR;

/** The kinds of one-shot effect. */
export const FX_TYPES: readonly Fx['type'][] = ['float', 'slash', 'proj', 'ping'];

/** Whose a figure is (BoardProtocol.cs, FigureSide). */
export const SIDES = ['hero', 'enemy'] as const;
export type FigureSide = (typeof SIDES)[number];

/** The terrain of a hex (SharedCode Terrain). A Void hex is no hex: the board draws nothing there. */
export const TERRAINS = ['Void', 'Floor', 'Rock', 'Tree', 'Water'] as const;
export type TerrainType = (typeof TERRAINS)[number];

/** A battle's banner, and a ship's pennant, by the tier reached (SharedCode LegendTier). */
export const TIER = {
  None: '#fff3dc',
  Footnote: '#d98b45',
  Song: '#53b4ff',
  Legend: '#ffc83d',
} as const satisfies Record<string, string>;
export type ChartTier = keyof typeof TIER;

/** Where a ship on the chart is (SharedCode ShipState, in camelCase). */
export const SHIP_STATES = ['port', 'searching', 'battle'] as const;
export type ShipState = (typeof SHIP_STATES)[number];

const warned = new Set<string>();

/**
 * Say once a page, as a warning, that the client sent a name the board does not know. The board carries on with a
 * stand-in, so new content cannot stop it, but the stand-in is never silent.
 */
export function warnUnknown(what: string, value: unknown, instead: string): void {
  const key = `${what}\u0000${String(value)}`;
  if (warned.has(key)) return;
  warned.add(key);
  console.warn(`Lesser Legends board: unknown ${what} ${JSON.stringify(value)}; ${instead}.`);
}

/** Whether `value` is one of `names`, warning once when it is not. */
export function isKnown(
  names: readonly string[],
  value: unknown,
  what: string,
  instead: string,
): boolean {
  if (names.includes(value as string)) return true;
  warnUnknown(what, value, instead);
  return false;
}

/** `table[key]`, or `table[fallback]` with a warning once when the table has no such key of its own. */
export function lookup<K extends string, V>(
  table: Record<K, V>,
  key: unknown,
  fallback: K,
  what: string,
): V {
  if (typeof key === 'string' && Object.hasOwn(table, key)) return table[key as K];
  warnUnknown(what, key, `using ${fallback}`);
  return table[fallback];
}
