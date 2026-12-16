import { describe, expect, test } from 'vite-plus/test';

import { chartIslands, landAt } from './chart-ground.ts';
import {
  MOUTH_IN,
  MOUTH_OUT,
  Motion,
  assign,
  chartLayout,
  rocksOf,
  routeTo,
  shutIn,
  step,
} from './chart-layout.ts';
import type { Layout, Token } from './chart-layout.ts';
import type { ChartBattle, ChartShip, ChartState } from './chart-types.ts';

// The Sea Chart's layout and motion without a renderer: the same islands as the game config's, laid out from states
// of ships and battles.

const ISLAND_IDS = ['agora', 'stair', 'court'];

const ship = (id: string, over: Partial<ChartShip> = {}): ChartShip => ({
  id,
  name: id,
  hero: 'thessa',
  level: 1,
  state: 'port',
  battle: null,
  searchLeft: null,
  searchWait: null,
  pennant: null,
  ...over,
});

const battle = (id: string, island: string, ships: string[]): ChartBattle => ({
  id,
  island,
  round: 3,
  score: 40,
  kills: 2,
  tier: 'None',
  down: ships.map(() => false),
  boss: false,
  ended: false,
  won: false,
  party: ships.map((s) => ({ name: s, hero: 'thessa', sidekick: false, ship: s })),
});

/** A busy chart: ships in port, ships waiting at an island and outside the port, and battles on every island. */
function busyState(): ChartState {
  const ships: ChartShip[] = [];
  const battles: ChartBattle[] = [];
  for (let i = 0; i < 60; i++) ships.push(ship(`p${String(i).padStart(3, '0')}`));
  for (let i = 0; i < 12; i++)
    ships.push(
      ship(`w${i}`, { state: 'searching', searchLeft: 10, island: i % 2 ? 'stair' : null }),
    );
  for (let i = 0; i < 15; i++) {
    const id = `b${i}`;
    const party = [`f${i}a`, `f${i}b`];
    for (const s of party) ships.push(ship(s, { state: 'battle', battle: id }));
    battles.push(battle(id, ISLAND_IDS[i % 3]!, party));
  }
  return { me: 'p000', islands: [], ships, battles };
}

/** Every token's place, by key, rounded past floating-point noise. */
const places = (l: Layout) =>
  new Map(
    [...l.tokens].map(([key, t]) => [
      key,
      `${t.x.toFixed(6)},${t.z.toFixed(6)},${t.heading.toFixed(6)}`,
    ]),
  );

function shuffled<T>(list: readonly T[], seed: number): T[] {
  const out = [...list];
  for (let i = out.length - 1; i > 0; i--) {
    seed = (seed * 1103515245 + 12345) % 2147483648;
    const j = seed % (i + 1);
    [out[i], out[j]] = [out[j]!, out[i]!];
  }
  return out;
}

describe('the layout', () => {
  test('is the same on every client: a chart of its own, and the state in any order, give the same places', () => {
    const st = busyState();
    const a = chartLayout(chartIslands(ISLAND_IDS)).layout(st);
    const b = chartLayout(chartIslands(ISLAND_IDS)).layout({
      ...st,
      ships: shuffled(st.ships, 7),
      battles: shuffled(st.battles, 11),
    });
    expect(places(b)).toEqual(places(a));
    const slots = (l: Layout) => Object.fromEntries([...l.battles].map(([id, p]) => [id, p.slot]));
    expect(slots(b)).toEqual(slots(a));
  });

  test('gives no two ships the same place', () => {
    const l = chartLayout(chartIslands(ISLAND_IDS)).layout(busyState());
    const taken = [...places(l).values()].map((p) => p.split(',').slice(0, 2).join());
    expect(new Set(taken).size).toBe(taken.length);
  });

  test('moves only the ships a ship joining displaces, never the whole lot', () => {
    const { layout } = chartLayout(chartIslands(ISLAND_IDS));
    const st = busyState();
    const ships = st.ships.length;
    const before = places(layout(st));
    const movedBy = (newcomer: string) => {
      const after = places(layout({ ...st, ships: [...st.ships, ship(newcomer)] }));
      expect(after.has(newcomer)).toBe(true);
      return [...before].filter(([key, p]) => after.get(key) !== p).map(([key]) => key);
    };
    // A ship that sorts after every ship in port takes a free place, and nobody moves for it.
    expect(movedBy('zz')).toEqual([]);
    // Ones that sort before others push ships over the tiers' boundaries, and those ships take the places they free.
    for (const newcomer of ['a', 'm', 'p0305'])
      expect(movedBy(newcomer).length, newcomer).toBeLessThan(ships / 8);
  });

  test('sends battles past every anchorage further out, still one place each', () => {
    const { layout } = chartLayout(chartIslands(ISLAND_IDS));
    const many = Array.from({ length: 450 }, (_, i) =>
      battle(`x${String(i).padStart(4, '0')}`, 'agora', []),
    );
    const l = layout({ ships: [], battles: many });
    const poles = [...l.battles.values()].map((p) => `${p.slot.pole.x},${p.slot.pole.z}`);
    expect(new Set(poles).size).toBe(many.length);
  });
});

describe('assign', () => {
  test('fills the best tier first, and gives what is left over its order past the last place', () => {
    const out = assign(['d', 'a', 'c', 'b', 'e'], ['s0', 's1', 's2'], [2], 1);
    expect(new Set([out.get('a'), out.get('b')])).toEqual(new Set(['s0', 's1']));
    expect(out.get('c')).toBe('s2');
    expect(out.get('d')).toEqual({ overflow: 0 });
    expect(out.get('e')).toEqual({ overflow: 1 });
  });
});

describe('the motion', () => {
  const { layout, berths } = chartLayout(chartIslands(ISLAND_IDS));
  const tokenAt = (over: Partial<Token>): Token => ({
    key: 'k',
    x: 0,
    z: 0,
    h: 0,
    route: [],
    to: null,
    phase: 0,
    leaving: false,
    speed: 0,
    ...over,
  });

  test('a ship leaving port sails up its fairway and out past the breakwater to sea', () => {
    const berth = berths.find((b) => b.fair! >= MOUTH_IN.x)!;
    const route = routeTo(tokenAt({ x: berth.x, z: berth.z }), { x: 20, z: -20 });
    expect(route[0]!.x).toBe(berth.fair);
    expect(route[0]!.z).toBeLessThan(berth.z);
    expect(route.slice(1, 3)).toEqual([MOUTH_IN, MOUTH_OUT]);
    expect(route.at(-1)).toEqual({ x: 20, z: -20 });
  });

  test('a ship coming in from sea enters by the harbor mouth and comes down its fairway', () => {
    const berth = berths.find((b) => b.fair! >= MOUTH_IN.x)!;
    const route = routeTo(tokenAt({ x: 20, z: -20 }), berth);
    expect(route.slice(0, 2)).toEqual([MOUTH_OUT, MOUTH_IN]);
    expect(route.at(-2)!.x).toBe(berth.fair);
    expect(route.at(-1)).toEqual({ x: berth.x, z: berth.z });
  });

  test('a ship across open water sails straight there', () => {
    expect(routeTo(tokenAt({ x: -30, z: -20 }), { x: 30, z: -25 })).toEqual([{ x: 30, z: -25 }]);
  });

  test('a ship across open water sails around the islands in its way, not through them', () => {
    const rocks = rocksOf(chartIslands(ISLAND_IDS));
    const rock = rocks[0]!;
    const from = { x: rock.x - rock.r * 3, z: rock.z },
      to = { x: rock.x + rock.r * 3, z: rock.z + 0.5 };
    const route = routeTo(tokenAt(from), to, rocks);
    expect(route.length).toBeGreaterThan(1);
    expect(route.at(-1)).toEqual(to);
    // No leg of the route comes nearer any rock's middle than its edge.
    let a: { x: number; z: number } = from;
    for (const b of route) {
      for (let i = 0; i <= 20; i++) {
        const x = a.x + ((b.x - a.x) * i) / 20,
          z = a.z + ((b.z - a.z) * i) / 20;
        for (const r of rocks)
          expect(Math.hypot(x - r.x, z - r.z)).toBeGreaterThanOrEqual(r.r * 0.98);
      }
      a = b;
    }
  });

  /** Expect no leg of `route` from `from` to come nearer any rock's middle than its edge, but a leg to or from a place inside one. */
  function expectClear(
    from: { x: number; z: number },
    route: { x: number; z: number }[],
    rocks: ReturnType<typeof rocksOf>,
  ) {
    let a = from;
    for (const b of route) {
      for (const r of rocks) {
        if (Math.hypot(a.x - r.x, a.z - r.z) < r.r || Math.hypot(b.x - r.x, b.z - r.z) < r.r)
          continue;
        for (let i = 0; i <= 40; i++) {
          const x = a.x + ((b.x - a.x) * i) / 40,
            z = a.z + ((b.z - a.z) * i) / 40;
          expect(Math.hypot(x - r.x, z - r.z)).toBeGreaterThanOrEqual(r.r * 0.98);
        }
      }
      a = b;
    }
  }

  test('a ship comes in to a place inside the rock of an island straight in from open water', () => {
    const rocks = rocksOf(chartIslands(ISLAND_IDS));
    const rock = rocks[0]!;
    const to = { x: rock.x, z: rock.z + rock.r * 0.9 };
    const route = routeTo(tokenAt({ x: rock.x, z: rock.z + rock.r * 3 }), to, rocks);
    expect(route.at(-1)).toEqual(to);
    expectClear({ x: rock.x, z: rock.z + rock.r * 3 }, route, rocks);
  });

  test('a ship beached on an island leaves it straight out, and sails around it to the far side', () => {
    const rocks = rocksOf(chartIslands(ISLAND_IDS));
    const rock = rocks[0]!;
    const from = { x: rock.x, z: rock.z - rock.r * 0.9 },
      to = { x: rock.x + 0.3, z: rock.z + rock.r * 2 };
    const route = routeTo(tokenAt(from), to, rocks);
    // The first leg runs straight out; from there on, the route keeps off every island.
    expect(Math.hypot(route[0]!.x - rock.x, route[0]!.z - rock.z)).toBeGreaterThan(rock.r);
    expectClear(route[0]!, route.slice(1), rocks);
  });

  test('a ship just off an island sails around it to its far side, and across the chart around every island', () => {
    const rocks = rocksOf(chartIslands(ISLAND_IDS));
    for (const rock of rocks) {
      const from = { x: rock.x, z: rock.z - rock.r - 1.4 },
        to = { x: rock.x + 0.2, z: rock.z + rock.r + 1.4 };
      expectClear(from, routeTo(tokenAt(from), to, rocks), rocks);
      for (const dz of [-1, 0, 1]) {
        const west = { x: -54, z: rock.z + dz },
          east = { x: 54, z: rock.z - dz };
        expectClear(west, routeTo(tokenAt(west), east, rocks), rocks);
      }
    }
  });

  test('a ship moving between berths in port goes by the fairways, north of the piers', () => {
    const [from, to] = [berths[0]!, berths[1]!];
    const route = routeTo(tokenAt({ x: from.x, z: from.z }), to);
    expect(route.map((p) => p.x)).toEqual([from.fair, to.fair, to.x]);
    expect(route[0]!.z).toBeLessThan(from.z);
    expect(route.at(-1)!.z).toBe(to.z);
  });

  test('whatever a ship is told to do next, at rest or under way, it sails over no breakwater, quay or pier', () => {
    const islands = chartIslands(ISLAND_IDS);
    const rocks = rocksOf(islands);
    const others = [...Array(40).keys()].map((i) => ship(`p${String(i).padStart(3, '0')}`));
    const searching = (island: string | null) => (id: string) => ({
      ships: [...others, ship(id, { state: 'searching', searchLeft: 10, searchWait: 20, island })],
      battles: [],
    });
    const fighting = (island: string) => (id: string) => ({
      ships: [...others, ship(id, { state: 'battle', battle: 'b' })],
      battles: [battle('b', island, [id, 'partner'])],
    });
    const states: ((id: string) => Partial<ChartState>)[] = [
      (id) => ({ ships: [...others, ship(id)], battles: [] }),
      (id) => ({ ships: [...others, ship(id, { state: 'battle', battle: 'b' })], battles: [] }),
      () => ({ ships: others, battles: [] }),
      searching(null),
      ...ISLAND_IDS.map(searching),
      ...ISLAND_IDS.map(fighting),
    ];
    // The port's stones stand above the water; an island's own shore is where its ships beach.
    const aground = (x: number, z: number) =>
      !rocks.some((r) => Math.hypot(x - r.x, z - r.z) < r.r - 1) && landAt(islands, x, z) > -0.05;
    // Sails the ship for at most `steps` frames, and fails where it runs aground.
    const sail = (id: string, tok: Token, steps: number) => {
      for (let i = 0; i < steps && tok.route.length; i++) {
        step(tok, 1 / 30);
        if (aground(tok.x, tok.z))
          throw new Error(`ship ${id} is aground at ${tok.x.toFixed(1)}, ${tok.z.toFixed(1)}`);
      }
    };
    for (const id of ['a', 'b']) {
      const laid = states.map((state) => layout(state(id)));
      for (const first of laid)
        for (const second of laid)
          for (const third of laid) {
            if (first === second || second === third || !first.tokens.has(id)) continue;
            // The second voyage is cut short after this many frames, or sailed to its end.
            for (const frames of [20, 60, 150, 4000]) {
              const motion = new Motion(false, rocks);
              motion.sync(first);
              motion.sync(second);
              const tok = motion.tokens.get(id)!;
              sail(id, tok, frames);
              motion.sync(third);
              sail(id, tok, 4000);
            }
          }
    }
  });

  test('no battle anchors, and no ship waits, in the water the breakwater shuts in', () => {
    const st = busyState();
    for (let i = 0; i < 40; i++) {
      st.ships.push(ship(`s${i}`, { state: 'searching', searchLeft: 10, island: 'stair' }));
      st.battles.push(battle(`x${i}`, 'stair', []));
    }
    const l = layout(st);
    const atSea = [...l.tokens.values()].filter((p) => !p.port);
    for (const p of [...atSea, ...[...l.battles.values()].map((b) => b.slot)])
      expect(shutIn(p)).toBe(false);
  });

  test('a ship whose battle the chart does not show yet stays where it was bound, then sails to the battle', () => {
    const motion = new Motion(false);
    const waits = { ships: [ship('me', { state: 'searching', searchLeft: 10 })], battles: [] };
    motion.sync(layout(waits));
    const at = { ...motion.tokens.get('me')!.to! };
    const inBattle = [ship('me', { state: 'battle', battle: 'b' })];
    motion.sync(layout({ ships: inBattle, battles: [] }));
    const tok = motion.tokens.get('me')!;
    expect(tok.route).toEqual([]);
    expect([tok.to!.x, tok.to!.z, tok.to!.mode]).toEqual([at.x, at.z, 'moored']);
    motion.sync(layout({ ships: inBattle, battles: [battle('b', 'court', ['me'])] }));
    expect(tok.to!.battle).toBe('b');
    expect(tok.route.length).toBeGreaterThan(0);
  });

  test('a ship whose battle the chart does not show yet gives up its place to a ship the layout puts there', () => {
    const waiting = (id: string) => ship(id, { state: 'searching', searchLeft: 10 });
    const alone = layout({ ships: [waiting('other')], battles: [] });
    const others = alone.tokens.get('other')!;
    // A ship that, waiting alone, waits where `other` does.
    const me = [...Array(200).keys()]
      .map((i) => `m${i}`)
      .find((id) => {
        const mine = layout({ ships: [waiting(id)], battles: [] }).tokens.get(id)!;
        return mine.x === others.x && mine.z === others.z;
      })!;
    const motion = new Motion(false);
    motion.sync(layout({ ships: [waiting(me)], battles: [] }));
    const mustering = layout({
      ships: [ship(me, { state: 'battle', battle: 'b' }), waiting('other')],
      battles: [],
    });
    motion.sync(mustering);
    const [mine, theirs] = [motion.tokens.get(me)!.to!, motion.tokens.get('other')!.to!];
    expect([theirs.x, theirs.z]).toEqual([others.x, others.z]);
    expect(mine.port).toBe(true);
  });

  test('an island far from the port keeps its beaches', () => {
    const far = chartIslands([...ISLAND_IDS, 'e', 'f', 'g', 'h']);
    const l = chartLayout(far).layout({
      ships: [],
      battles: [battle('b', 'h', [])],
    });
    expect(l.battles.get('b')!.slot.beach).toBe(true);
  });

  test('a battle at sea is come in to by its approach, bow first', () => {
    const to = { x: 10, z: -20, approach: { x: 7, z: -20 } };
    expect(routeTo(tokenAt({ x: 30, z: -20 }), to)).toEqual([to.approach, { x: 10, z: -20 }]);
  });

  test('the first layout puts ships in place; a later one sends new ships in from the edge and sails them home', () => {
    const motion = new Motion(false);
    const st = busyState();
    motion.sync(layout(st));
    for (const tok of motion.tokens.values()) expect(tok.route).toEqual([]);

    const later = layout({ ...st, ships: [...st.ships, ship('new')] });
    motion.sync(later);
    const tok = motion.tokens.get('new')!;
    expect(Math.abs(tok.x)).toBe(54);
    expect(tok.route.length).toBeGreaterThan(0);
    for (let i = 0; i < 2000 && tok.route.length; i++) step(tok, 1 / 30);
    const home = later.tokens.get('new')!;
    expect(tok.route).toEqual([]);
    expect(Math.hypot(tok.x - home.x, tok.z - home.z)).toBeLessThan(0.05);
  });

  test('a ship gone from the state sails off the edge, and a still chart drops it at once', () => {
    const st = busyState();
    const gone = { ...st, ships: st.ships.filter((s) => s.id !== 'p001') };
    const moving = new Motion(false);
    moving.sync(layout(st));
    moving.sync(layout(gone));
    const tok = moving.tokens.get('p001')!;
    expect(tok.leaving).toBe(true);
    expect(Math.abs(tok.route.at(-1)!.x)).toBe(54);

    const still = new Motion(true);
    still.sync(layout(st));
    still.sync(layout(gone));
    expect(still.tokens.has('p001')).toBe(false);
  });
});
