import { afterEach, describe, expect, test, vi } from 'vite-plus/test';

import { board, chart, terrain } from './protocol-contract.gen.ts';
import {
  COLOR,
  FLOAT_COLOR,
  FX_TYPES,
  HIGHLIGHT_KINDS,
  MODE,
  SHIP_STATES,
  SIDES,
  TERRAINS,
  TIER,
  isKnown,
  lookup,
} from './protocol.ts';
import { HERO_ART } from './asset-list.ts';
import { STANDEE } from './standee.ts';

// The board against what the web client sends it. protocol-contract.gen.ts is written by the client's own test
// (WebClient.Tests/BoardProtocolTests.cs) with every name the client can send, and the type check holds it to the
// board's types. Here each name is looked up in the board's tables, and each table holds no name the client never sends.

const names = (list: readonly string[]) => [...new Set(list)].sort((a, b) => a.localeCompare(b));

describe('every name the client sends is one the board knows', () => {
  test('highlight kinds mark hexes', () => {
    const kinds = names(board.highlights.map((h) => h.kind));
    expect(kinds).toEqual(names(HIGHLIGHT_KINDS));
    for (const kind of kinds) {
      expect(MODE).toHaveProperty(kind);
      expect(COLOR).toHaveProperty(kind);
    }
  });

  test('effect types are drawn', () => {
    expect(names(board.fx.map((f) => f.type))).toEqual(names(FX_TYPES));
  });

  test('floating words have their colors', () => {
    const styles = board.fx.flatMap((f) => (f.type === 'float' ? [f.cls] : []));
    expect(names(styles)).toEqual(names(Object.keys(FLOAT_COLOR)));
  });

  test('figure sides', () => {
    expect(names(board.figs.map((f) => f.side))).toEqual(names(SIDES));
  });

  test("every hero's and enemy's art has a standee", () => {
    for (const f of board.figs) expect(Object.keys(STANDEE)).toContain(f.art);
  });

  test('terrains', () => {
    expect(names(terrain.map((c) => c.type))).toEqual(names(TERRAINS));
  });

  test('tiers color banners and pennants', () => {
    expect(names(chart.battles.map((b) => b.tier))).toEqual(names(Object.keys(TIER)));
    for (const s of chart.ships) if (s.pennant) expect(TIER).toHaveProperty(s.pennant);
  });

  test('ship states', () => {
    expect(names(chart.ships.map((s) => s.state))).toEqual(names(SHIP_STATES));
  });

  test("every hero on the chart has its card, which the home screen's art loads", () => {
    const heroes = names([
      ...chart.ships.map((s) => s.hero),
      ...chart.battles.flatMap((b) => b.party.map((m) => m.hero)),
    ]);
    for (const hero of heroes) expect(HERO_ART).toContain(hero);
  });
});

describe('a name the board does not know', () => {
  afterEach(() => vi.restoreAllMocks());

  test('falls back to a stand-in, with one warning however often it comes', () => {
    const warn = vi.spyOn(console, 'warn').mockImplementation(() => {});
    expect(lookup(FLOAT_COLOR, 'sparkle', 'info', 'float cls')).toBe(FLOAT_COLOR.info);
    expect(lookup(FLOAT_COLOR, 'sparkle', 'info', 'float cls')).toBe(FLOAT_COLOR.info);
    expect(isKnown(SIDES, 'neutral', 'figure side', 'drawn as an enemy')).toBe(false);
    expect(isKnown(SIDES, 'neutral', 'figure side', 'drawn as an enemy')).toBe(false);
    expect(warn).toHaveBeenCalledTimes(2);
    expect(warn.mock.calls[0]?.[0]).toContain('"sparkle"');
  });

  test("is not found among an object's own inherited names", () => {
    vi.spyOn(console, 'warn').mockImplementation(() => {});
    expect(lookup(TIER, 'constructor', 'None', 'tier')).toBe(TIER.None);
  });
});
