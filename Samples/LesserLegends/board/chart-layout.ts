// Where everything on the Sea Chart goes, and how it sails there. The layout is a pure function of the state and the
// chart's islands, ordered by id, so every client shows the same picture; the motion moves each token from where it is
// along a route to the place the layout gives it. Neither draws anything (chart.ts does).
import { MathUtils } from 'three';
import type { GroundPoint } from './camera.ts';
import { hashId } from './hash.ts';
import { isKnown, SHIP_STATES } from './protocol.ts';
import { MOLE_TIP, PIER_TIP, QUAY_Z, TAU, angDiff, landAt, nearPier } from './chart-ground.ts';
import type { Beach, Island } from './chart-ground.ts';
import type { ChartBattle, ChartState } from './chart-types.ts';

// Wind blows every flag the same way: toward the east and a little toward the viewer. Ships at the moorings head into it.
export const WIND_YAW = -0.35;
// Where ships leave and enter the harbor.
export const MOUTH_IN = { x: MOLE_TIP[0] - 5, z: 0.4 },
  MOUTH_OUT = { x: MOLE_TIP[0] - 6, z: -5.5 };
// How fast a ship sails, in world units a second.
const SPEED = 7;
// Ships turn out of their fairway at TURN_Z, north of the piers and clear of the breakwater.
const TURN_Z = PIER_TIP - 1.5;
// The open sea lies north of SEA_Z, clear of the breakwater's end: a straight leg between two points of it crosses
// nothing of the port. South of it, east of the harbor mouth, are the harbor behind the breakwater and the water
// shut in east of it, which no ship sails.
const SEA_Z = MOLE_TIP[1] - 1.3;
// Well out on the open sea: where a route turns that keeps clear of the port's waters.
const OPEN_Z = SEA_Z - 0.3;
// The port's waters reach this far east and west of its middle.
const PORT_REACH = 21;
// The water the breakwater shuts in ends here in the east, past the far side of the island east of the port.
const SHUT_IN_REACH = 32;

const byId = (a: string, b: string) => (a < b ? -1 : a > b ? 1 : 0);

/** How far an island's shore reaches from its middle. */
export const shoreOf = (isl: Island): number => isl.def.R * 1.16;

/** A point on the chart's water, in world units. */
export type Point = GroundPoint;

/** A place a ship lies at: in port (with its fairway), at a mooring, or off an island. */
interface Place extends Point {
  heading: number;
  /** In port: the x of the fairway that leads to the berth. */
  fair?: number;
  port?: boolean;
}

/** In the port's waters, south of the open sea. */
const inPort = (p: Point) => p.z > SEA_Z && Math.abs(p.x) < PORT_REACH;
/** In the harbor behind the breakwater, which opens to the west at MOUTH_IN. Any two points of it north of the piers see each other. */
const inHarbor = (p: Point) => inPort(p) && p.x > MOUTH_IN.x && p.z >= MOUTH_IN.z;
/** Water no route bends into: the harbor, and the water shut in between the breakwater and the east island. */
export const shutIn = (p: Point) => p.z > SEA_Z && p.x > MOUTH_IN.x && p.x < SHUT_IN_REACH;

/** An anchorage for a battle: where its ships go, which way they face (u, toward the island), its banner's pole and where its smoke rises. */
export interface Slot extends Point {
  beach: boolean;
  ux: number;
  uz: number;
  pole: Point & { y: number };
  smoke: (Point & { y: number }) | null;
}

/** An id that found no place in assign: the k-th past the last. */
interface Overflow {
  overflow: number;
}

type TokenKind = 'ship' | 'plain' | 'boss';
type TokenMode = 'beached' | 'anchored' | 'searching' | 'moored' | 'sailing';

/** Where the layout puts one token (a ship, a plain ship of a player not on the chart, or a flagship), and how it looks there. */
export interface TokenPlace extends Place {
  kind: TokenKind;
  hero: string;
  mode: TokenMode;
  /** The battle the token is in. */
  battle?: string;
  /** That hero is down: its flag flies at half mast. */
  down?: boolean;
  pennant: string | null;
  /** In a battle: the point the ship comes in by, straight out to sea from its place, where that is open water. */
  approach?: Point;
  /**
   * The ship's player is in a battle the chart does not show yet, as during the battle's muster. A ship already on the
   * chart stays where it was bound until the battle shows (Motion.sync).
   */
  mustering?: boolean;
  searchLeft?: number | null;
  searchWait?: number | null;
}

/** Where a battle is: its anchorage and its island. */
interface BattlePlace {
  b: ChartBattle;
  slot: Slot;
  island: Island;
}

/** Where everything belongs for one state: tokens by key, and battles by id. */
export interface Layout {
  tokens: Map<string, TokenPlace>;
  battles: Map<string, BattlePlace>;
}

const isOverflow = (p: object): p is Overflow => 'overflow' in p;

/**
 * Gives each id a place from `slots` (ordered best first). The ids, in a fixed order, fill one tier of places after
 * another, and within a tier each takes the place its hash picks, or the next free one. So ids that join or leave move
 * only the few ids they displace, and never the whole lot. Ids past the last place get { overflow: n }.
 */
export function assign<T>(
  ids: Iterable<string>,
  slots: readonly T[],
  tiers: readonly number[],
  salt: number,
): Map<string, T | Overflow> {
  const out = new Map<string, T | Overflow>();
  const sorted = [...ids].sort(byId);
  const ends = [...tiers.filter((t) => t < slots.length), slots.length];
  let from = 0,
    at = 0;
  for (const end of ends) {
    const n = end - from;
    const taken = new Uint8Array(n);
    for (const id of sorted.slice(at, at + n)) {
      let s = Math.floor(hashId(id, salt) * n);
      while (taken[s]) s = (s + 1) % n;
      taken[s] = 1;
      out.set(id, slots[from + s]!);
    }
    at += n;
    from = end;
  }
  sorted.slice(at).forEach((id, k) => out.set(id, { overflow: k }));
  return out;
}

/** An island's anchorages: its beaches, then the rings of moorings offshore. */
interface Anchorages {
  slots: Slot[];
  ring: Slot[];
}

const BEACH_TIERS = [6];
const RING_TIERS = [16, 400];

/**
 * The chart's places for its islands, which are fixed when the chart is made, and the layout of a state among them.
 */
export function chartLayout(islands: Map<string, Island>): {
  layout: (st: Partial<ChartState>) => Layout;
  /** Berths in the port, best first. */
  berths: readonly Place[];
} {
  const ground = (x: number, z: number) => landAt(islands, x, z);
  // Berths in the port, best first, in tiers. Ships moor stern-to in one line along the quay, which reads as a row of
  // ships and their names. A quiet port uses every third berth, a name's width apart, so each ship and its name stands
  // alone. Then come the berths between, and then a second row further out, set half a berth along so its ships stand
  // between the first row's. The piers hold no berths: they would gather ships into clumps.
  // The line ends west of the breakwater's root, clear of its stones.
  const berths: Place[] = [];
  const berthTiers: number[] = [];
  {
    const STEP = 1.9;
    const row = (x: number, out: number): Place => ({
      x,
      z: QUAY_Z - 1.1 - out,
      heading: -Math.PI / 2,
      fair: x,
      port: true,
    });
    const line = [...Array(18).keys()].map((k) => -17.1 + k * STEP);
    const first = line.filter((x) => !nearPier(x, 1.3));
    const second = line
      .slice(0, -1)
      .map((x) => x + STEP / 2)
      .filter((x) => !nearPier(x, 1.3));
    const alone = first.filter((_, k) => k % 3 === 1);
    const between = first.filter((x) => !alone.includes(x));
    berths.push(...[...alone, ...between].map((x) => row(x, 0)), ...second.map((x) => row(x, 2.4)));
    berthTiers.push(alone.length, first.length);
  }
  // Moorings for ships waiting for a partner with no island to wait at, and for ships past the port's berths: a
  // lattice outside the harbor, nearest first.
  const lattice: (Place & { d: number })[] = [];
  for (let r = 0; r < 12; r++)
    for (let c = -14; c <= 14; c++) {
      const x = c * 1.45 + (r % 2) * 0.72,
        z = -3.4 - r * 1.6;
      if (ground(x, z) > -0.6 || (z < -9 && Math.abs(x) < 12)) continue;
      if ([...islands.values()].some((o) => Math.hypot(x - o.x, z - o.z) < shoreOf(o) + 1.6))
        continue;
      lattice.push({ x, z, heading: WIND_YAW + Math.PI, d: Math.hypot(x * 0.8, z + 3.4) });
    }
  lattice.sort((a, b) => a.d - b.d);
  const moorings: Place[] = lattice;
  // Anchorages for each island's battles: its beaches first, then rings of moorings offshore, all clear of land and
  // the port. Each has: where the ships go, the pole for its banner, and where the battle's smoke rises.
  const anchorages = new Map<Island, Anchorages>();
  for (const isl of islands.values()) {
    const shoreOfBeach = (b: Beach) => ({ x: isl.x + b.ux * b.r, z: isl.z + b.uz * b.r });
    // A beach that faces the breakwater across shut-in water is no anchorage: no ship can reach it.
    const slots = isl.beaches
      .filter((b) => !shutIn(shoreOfBeach(b)))
      .map((b): Slot => {
        const { x: sx, z: sz } = shoreOfBeach(b);
        const px = sx - b.ux * 1.25,
          pz = sz - b.uz * 1.25;
        return {
          beach: true,
          x: sx,
          z: sz,
          ux: -b.ux,
          uz: -b.uz,
          pole: { x: px, y: ground(px, pz), z: pz },
          smoke: {
            x: sx - b.ux * 3,
            y: Math.max(0, ground(sx - b.ux * 3, sz - b.uz * 3)) + 1,
            z: sz - b.uz * 3,
          },
        };
      });
    const ring: Slot[] = [];
    for (let k = 0; k < 7; k++) {
      const rad = shoreOf(isl) + 2.4 + k * 2.6,
        n = Math.floor((TAU * rad) / 3.4);
      for (let i = 0; i < n; i++) {
        const a = Math.PI / 2 + (i % 2 ? 1 : -1) * Math.ceil(i / 2) * (TAU / n) + k * 0.3;
        const ux = Math.cos(a),
          uz = Math.sin(a),
          x = isl.x + ux * rad,
          z = isl.z + uz * rad;
        if (inPort({ x, z }) || shutIn({ x, z })) continue;
        let clear = true;
        for (const [dx, dz] of [
          [0, 0],
          [-uz * 1.2, ux * 1.2],
          [uz * 1.2, -ux * 1.2],
          [ux * 1.5, uz * 1.5],
        ] as const)
          if (ground(x + dx, z + dz) > -0.5) clear = false;
        for (const o of islands.values())
          if (o !== isl && Math.hypot(x - o.x, z - o.z) < shoreOf(o) + 3) clear = false;
        if (Math.abs(x) < 16 && z < -3 && z > -12) clear = false;
        if (!clear) continue;
        ring.push({
          beach: false,
          x,
          z,
          ux: -ux,
          uz: -uz,
          pole: { x: x + ux * 1.1, y: 0, z: z + uz * 1.1 },
          smoke: null,
        });
      }
    }
    anchorages.set(isl, { slots, ring });
  }
  const firstIsland = islands.values().next().value!;

  function layout(st: Partial<ChartState>): Layout {
    const tokens = new Map<string, TokenPlace>(),
      battles = new Map<string, BattlePlace>();
    const ships = st.ships ?? [];
    const shipById = new Map(ships.map((s) => [s.id, s]));
    // Battles, by island.
    const perIsland = new Map<Island, ChartBattle[]>();
    // The ring anchorages each island's battles took, which a ship waiting there keeps clear of.
    const ringTaken = new Map<Island, Set<Slot | Overflow>>();
    for (const b of st.battles ?? []) {
      const isl = islands.get(b.island) ?? firstIsland;
      if (!perIsland.has(isl)) perIsland.set(isl, []);
      perIsland.get(isl)!.push(b);
    }
    for (const [isl, list] of perIsland) {
      const { slots, ring } = anchorages.get(isl)!;
      const ids = list.map((b) => b.id).sort(byId);
      const onBeach = assign(ids.slice(0, slots.length), slots, BEACH_TIERS, 11);
      const offshore = assign(ids.slice(slots.length), ring, RING_TIERS, 13);
      ringTaken.set(isl, new Set(offshore.values()));
      for (const b of list) {
        const placed = (onBeach.get(b.id) ?? offshore.get(b.id))!;
        let slot: Slot;
        if (isOverflow(placed)) {
          // More battles than anchorages: they gather further out, south of the island.
          const k = placed.overflow;
          const x = isl.x + ((k % 12) - 5.5) * 2.4,
            z = isl.z - isl.def.R - 18 - Math.floor(k / 12) * 3;
          slot = { beach: false, x, z, ux: 0, uz: -1, pole: { x, y: 0, z: z + 1.1 }, smoke: null };
        } else slot = placed;
        const party = b.party ?? [];
        const n = Math.max(1, party.length);
        const tx = -slot.uz,
          tz = slot.ux;
        const heading = Math.atan2(slot.uz, -slot.ux);
        party.forEach((m, i) => {
          const off = (i - (n - 1) / 2) * 0.86;
          const out = slot.beach ? 0.45 : 0;
          const x = slot.x + tx * off - slot.ux * out,
            z = slot.z + tz * off - slot.uz * out;
          const key = m.ship && shipById.has(m.ship) ? m.ship : `${b.id}/${i}`;
          const approach = { x: x - slot.ux * 3, z: z - slot.uz * 3 };
          const ship = shipById.get(m.ship ?? '');
          tokens.set(key, {
            kind: ship ? 'ship' : 'plain',
            hero: m.hero,
            x,
            z,
            heading,
            mode: slot.beach ? 'beached' : 'anchored',
            battle: b.id,
            down: !!b.down?.[i],
            pennant: ship?.pennant ?? null,
            approach: shutIn(approach) ? undefined : approach,
          });
        });
        if (b.boss) {
          // King Braggas's flagship lies off the anchorage, broadside to it.
          const x = slot.x - slot.ux * 3.2 + tx * 1.6,
            z = slot.z - slot.uz * 3.2 + tz * 1.6;
          tokens.set(`${b.id}/boss`, {
            kind: 'boss',
            hero: 'guard',
            x,
            z,
            heading: heading + Math.PI / 2,
            mode: 'anchored',
            battle: b.id,
            pennant: null,
          });
        }
        battles.set(b.id, { b, slot, island: isl });
      }
    }
    // Ships in port and ships waiting for a partner.
    const inBattle = new Set(tokens.keys());
    const port: string[] = [],
      waiting: string[] = [];
    for (const s of ships) {
      if (inBattle.has(s.id)) continue;
      isKnown(SHIP_STATES, s.state, 'ship state', 'moored in port');
      if (s.state === 'searching') waiting.push(s.id);
      else port.push(s.id);
    }
    const atBerth = assign(port, berths, berthTiers, 3);
    // A ship that waits for a partner at an island lies off that island, in an anchorage of its ring that no battle
    // took. One with no island, or more than the ring holds, waits at the moorings outside the port.
    const atIsland = new Map<string, Place>();
    const byIsland = new Map<Island, string[]>();
    for (const id of waiting) {
      const isl = islands.get(shipById.get(id)!.island ?? '');
      if (!isl || !anchorages.get(isl)!.ring.length) continue;
      if (!byIsland.has(isl)) byIsland.set(isl, []);
      byIsland.get(isl)!.push(id);
    }
    for (const [isl, ids] of byIsland) {
      const { ring } = anchorages.get(isl)!;
      const taken = ringTaken.get(isl);
      const free = taken ? ring.filter((slot) => !taken.has(slot)) : ring;
      for (const [id, slot] of assign(ids, free, [4, free.length], 17))
        if (!isOverflow(slot))
          atIsland.set(id, { x: slot.x, z: slot.z, heading: Math.atan2(slot.uz, -slot.ux) });
    }
    // Ships past the port's berths ride at anchor at the moorings too, so no two ships share a place.
    const atMooring = assign(
      [
        ...waiting.filter((id) => !atIsland.has(id)),
        ...port.filter((id) => isOverflow(atBerth.get(id)!)),
      ],
      moorings,
      [12, moorings.length],
      5,
    );
    for (const s of ships) {
      if (inBattle.has(s.id)) continue;
      const searching = s.state === 'searching';
      const placed = (atIsland.get(s.id) ?? atMooring.get(s.id) ?? atBerth.get(s.id))!;
      // More ships than there are moorings: they double up at the furthest ones.
      const slot = isOverflow(placed)
        ? moorings[moorings.length - 1 - (placed.overflow % moorings.length)]!
        : placed;
      tokens.set(s.id, {
        kind: 'ship',
        hero: s.hero,
        x: slot.x,
        z: slot.z,
        heading: slot.heading,
        mode: searching ? 'searching' : 'moored',
        fair: slot.fair,
        port: !!slot.port,
        searchLeft: searching ? (s.searchLeft ?? null) : null,
        searchWait: searching ? s.searchWait : null,
        pennant: s.pennant ?? null,
        mustering: s.state === 'battle',
      });
    }
    return { tokens, battles };
  }

  return { layout, berths };
}

/** A token as it moves: where it is, which way it heads, and the route it sails to the place the layout gave it. */
export interface Token extends Point {
  key: string;
  /** Heading, in radians. */
  h: number;
  route: Point[];
  /** The place it sails to, or lies at. */
  to: TokenPlace | null;
  /** Where in its swell the token is, in radians. */
  phase: number;
  /** Sailing off the chart, to be gone once it arrives. */
  leaving: boolean;
  /** From 0 at rest to 1 under way, eased. */
  speed: number;
}

/** Whether the straight leg from `a` to `b` passes south of the open sea at the breakwater's end, where the end is in its way. */
function crossesMoleEnd(a: Point, b: Point): boolean {
  const x = MOLE_TIP[0] - 1.5;
  if ((a.x - x) * (b.x - x) >= 0) return false;
  return a.z + ((b.z - a.z) * (x - a.x)) / (b.x - a.x) > SEA_Z;
}

/**
 * The points between `a` and `b` that take a ship past the breakwater's end, where a straight leg would cross the
 * breakwater. Neither lies in a fairway south of the turning line, unless both lie in the same one. The harbor opens
 * to the west at MOUTH_IN, and a ship rounds the breakwater's end by MOUTH_OUT.
 */
function pastMole(a: Point, b: Point): Point[] {
  const fromHarbor = inHarbor(a);
  if (fromHarbor === inHarbor(b)) return !fromHarbor && crossesMoleEnd(a, b) ? [MOUTH_OUT] : [];
  const outside = fromHarbor ? b : a;
  // Port water west of the mouth lies open to the harbor.
  if (inPort(outside) && outside.x <= MOUTH_IN.x && outside.z >= MOUTH_IN.z) return [];
  const way = crossesMoleEnd(MOUTH_IN, outside) ? [MOUTH_IN, MOUTH_OUT] : [MOUTH_IN];
  return fromHarbor ? way : way.reverse();
}

/** Water a ship sails around: an island, as a circle clear of its shore. */
export interface Rock extends Point {
  r: number;
}

/** The rocks of the chart's islands: each island's shore with a ship's width of water around it. */
export const rocksOf = (islands: Map<string, Island>): Rock[] =>
  [...islands.values()].map((isl) => ({ x: isl.x, z: isl.z, r: shoreOf(isl) + 1 }));

const inRock = (p: Point, rock: Rock) => Math.hypot(p.x - rock.x, p.z - rock.z) < rock.r;

/**
 * Where a ship at `p` inside `rock` leaves it, and one bound there comes in: straight out from the rock's middle, or,
 * where the breakwater shuts that water in, the nearest point around the rock that is open sea.
 */
function seawardOf(rock: Rock, p: Point): Point {
  const out = outOf(rock, p);
  const r = Math.hypot(out.x - rock.x, out.z - rock.z),
    dz = OPEN_Z - rock.z;
  if (!shutIn(out) || Math.abs(dz) >= r) return out;
  return { x: rock.x + Math.sign(p.x - rock.x || 1) * Math.sqrt(r * r - dz * dz), z: rock.z + dz };
}

/** The point just outside `rock` on the way out from its middle through `p`. */
function outOf(rock: Rock, p: Point): Point {
  const d = Math.hypot(p.x - rock.x, p.z - rock.z);
  const [ux, uz] = d > 1e-3 ? [(p.x - rock.x) / d, (p.z - rock.z) / d] : [0, 1];
  return { x: rock.x + ux * rock.r * 1.15, z: rock.z + uz * rock.r * 1.15 };
}

/**
 * The leg from `a` to `b`, bent around every rock it would cross: the points after `a`, ending with `b`. A rock the leg
 * starts or ends inside is not in its way: only a ship's own place lies inside one, and the route reaches it straight
 * out from the rock's middle. Each bend pushes the leg out past the rock's edge at the point nearest its middle, out of
 * any other rock too, and the legs either side of it are bent again where they still cross. No bend goes into the
 * water the breakwater shuts in.
 */
function around(a: Point, b: Point, rocks: Rock[], depth = 0): Point[] {
  const dx = b.x - a.x,
    dz = b.z - a.z,
    len2 = dx * dx + dz * dz;
  if (depth > 10 || len2 < 1e-6) return [b];
  let hit: { rock: Rock; t: number; cx: number; cz: number } | null = null;
  for (const rock of rocks) {
    if (inRock(a, rock) || inRock(b, rock)) continue;
    const t = ((rock.x - a.x) * dx + (rock.z - a.z) * dz) / len2;
    if (t <= 0 || t >= 1 || (hit && hit.t <= t)) continue;
    const cx = a.x + dx * t,
      cz = a.z + dz * t;
    if (Math.hypot(cx - rock.x, cz - rock.z) < rock.r) hit = { rock, t, cx, cz };
  }
  if (!hit) return [b];
  const { rock, cx, cz } = hit;
  // Out from the middle through the nearest point, or to the leg's left where it runs through the middle. Where that
  // side of the rock is shut in by the breakwater, around its other side.
  const len = Math.sqrt(len2);
  const near =
    Math.hypot(cx - rock.x, cz - rock.z) > 1e-3
      ? { x: cx, z: cz }
      : { x: rock.x - dz / len, z: rock.z + dx / len };
  let w = outOf(rock, near);
  if (shutIn(w)) w = outOf(rock, { x: 2 * rock.x - near.x, z: 2 * rock.z - near.z });
  for (const other of rocks) if (other !== rock && inRock(w, other)) w = outOf(other, w);
  return [...around(a, w, rocks, depth + 1), ...around(w, b, rocks, depth + 1)];
}

/**
 * A route from where a ship is, at rest or under way, to a place: through the port's fairways and past the
 * breakwater's end, or across open water around the `rocks` in the way, ending bow first. A ship that lies inside a
 * rock, beached or close in, leaves it straight out from its middle, and one bound for a place inside a rock comes in
 * to it the same way.
 */
export function routeTo(
  tok: Point,
  to: Point & Partial<Pick<TokenPlace, 'port' | 'fair' | 'approach'>>,
  rocks: Rock[] = [],
): Point[] {
  const pts: Point[] = [];
  // South of the turning line a ship is in a fairway, which runs straight north from its berth.
  const inFairway = inPort(tok) && tok.z > TURN_Z;
  const fair = to.fair ?? to.x;
  if (!(inFairway && to.port && Math.abs(fair - tok.x) < 1e-6)) {
    if (inFairway) pts.push({ x: tok.x, z: TURN_Z });
    // The point before the place: the head of a berth's fairway, or a battle's approach.
    const via = to.port ? { x: fair, z: TURN_Z } : to.approach;
    if (via) pts.push(via);
  }
  pts.push({ x: to.x, z: to.z });
  const leaving = rocks.find((rock) => inRock(tok, rock));
  if (leaving) pts.unshift(seawardOf(leaving, tok));
  const bound = rocks.find((rock) => inRock(to, rock));
  if (bound) {
    // In from the first point from which the rest of the way lies inside the rock.
    let first = pts.length - 1;
    while (first > 0 && inRock(pts[first - 1]!, bound)) first--;
    pts.splice(first, 0, seawardOf(bound, pts[first]!));
  }
  const route: Point[] = [];
  let from: Point = tok;
  for (const p of pts)
    for (const q of [...pastMole(from, p), p]) {
      route.push(...around(from, q, rocks));
      from = q;
    }
  return route;
}

/** Where a token enters or leaves the chart: off its east or west edge, by its key. */
const edgeOf = (key: string, z: number): Point => ({
  x: hashId(key, 7) < 0.5 ? -54 : 54,
  z: MathUtils.clamp(z, -30, OPEN_Z),
});

/**
 * The tokens on the chart, each sailing to where the layout puts it. With `still`, and for the first layout, tokens
 * jump into place instead.
 */
export class Motion {
  readonly tokens = new Map<string, Token>();
  private first = true;

  /** `rocks` are the islands the ships sail around. */
  constructor(
    private readonly still: boolean,
    private readonly rocks: Rock[] = [],
  ) {}

  /** Starts over, as a chart just made: the next layout puts every token in its place at once. */
  reset(): void {
    this.tokens.clear();
    this.first = true;
  }

  /** Sends each token to its place in `target`: new ones sail in from the edge, and ones it has no more sail off. */
  sync(target: Layout): void {
    const { tokens, still } = this;
    const jump = this.first || still;
    // Whether the layout has no token but `key`'s within a ship's length of `p`.
    const isFree = (p: Point, key: string) => {
      for (const [other, at] of target.tokens)
        if (other !== key && Math.hypot(at.x - p.x, at.z - p.z) < 1) return false;
      return true;
    };
    for (const [key, place] of target.tokens) {
      let tok = tokens.get(key);
      // A ship whose battle the chart does not show yet stays bound for the place it had, in port or waiting.
      // Not where the layout has put another token since: then it goes to the berth the layout gave it.
      const had = tok && !tok.leaving ? tok.to : null;
      const to =
        place.mustering && had && !had.battle && isFree(had, key)
          ? { ...place, x: had.x, z: had.z, heading: had.heading, fair: had.fair, port: had.port }
          : place;
      if (!tok) {
        const from = jump ? to : edgeOf(key, to.z);
        tok = {
          key,
          x: from.x,
          z: from.z,
          h: to === from ? to.heading : Math.atan2(to.z - from.z, -(to.x - from.x)),
          route: [],
          to: null,
          phase: hashId(key, 1) * TAU,
          leaving: false,
          speed: 0,
        };
        tokens.set(key, tok);
      }
      if (!tok.to || tok.to.x !== to.x || tok.to.z !== to.z || tok.leaving) {
        if (!jump && Math.hypot(tok.x - to.x, tok.z - to.z) > 0.01)
          tok.route = routeTo(tok, to, this.rocks);
        else {
          tok.x = to.x;
          tok.z = to.z;
          tok.h = to.heading;
          tok.route = [];
        }
        tok.leaving = false;
      }
      tok.to = to;
    }
    for (const [key, tok] of tokens)
      if (!target.tokens.has(key) && !tok.leaving) {
        tok.leaving = true;
        if (still) tokens.delete(key);
        else {
          const edge = edgeOf(key, tok.z);
          tok.route = routeTo(tok, { x: edge.x, z: edge.z }, this.rocks);
          tok.to = {
            ...tok.to!,
            x: edge.x,
            z: edge.z,
            heading: tok.h,
            mode: 'sailing',
            port: false,
            searchLeft: null,
            searchWait: null,
          };
        }
      }
    this.first = false;
  }
}

/** Moves a token `dt` seconds along its route, slowing for the last stretch. */
export function step(tok: Token, dt: number): void {
  let moving = false;
  let budget = SPEED * dt;
  while (tok.route.length && budget > 0) {
    const p = tok.route[0]!,
      dx = p.x - tok.x,
      dz = p.z - tok.z,
      d = Math.hypot(dx, dz);
    const last = tok.route.length === 1;
    if (d < 0.03) {
      tok.route.shift();
      continue;
    }
    // Slow down for the last stretch.
    const v = Math.min(
      budget,
      last ? Math.max(0.02, d * 2.2 * dt) + budget * Math.min(1, d / 2.5) : budget,
      d,
    );
    tok.x += (dx / d) * v;
    tok.z += (dz / d) * v;
    budget -= v;
    moving = true;
    const want = Math.atan2(dz, -dx);
    tok.h += angDiff(want, tok.h) * (1 - Math.exp(-dt * 6));
    if (last && d < 0.6) break;
  }
  if (!tok.route.length) {
    tok.h += angDiff(tok.to!.heading, tok.h) * (1 - Math.exp(-dt * 3));
  }
  tok.speed += ((moving ? 1 : 0) - tok.speed) * (1 - Math.exp(-dt * 3));
}
