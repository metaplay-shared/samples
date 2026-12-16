// The Sea Chart's fixed geography: the islands, the port, the scenery on them and the sea's colour and depth. Where
// everything goes is a pure function of the islands the chart shows, so it is worked out once at build time for the
// game config's islands (board/build/packs.ts) and loaded as data; assets.ts builds it in the browser only for islands
// the build did not know. Runs in the browser and in Node, without a WebGL context.
import * as THREE from 'three';
import { mergeGeometries, mergeVertices } from 'three/addons/utils/BufferGeometryUtils.js';
import { hash2 } from './paint.ts';
import { type GeometryData, geometryData } from './pack.ts';

/** An island's art: its place and size, its height, the seed of its shape, and its beaches as angles around it. */
export interface IslandDef {
  x: number;
  z: number;
  R: number;
  H: number;
  seed: number;
  beaches: number[];
  hills?: [x: number, z: number, height: number, radius: number][];
  channel?: number;
}

/** A beach of an island: its angle, which way is inland from the sea, and how far out from the middle the shore is. */
export interface Beach {
  a: number;
  ux: number;
  uz: number;
  r: number;
}

/** The ground of an island at a point. */
export interface IslandGround {
  h: number;
  paved?: boolean;
  path?: boolean;
}

/** An island as chartIslands places it. */
export interface Island {
  id: string;
  def: IslandDef;
  x: number;
  z: number;
  reach: number;
  beaches: Beach[];
  edgeAt(a: number): number;
  coast(a: number): number;
  /** How far from the middle the shore lies at angle `a`: the first land at least `height` high, coming in from `from`. */
  shoreAt(a: number, height?: number, from?: number): number;
  /**
   * The ground at a point relative to the island's middle. The island's mesh passes the angle and fraction of the way
   * out to the coast that its grid puts the point at; otherwise they are worked out from the point.
   */
  local(x: number, z: number, a?: number, d?: number): IslandGround;
  /** Height of the island's land at a world point; far below the sea away from it. */
  heightAt(x: number, z: number): number;
}

/** A model of the scenery, standing where the ground puts it. */
export interface Prop {
  x: number;
  y: number;
  z: number;
  s: number;
  ry: number;
}

/** The models of scenery that buildGround stands on the chart. */
export type PropName =
  | 'olive'
  | 'ruinA'
  | 'ruinB'
  | 'urn'
  | 'tuft'
  | 'searock'
  | 'villaA'
  | 'villaB'
  | 'villaC'
  | 'villaD'
  | 'villaE'
  | 'villaF'
  | 'windmill'
  | 'cypress'
  | 'chapel'
  | 'lighthouse'
  | 'well'
  | 'throne';

/** A flag that never moves, such as the standards on the court. */
export interface StaticFlag {
  x: number;
  y: number;
  z: number;
  color: string;
  w: number;
  hgt: number;
}

/** Raw bytes of a texture. */
export interface TextureBytes {
  width: number;
  height: number;
  data: Uint8Array;
}

/** A point on the chart's ground: x and z. */
type Point = [x: number, z: number];
/** A colour's red, green and blue, 0 to 1. */
type RGB = [r: number, g: number, b: number];

// ---- the chart's fixed geography, in world units (x east, z south toward the viewer, y up; the sea is at y 0)
// The sea's distance-to-land texture covers this rectangle.
export const SEA = { x0: -64, x1: 64, z0: -48, z1: 40, res: 0.25, far: 8 };

// The port, kept simple so its ships and their names read at a glance: a quay along the south, where ships moor
// stern-to in one line, two short piers in the middle of it, and one breakwater, which runs from the east headland
// across the north and ends in a lighthouse. The west side is open water. The port is shallow, so the chart's height
// goes to the sea and the islands.
export const QUAY_Z = 6.5;
const PIERS = 2,
  PIER_GAP = 12,
  PIER_LENGTH = 3;
export const PIER_TIP = QUAY_Z - PIER_LENGTH;
const pierX = (i: number) => (i - (PIERS - 1) / 2) * PIER_GAP;
// Whether x lies within d of a pier.
export const nearPier = (x: number, d: number) =>
  [...Array(PIERS).keys()].some((i) => Math.abs(x - pierX(i)) < d);
// How far the town climbs the hill behind the quay.
const TOWN_DEPTH = 3.8;
// Where the breakwater ends, with the lighthouse on it. Ships pass west of it.
export const MOLE_TIP: Point = [2, -1.9];
const BREAKWATER: Point[][] = [
  [[17.6, QUAY_Z + 1], [18.3, 3.2], [17.2, 0.4], [10, -1.3], MOLE_TIP],
];

// The three islands of the game config, each with its own landmarks. Beaches are the anchorages where a battle's ships
// land, as angles around the island (0 east, pi/2 south toward the viewer).
// King Braggas's violet, on his flagships and the court's standards.
export const BOSS = '#7b3fe4';
/** The islands the chart has its own art for, by the game config's island id. */
export const ISLANDS: Record<string, IslandDef> = {
  agora: {
    x: -19.5,
    z: -9.5,
    R: 6.4,
    H: 1.6,
    seed: 1,
    beaches: [0.25, 1.05, 1.85, 2.75, 3.85, 5.25],
    hills: [[3.6, -3.4, 1.1, 1.9]],
  },
  stair: {
    x: 19.5,
    z: -9.5,
    R: 6.6,
    H: 2.1,
    seed: 2,
    beaches: [1.15, 1.95, 2.75, 4.35, 5.1, 5.85],
    hills: [
      [-3.2, 2.4, 1.2, 1.8],
      [3.4, -2.2, 0.9, 1.7],
    ],
    channel: 0.55,
  },
  court: {
    x: 0,
    z: -20,
    R: 6.9,
    H: 2.7,
    seed: 3,
    beaches: [0.35, 1.2, 1.95, 2.8, 3.65, 5.4],
    hills: [
      [-4, 2.4, 0.9, 1.7],
      [3.8, -3.2, 1.2, 1.6],
    ],
  },
};
// Islands the config adds later get a plain island in one of these places.
const SPARE: Point[] = [
  [-44, -24],
  [44, -24],
  [-46, 14],
  [46, 14],
];

// ---- small helpers
export const TAU = Math.PI * 2;
const clamp = THREE.MathUtils.clamp;
const smooth = (a: number, b: number, x: number) => {
  const t = clamp((x - a) / (b - a), 0, 1);
  return t * t * (3 - 2 * t);
};
function noise2(x: number, z: number): number {
  const ix = Math.floor(x),
    iz = Math.floor(z);
  let fx = x - ix,
    fz = z - iz;
  fx = fx * fx * (3 - 2 * fx);
  fz = fz * fz * (3 - 2 * fz);
  const a = hash2(ix, iz),
    b = hash2(ix + 1, iz),
    c = hash2(ix, iz + 1),
    d = hash2(ix + 1, iz + 1);
  return a + (b - a) * fx + (c - a) * fz + (a - b - c + d) * fx * fz;
}
const fbm2 = (x: number, z: number) =>
  noise2(x, z) * 0.5 + noise2(x * 2.1 + 7, z * 2.1) * 0.3 + noise2(x * 4.3 + 3, z * 4.3) * 0.2;
export const angDiff = (a: number, b: number) => Math.atan2(Math.sin(a - b), Math.cos(a - b));
const rgb = (hex: string): RGB => {
  const channel = (i: number) => parseInt(hex.slice(i, i + 2), 16) / 255;
  return [channel(1), channel(3), channel(5)];
};
const mix3 = (a: RGB, b: RGB, t: number): RGB => [
  a[0] + (b[0] - a[0]) * t,
  a[1] + (b[1] - a[1]) * t,
  a[2] + (b[2] - a[2]) * t,
];
const rng = (seed: number) => () => {
  seed = (seed + 0x6d2b79f5) | 0;
  let t = Math.imul(seed ^ (seed >>> 15), 1 | seed);
  t = (t + Math.imul(t ^ (t >>> 7), 61 | t)) ^ t;
  return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
};
function segDist(px: number, pz: number, ax: number, az: number, bx: number, bz: number) {
  const dx = bx - ax,
    dz = bz - az,
    t = clamp(((px - ax) * dx + (pz - az) * dz) / (dx * dx + dz * dz), 0, 1);
  return Math.hypot(px - ax - dx * t, pz - az - dz * t);
}
const polyDist = (px: number, pz: number, line: Point[]) => {
  let d = Infinity;
  for (let i = 1; i < line.length; i++)
    d = Math.min(d, segDist(px, pz, ...line[i - 1]!, ...line[i]!));
  return d;
};

// ---- ground: islands and the port are height fields with painted vertices, drawn by the painted material's terrain mode
const C = {
  sand: rgb('#f8d98c'),
  wetSand: rgb('#d8bf86'),
  rock: rgb('#f3ead8'),
  strata: rgb('#d2b08c'),
  rockLow: rgb('#9c8e96'),
  grass: rgb('#74a843'),
  grassLight: rgb('#acc95c'),
  dry: rgb('#d7bb6e'),
  path: rgb('#ead19a'),
  paving: rgb('#fbe9c4'),
};
// What the ground looks like at a point: sand by the water, limestone where it is cliff (0 to 1), grass on top, unless
// the island paves it or a path crosses it. Returns [color, kind] with the kinds of the terrain shader.
function surface(
  x: number,
  z: number,
  h: number,
  cliff: number,
  paved: boolean | undefined,
  path: boolean | undefined,
): [RGB, number] {
  const strata = smooth(0.35, 0.65, Math.sin(h * 17 + noise2(x * 0.7, z * 0.7) * 4)) * 0.55;
  let rock = mix3(C.rock, C.strata, strata);
  rock = mix3(C.rockLow, rock, smooth(-0.1, 0.7, h));
  let top: RGB, kind: number;
  if (paved) [top, kind] = [C.paving, 1];
  else if (path) [top, kind] = [C.path, 0];
  else {
    const n = fbm2(x * 0.35, z * 0.35);
    top = mix3(C.grass, C.grassLight, smooth(0.35, 0.7, n));
    // Sun-baked patches, and the hills behind the port drier than the islands.
    const dry =
      smooth(0.62, 0.75, fbm2(x * 0.2 + 9, z * 0.2)) * 0.8 +
      smooth(QUAY_Z - 2, QUAY_Z + 7, z) * 0.45;
    top = mix3(top, C.dry, Math.min(dry, 0.85));
    kind = 0.5;
  }
  // Sand by the water, wet at the waterline.
  const beach = smooth(0.42, 0.3, h);
  top = mix3(top, mix3(C.wetSand, C.sand, smooth(0.02, 0.1, h)), beach);
  if (beach > 0.5) kind = 0;
  if (cliff > 0.5 && kind === 0.5) kind = 0;
  return [mix3(top, rock, cliff), kind];
}
// A height field over a grid of nx by nz points: place(i, j) gives a point's [x, z, distance along the coast], and wrap
// joins the last column to the first. ground(x, z, i, j) gives { h, paved, path }. terrainSamples works out what the
// ground is at each point, which is the costly part and is baked; terrainMesh builds the mesh from that.
interface Grid {
  nx: number;
  nz: number;
  wrap: boolean;
  place: (i: number, j: number) => [x: number, z: number, along: number];
  ground: (x: number, z: number, i: number, j: number) => IslandGround;
}
/** A height field's samples, by point: what terrainSamples works out and terrainMesh builds the mesh from. */
interface TerrainSamples {
  h: Float32Array;
  paint: Uint8Array;
  fx: Uint8Array;
  along: Float32Array;
}
/** buildGround's samples of the ground: each island's, by id, and the port's. */
export interface Terrain {
  islands: Record<string, TerrainSamples>;
  port: TerrainSamples;
}
const gridAt = (nx: number, nz: number, wrap: boolean) => (i: number, j: number) =>
  clamp(j, 0, nz - 1) * nx + (wrap ? ((i % nx) + nx) % nx : clamp(i, 0, nx - 1));

/** Each point's height (h), painted colour and corner shading (paint), terrain kind and rock (fx) and along. */
function terrainSamples({ ground, nx, nz, place, wrap }: Grid): TerrainSamples {
  const n = nx * nz;
  const X = new Float32Array(n),
    Z = new Float32Array(n),
    H = new Float32Array(n),
    along = new Float32Array(n),
    info = Array.from<IslandGround>({ length: n });
  for (let j = 0; j < nz; j++)
    for (let i = 0; i < nx; i++) {
      const k = j * nx + i,
        [x, z, a] = place(i, j),
        g = ground(x, z, i, j);
      X[k] = x;
      Z[k] = z;
      along[k] = a;
      H[k] = g.h;
      info[k] = g;
    }
  const at = gridAt(nx, nz, wrap);
  // Rise over run between the points s steps either side, along the grid's columns or its rows.
  const grad = (a: number, b: number) => {
    const run = Math.hypot(X[a]! - X[b]!, Z[a]! - Z[b]!);
    return run > 1e-4 ? (H[a]! - H[b]!) / run : 0;
  };
  const paint = new Uint8Array(n * 4),
    fx = new Uint8Array(n * 4);
  for (let j = 0; j < nz; j++)
    for (let i = 0; i < nx; i++) {
      const k = j * nx + i,
        h = H[k]!;
      // How steep the ground is at the point, from its nearest neighbours: cliff faces are rock, and since the grid
      // follows the coast, where it turns to rock runs along the grid's rings, not across its squares.
      const slope = Math.hypot(grad(at(i + 1, j), at(i - 1, j)), grad(at(i, j + 1), at(i, j - 1)));
      const rock = smooth(1.3, 2.2, slope);
      const e = at(i + 1, j),
        w = at(i - 1, j),
        s = at(i, j + 1),
        nn = at(i, j - 1);
      const span =
        (Math.hypot(X[e]! - X[w]!, Z[e]! - Z[w]!) + Math.hypot(X[s]! - X[nn]!, Z[s]! - Z[nn]!)) / 4;
      const lap = (H[e]! + H[w]! + H[s]! + H[nn]! - 4 * h) / Math.max(span * span, 1e-3);
      const [c, kind] = surface(X[k]!, Z[k]!, h, rock, info[k]!.paved, info[k]!.path);
      // Hollows and the foot of a cliff are in shade.
      const ao = clamp(1 - Math.max(0, lap) * 0.05, 0.45, 1) * (1 - 0.35 * smooth(0.6, -0.1, h));
      paint.set([c[0] * 255, c[1] * 255, c[2] * 255, ao * 255], k * 4);
      fx.set([0, 0.85 * 255, kind * 255, rock * 255], k * 4);
    }
  return { h: H, paint, fx, along };
}

/** The mesh of a height field from its samples (terrainSamples). Squares wholly under deep water are left out. */
function terrainMesh(
  { nx, nz, place, wrap }: Grid,
  { h: H, paint, fx, along }: TerrainSamples,
): THREE.BufferGeometry {
  const n = nx * nz;
  const pos = new Float32Array(n * 3);
  for (let j = 0; j < nz; j++)
    for (let i = 0; i < nx; i++) {
      const k = j * nx + i,
        [x, z] = place(i, j);
      pos[k * 3] = x;
      pos[k * 3 + 1] = H[k]!;
      pos[k * 3 + 2] = z;
    }
  const at = gridAt(nx, nz, wrap);
  const index = new (n > 65536 ? Uint32Array : Uint16Array)(6 * nx * (nz - 1));
  let m = 0;
  const tri = (a: number, b: number, c: number) => {
    index[m++] = a;
    index[m++] = b;
    index[m++] = c;
  };
  for (let j = 0; j < nz - 1; j++)
    for (let i = 0; i < (wrap ? nx : nx - 1); i++) {
      const a = at(i, j),
        b = at(i + 1, j),
        c = at(i, j + 1),
        d = at(i + 1, j + 1);
      if (Math.max(H[a]!, H[b]!, H[c]!, H[d]!) < -0.7) continue;
      // A rectangle's squares are cut along the diagonal whose ends are nearer in height, so cliff edges that cross
      // the grid at a slant stay straight instead of sawtoothed. An island's grid follows its coast, so its cliffs run
      // along the rings and every square is cut the same way, which keeps their faces smooth. Around and out from a
      // middle, the grid turns the other way to a rectangle's.
      const ad = !wrap && Math.abs(H[a]! - H[d]!) < Math.abs(H[b]! - H[c]!);
      if (wrap && ad) {
        tri(a, b, d);
        tri(a, d, c);
      } else if (wrap) {
        tri(a, b, c);
        tri(b, d, c);
      } else if (ad) {
        tri(a, d, b);
        tri(a, c, d);
      } else {
        tri(a, c, b);
        tri(b, c, d);
      }
    }
  const g = new THREE.BufferGeometry();
  g.setAttribute('position', new THREE.BufferAttribute(pos, 3));
  g.setAttribute('paint', new THREE.BufferAttribute(paint, 4, true));
  g.setAttribute('fx', new THREE.BufferAttribute(fx, 4, true));
  g.setAttribute('along', new THREE.BufferAttribute(along, 1));
  g.setIndex(new THREE.BufferAttribute(index.slice(0, m), 1));
  g.computeVertexNormals();
  g.computeBoundingSphere();
  return g;
}
// An island's cliffs rise in two tiers inside the line where its cliff edge stands, CLIFF of the way in from it.
const CLIFF = 0.14;
const RISERS = ((): [number, number][] => {
  // Where smoothstep(0, 1, u) reaches v, for u in [0, 1].
  const at = (v: number) => {
    let lo = 0,
      hi = 1;
    for (let k = 0; k < 30; k++) {
      const m = (lo + hi) / 2;
      if (m * m * (3 - 2 * m) < v) lo = m;
      else hi = m;
    }
    return lo;
  };
  // Each tier rises while twice the smoothstep goes from .45 to .9 past a whole number.
  return [
    [at(0.225), at(0.45)],
    [at(0.725), at(0.95)],
  ];
})();
// The rings of an island's mesh, as offsets inward (negative) or outward from its cliff edge: a ring at the top and
// foot of each tier and a few up its face, so every face is one band of squares whatever the coast does, and further
// apart over the island's top and the sea floor.
const RINGS = (() => {
  const r: number[] = [];
  for (let o = -1; o < -0.3; o += 0.07) r.push(o);
  for (let o = -0.3; o < -CLIFF * 1.05; o += 0.03) r.push(o);
  const cliff: number[] = [];
  for (const [u0, u1] of RISERS)
    for (const f of [-0.15, 0, 0.3, 0.6, 1, 1.15]) cliff.push(u0 + (u1 - u0) * f);
  for (let u = 0; u < 1.05; u += 0.12)
    if (cliff.every((c) => Math.abs(c - u) > 0.04)) cliff.push(u);
  r.push(...cliff.map((u) => -u * CLIFF).sort((a, b) => a - b));
  for (let o = 0.02; o < 0.12; o += 0.02) r.push(o);
  for (let o = 0.16; o < 0.5; o += 0.1) r.push(o);
  return r;
})();
// A ring's fraction of the way out to the coast, for an island whose cliff edge is at `edge`: the rings around the
// cliffs keep their place on it, the rest blend to fixed fractions from the middle out to the open sea.
function ringD(o: number, edge: number) {
  const w = smooth(-0.55, -0.35, o) * smooth(0.35, 0.15, o);
  return o + 1 - (1 - edge) * w;
}
const SEGMENTS = 200;
// The grid an island's ground is sampled on: around the island, and out from its middle in rings that follow its coast.
const islandGrid = (isl: Island): Grid => ({
  nx: SEGMENTS,
  nz: RINGS.length,
  wrap: true,
  place: (i, j) => {
    const a = (i / SEGMENTS) * TAU,
      r = isl.coast(a) * ringD(RINGS[j]!, isl.edgeAt(a));
    return [Math.cos(a) * r, Math.sin(a) * r, a * isl.def.R];
  },
  ground: (x, z, i, j) => {
    const a = (i / SEGMENTS) * TAU;
    return isl.local(x, z, a, ringD(RINGS[j]!, isl.edgeAt(a)));
  },
});

// Ground no nearer the sea's surface than this, but where it crosses it. The islands' shapes leave stretches of ground
// flat at sea level, at the foot of their cliffs and the edge of their beaches. There the sea and the ground lie at the
// same depth, and which of them a pixel shows changes with the least move of the camera, so the shore flickers while it
// moves. Ground at or below sea level is lowered by this much, and the ground above it up to this height is stretched
// down to meet it.
const SEA_CLEAR = 0.05;
const clearOfSea = (h: number) => (h <= 0 ? h - SEA_CLEAR : h < SEA_CLEAR ? 2 * h - SEA_CLEAR : h);

// An island: its height field, where its beaches meet the sea, and its own landmarks.
function makeIsland(id: string, def: IslandDef): Island {
  const { R, H, seed } = def;
  const beachExact = (a: number) => {
    let b = 0;
    for (const t of def.beaches) b = Math.max(b, smooth(0.36, 0.1, Math.abs(angDiff(a, t))));
    return b;
  };
  const coastExact = (a: number) =>
    R *
    (1 +
      0.11 * Math.sin(a * 2 + seed * 1.7) +
      0.07 * Math.sin(a * 3 + seed * 4.1) +
      0.04 * Math.sin(a * 5 + seed * 2.3) +
      0.02 * Math.sin(a * 9 + seed)) *
    (1 + 0.08 * beachExact(a));
  // Both are looked up by angle many thousand times while the island is built, so they are tabled once.
  const N = 2048;
  const table = (f: (a: number) => number) => {
    const v = new Float32Array(N + 1);
    for (let i = 0; i <= N; i++) v[i] = f((i / N) * TAU);
    return (a: number) => {
      const u = ((((a / TAU) % 1) + 1) % 1) * N,
        i = Math.floor(u);
      return v[i]! + (v[i + 1]! - v[i]!) * (u - i);
    };
  };
  const beachAt = table(beachExact),
    coast = table(coastExact);
  // Where the cliff top stands, as a fraction of the way out to the coast: back from the sea where there is a beach.
  const edgeAt = (a: number) => 1 - 0.18 * beachAt(a);
  const paths: [number, number, number, number][] = [];
  // Local height, before the island's own shaping, at a point a (angle) and d (fraction of the way out to the coast).
  function base(
    x: number,
    z: number,
    a = Math.atan2(z, x),
    d = Math.hypot(x, z) / coast(a),
  ): number {
    const c = coast(a),
      b = beachAt(a);
    if (d > 1) return -(d - 1) * c * (0.9 - 0.6 * b) - 0.02;
    const hills = (fbm2(x * 0.18 + seed * 5, z * 0.18) - 0.45) * H * 0.45 * smooth(0.9, 0.55, d);
    let core = H + hills;
    // Each island has a hill or two of its own.
    for (const [hx, hz, hh, hr] of def.hills ?? [])
      core += hh * Math.exp(-((x - hx) * (x - hx) + (z - hz) * (z - hz)) / (hr * hr));
    // Cliffs from the sea in two tiers, with a ledge between them that wanders up and down around the island, except
    // where a beach is: there the cliff stands back behind a shelf of sand.
    const edge = edgeAt(a);
    const s = smooth(edge, edge - CLIFF, d) * 2;
    const ledge = 0.5 + 0.18 * Math.sin(a * 3 + seed * 2.1) + 0.1 * Math.sin(a * 7 + seed);
    const k = Math.min(Math.floor(s), 1);
    const tier = k + smooth(0.45, 0.9, s - k);
    const cliff = core * (tier < 1 ? tier * ledge : ledge + (tier - 1) * (1 - ledge));
    const shelf = b * 0.3 * smooth(1, 0.93, d);
    return Math.max(cliff, shelf);
  }
  let shape = (x: number, z: number, h: number): IslandGround => ({ h });
  if (id === 'agora') {
    // A market square paved over the middle, the bandits' storeroom of urns.
    shape = (x, z, h) => {
      const r = Math.hypot(x - 0.4, z - 0.3);
      if (r < 3.2) return { h: h + (def.H + 0.05 - h) * smooth(3.2, 2.6, r), paved: r < 2.7 };
      return { h };
    };
  } else if (id === 'stair') {
    // A flooded channel splits the island, and stone steps go down into it from both halves.
    const nx = -Math.sin(def.channel!),
      nz = Math.cos(def.channel!);
    const ax = Math.cos(def.channel!),
      az = Math.sin(def.channel!);
    shape = (x, z, h) => {
      const L = Math.abs(x * nx + z * nz),
        along = Math.abs(x * ax + z * az);
      if (h < 0) return { h };
      if (L < 1.05) return { h: Math.min(h, -0.55) };
      // Sheer banks along the channel, except where the stairway goes down into it in the middle.
      const bank = -0.55 + (h + 0.55) * smooth(1.05, 1.4, L);
      const t = (L - 1.05) / 0.45,
        k = Math.floor(t);
      const step = -0.28 + (k + smooth(0.82, 1, t - k)) * 0.34;
      const stair = smooth(2.1, 1.75, along);
      if (step < h && stair > 0) return { h: bank + (step - bank) * stair, paved: stair > 0.5 };
      return { h: bank };
    };
  } else if (id === 'court') {
    // A raised court in the middle, paved, with the well at its heart and the throne at its back.
    shape = (x, z, h) => {
      const r = Math.hypot(x, z + 0.3);
      if (r < 3.3) return { h: def.H + 0.6 * smooth(3.3, 2.95, r), paved: r < 3.05 };
      return { h };
    };
  }
  const isl: Island = {
    edgeAt,
    id,
    def,
    x: def.x,
    z: def.z,
    reach: R * 1.25,
    coast,
    beaches: [],
    shoreAt: (a, height = 0.04, from = R * 1.5) => {
      let r = from;
      while (r > 0 && isl.local(Math.cos(a) * r, Math.sin(a) * r).h < height) r -= 0.05;
      return r;
    },
    // The ground at a point; the island's mesh passes the angle and fraction its grid puts the point at.
    local: (x, z, a, d) => {
      const g = shape(x, z, base(x, z, a, d));
      g.h = clearOfSea(g.h);
      if (!g.paved && g.h > 0.3)
        for (const p of paths)
          if (segDist(x, z, p[0], p[1], p[2], p[3]) < 0.16 + 0.06 * noise2(x * 2, z * 2))
            g.path = true;
      return g;
    },
    heightAt: (wx, wz) => {
      const x = wx - isl.x,
        z = wz - isl.z;
      if (Math.abs(x) > isl.reach + 2 || Math.abs(z) > isl.reach + 2) return -9;
      return isl.local(x, z).h;
    },
  };
  // Each beach: where the shore is, which way is inland, and a path from it up to the middle.
  for (const a of def.beaches) {
    const ux = Math.cos(a),
      uz = Math.sin(a);
    const r = isl.shoreAt(a);
    isl.beaches.push({ a, ux, uz, r });
    paths.push([ux * (r - 0.6), uz * (r - 0.6), ux * 1.2, uz * 1.2]);
  }
  return isl;
}

// The breakwater's bounds, with room for the bank of rubble around it.
const BW_BOX = (() => {
  const p = BREAKWATER.flat();
  const xs = p.map((q) => q[0]),
    zs = p.map((q) => q[1]);
  return {
    x0: Math.min(...xs) - 2.3,
    x1: Math.max(...xs) + 2.3,
    z0: Math.min(...zs) - 2.3,
    z1: Math.max(...zs) + 2.3,
  };
})();
// The port's ground: the town on a hillside along the south, with a stone quay, and the breakwater.
function portGround(x: number, z: number): IslandGround {
  const ax = Math.abs(x);
  // The quay, then a headland on each side that carries the breakwater's root, then the coast falls back south.
  const coastZ =
    QUAY_Z -
    4.5 * smooth(18.4, 21.4, ax) +
    11 * smooth(23, 31, ax) +
    40 * smooth(40, 45, ax) +
    Math.sin(x * 0.7) * 0.5 * smooth(18.4, 21, ax);
  const dz = z - coastZ;
  let h: number;
  let paved = false;
  if (dz < 0) h = ax < 18.4 ? -0.7 : dz * 1.1 - 0.05;
  else if (ax < 18.4 && dz < 2.2) {
    h = 0.42;
    paved = true;
  } else {
    h =
      0.42 + smooth(2.2, 15, dz) * 3.9 + (fbm2(x * 0.18, z * 0.18) - 0.5) * 1.3 * smooth(3, 10, dz);
    if (ax >= 18.4) h = Math.min(h, dz * 1.3 + 0.1 + fbm2(x * 0.5, z * 0.5) * 0.4);
    // The town's lanes are paved; above them the hill is meadow.
    paved = ax < 18 && dz < TOWN_DEPTH + (fbm2(x * 0.35, z * 0.35) - 0.5) * 3;
  }
  // The breakwater: a mole of dressed stone on a bank of rubble.
  if (x < BW_BOX.x0 || x > BW_BOX.x1 || z < BW_BOX.z0 || z > BW_BOX.z1) return { h, paved };
  for (const line of BREAKWATER) {
    const d = polyDist(x, z, line);
    if (d < 2.2) {
      const mole = d < 0.55 ? 0.5 : 0.5 - (d - 0.55) * 0.9;
      if (mole > h) {
        h = mole;
        paved = d < 0.5;
      }
    }
  }
  return { h, paved };
}

// The port's ground is sampled on a square grid.
const PORT_GRID: Grid = {
  nx: 231,
  nz: 103,
  wrap: false,
  place: (i, j) => [-46 + i * 0.4, -5 + j * 0.4, -46 + i * 0.4],
  ground: portGround,
};

/**
 * The ground's meshes, from buildGround's terrain samples: each island's, in the order of `islands`, then the port's.
 */
export function groundMeshes(
  islands: Map<string, Island>,
  terrain: Terrain,
): THREE.BufferGeometry[] {
  const meshes: THREE.BufferGeometry[] = [];
  for (const isl of islands.values()) {
    const g = terrainMesh(islandGrid(isl), terrain.islands[isl.id]!);
    g.translate(isl.x, 0, isl.z);
    meshes.push(g);
  }
  meshes.push(terrainMesh(PORT_GRID, terrain.port));
  return meshes;
}

// ---- painted primitives for the pieces built here: one color per part, as the models are
export function painted(
  geo: THREE.BufferGeometry,
  hex: string,
  { ao = 1, glow = 0, rough = 0.85 }: { ao?: number; glow?: number; rough?: number } = {},
): THREE.BufferGeometry {
  const n = geo.attributes.position!.count,
    [r, g, b] = rgb(hex);
  const paint = new Uint8Array(n * 4),
    fx = new Uint8Array(n * 4);
  for (let i = 0; i < n; i++) {
    paint.set([r * 255, g * 255, b * 255, ao * 255], i * 4);
    fx.set([glow * 255, rough * 255, 0, 0], i * 4);
  }
  geo.setAttribute('paint', new THREE.BufferAttribute(paint, 4, true));
  geo.setAttribute('fx', new THREE.BufferAttribute(fx, 4, true));
  geo.deleteAttribute('uv');
  return geo;
}

// The ink outline's copy of a mesh built from boxes: its corners welded, so the outline pushed out along the normals
// stays closed at every edge.
function inkHull(geo: THREE.BufferGeometry): THREE.BufferGeometry {
  const g = new THREE.BufferGeometry();
  g.setAttribute('position', geo.attributes.position!.clone());
  if (geo.index) g.setIndex(geo.index.clone());
  const welded = mergeVertices(g, 1e-3);
  g.dispose();
  welded.computeVertexNormals();
  return welded;
}

// ---- the islands and the ground
/**
 * The chart's islands, by id, for the ids of the game config's islands in its order: each known island in its own
 * place with its own landmarks, and a plain island in one of the spare places for each id the chart does not know.
 */
export function chartIslands(ids: Iterable<string>): Map<string, Island> {
  const islandIds = [...ids];
  for (const id of Object.keys(ISLANDS)) if (!islandIds.includes(id)) islandIds.push(id);
  const islands = new Map<string, Island>();
  let spare = 0;
  for (const id of islandIds) {
    const def = ISLANDS[id] ?? {
      x: SPARE[spare % SPARE.length]![0],
      z: SPARE[spare++ % SPARE.length]![1],
      R: 5.4,
      H: 1.4,
      seed: 4 + spare,
      beaches: [0.4, 1.3, 2.1, 3.0, 4.2, 5.4],
    };
    islands.set(id, makeIsland(id, def));
  }
  return islands;
}

/** Height of the land at a point: the port's ground or an island's, whichever is higher; below 0 is under water. */
export function landAt(islands: Map<string, Island>, x: number, z: number): number {
  let h = portGround(x, z).h;
  for (const isl of islands.values()) h = Math.max(h, isl.heightAt(x, z));
  return h;
}

/**
 * Everything on the chart that never changes, for its islands (chartIslands): what the ground is at each point of each
 * island's grid and the port's (terrain, which groundMeshes makes meshes of), the port's stonework and timber as two
 * meshes with their ink hulls, as pack data (solids, pack.ts), where each model of scenery stands (props, by
 * model: { x, y, z, s, ry }), the standards on the court (staticFlags), and the sea's two textures over the rectangle
 * SEA. dist holds, per texel, the distance to any land (red) and to natural shore (green), in units of SEA.far; bake
 * is bakeSea's colour and depth. Both are RGBA or RG bytes, row 0 at SEA.z0.
 */
export function buildGround(islands: Map<string, Island>) {
  const islandTerrain: Record<string, TerrainSamples> = {},
    solids: { geo: GeometryData; hull: GeometryData }[] = [];
  const props: Record<PropName, Prop[]> = {
    olive: [],
    ruinA: [],
    ruinB: [],
    urn: [],
    tuft: [],
    searock: [],
    villaA: [],
    villaB: [],
    villaC: [],
    villaD: [],
    villaE: [],
    villaF: [],
    windmill: [],
    cypress: [],
    chapel: [],
    lighthouse: [],
    well: [],
    throne: [],
  };
  const staticFlags: StaticFlag[] = [];
  for (const isl of islands.values()) {
    const { def } = isl;
    islandTerrain[isl.id] = terrainSamples(islandGrid(isl));
    // Scenery: put(name, local x, local z, size, turn) stands a model on the ground.
    const R = rng(def.seed * 7919);
    const put = (name: PropName, x: number, z: number, s: number, ry = R() * TAU) =>
      props[name].push({ x: isl.x + x, y: isl.local(x, z).h - 0.03, z: isl.z + z, s, ry });
    const free = (x: number, z: number, room = 0.6) => {
      const g0 = isl.local(x, z);
      if (g0.h < 0.5 || g0.paved || g0.path) return false;
      for (const b of isl.beaches)
        if (segDist(x, z, b.ux * b.r, b.uz * b.r, b.ux * 1.2, b.uz * 1.2) < room) return false;
      const e = 0.3;
      return (
        Math.abs(isl.local(x + e, z).h - isl.local(x - e, z).h) < 0.35 &&
        Math.abs(isl.local(x, z + e).h - isl.local(x, z - e).h) < 0.35
      );
    };
    const scatter = (name: PropName, count: number, s0: number, s1: number, room: number) => {
      for (let tries = 0, n = 0; n < count && tries < count * 40; tries++) {
        const a = R() * TAU,
          r = Math.sqrt(R()) * def.R * 0.95,
          x = Math.cos(a) * r,
          z = Math.sin(a) * r;
        if (!free(x, z, room)) continue;
        put(name, x, z, s0 + (s1 - s0) * R());
        n++;
      }
    };
    if (isl.id === 'agora') {
      // A broken colonnade in an arc around the back of the square, and the stolen urns stacked in a few big groups.
      for (let i = 0; i < 7; i++) {
        if (i === 4) continue;
        const a = Math.PI * 1.12 + (i / 6) * Math.PI * 0.76;
        put('ruinA', 0.4 + Math.cos(a) * 2.5, 0.3 + Math.sin(a) * 2.5, i % 3 === 1 ? 0.7 : 0.9, a);
      }
      for (const [x, z] of [
        [1.9, 1.3],
        [-1.4, 1.5],
        [0.5, 0.2],
      ] satisfies Point[])
        for (let i = 0; i < 3; i++)
          put('urn', x + Math.cos(i * 2.1) * 0.5, z + Math.sin(i * 2.1) * 0.5, 0.72 - i * 0.1);
      scatter('olive', 6, 0.6, 0.75, 0.9);
      scatter('ruinB', 1, 0.7, 0.8, 0.9);
    } else if (isl.id === 'stair') {
      scatter('olive', 9, 0.6, 0.75, 0.8);
      scatter('ruinB', 2, 0.7, 0.8, 0.9);
      // Broken columns stand in the flooded channel.
      const cx = Math.cos(def.channel!),
        cz = Math.sin(def.channel!);
      for (const t of [-3.2, -1.1, 1.4, 3.6])
        props.ruinA.push({ x: isl.x + cx * t, y: -0.5, z: isl.z + cz * t, s: 0.85, ry: t });
    } else if (isl.id === 'court') {
      // The well in the middle of the court, King Braggas's throne at its back facing the sea, a ring of columns,
      // and his violet standards.
      put('well', 0, 0, 1.15, 0.4);
      put('throne', 0, -2.05, 1.6, 0);
      for (let i = 0; i < 8; i++) {
        const a = Math.PI * 0.62 + (i / 7) * Math.PI * 1.76;
        put('ruinA', Math.cos(a) * 2.7, Math.sin(a) * 2.7 - 0.3, 0.85, a);
      }
      for (const x of [-1.35, 1.35]) {
        const y = isl.local(x, -2.3).h;
        staticFlags.push({
          x: isl.x + x,
          y: y + 2.8,
          z: isl.z - 2.3,
          color: BOSS,
          w: 0.95,
          hgt: 0.65,
        });
      }
      scatter('olive', 7, 0.6, 0.75, 0.8);
    } else {
      scatter('olive', 8, 0.5, 0.65, 0.7);
      scatter('ruinB', 2, 0.6, 0.7, 0.8);
    }
    // Cypresses in small stands, the islands' dark accents.
    scatter('cypress', 4, 0.7, 0.9, 0.8);
    // Boulders fallen from the cliffs onto each beach.
    for (const b of isl.beaches)
      for (const side of [-1, 1]) {
        const a = b.a + side * (0.2 + R() * 0.08);
        const r = isl.shoreAt(a, 0.2, def.R * 1.2);
        props.searock.push({
          x: isl.x + Math.cos(a) * (r + 0.25),
          y: 0,
          z: isl.z + Math.sin(a) * (r + 0.25),
          s: 0.35 + R() * 0.3,
          ry: R() * TAU,
        });
      }
    // Grass tufts on the green, and rocks in the surf off the cliffs.
    for (let tries = 0, n = 0; n < 30 && tries < 2000; tries++) {
      const a = R() * TAU,
        r = Math.sqrt(R()) * def.R,
        x = Math.cos(a) * r,
        z = Math.sin(a) * r;
      if (!free(x, z, 0)) continue;
      put('tuft', x, z, 0.8 + R() * 0.6);
      n++;
    }
    for (let i = 0; i < 26; i++) {
      const a = (i / 26) * TAU + R() * 0.2;
      if (isl.beaches.some((b) => Math.abs(angDiff(a, b.a)) < 0.35)) continue;
      let r = def.R * 0.8;
      while (isl.local(Math.cos(a) * r, Math.sin(a) * r).h > -0.15 && r < def.R * 1.5) r += 0.05;
      props.searock.push({
        x: isl.x + Math.cos(a) * (r + 0.2),
        y: -0.25,
        z: isl.z + Math.sin(a) * (r + 0.2),
        s: 0.6 + R() * 0.6,
        ry: R() * TAU,
      });
    }
  }

  // ---- the port
  const portTerrain = terrainSamples(PORT_GRID);
  {
    const R = rng(4242);
    const ground = (x: number, z: number) => portGround(x, z).h;
    // The town: a row of houses along the quay with the chapel among them, and more stepping up the two green
    // headlands at the harbor's sides, with trees between. Mostly tiled roofs, in a few sizes. Every house stands
    // upright and faces the harbor, turned only a little each, on a level footing: on a slope the footings step up it in
    // terraces, and a stone base fills in under the downhill side.
    const LANES = [-12.2, -4.6, 3.2, 10.8];
    const VILLAS: PropName[] = [
      'villaA',
      'villaC',
      'villaE',
      'villaA',
      'villaE',
      'villaB',
      'villaD',
      'villaF',
    ];
    const CHAPEL = { x: -1, z: QUAY_Z + 4.4 };
    const HARBOR = { x: 0, z: QUAY_Z - 5 };
    const TERRACE = 0.4;
    const houses: { x: number; z: number; r: number }[] = [];
    const footings: THREE.BufferGeometry[] = [];
    // The ground under a house's four corners, turned by ry: its lowest and highest points.
    const footprint = (x: number, z: number, s: number, ry: number) => {
      const c = Math.cos(ry),
        n = Math.sin(ry);
      let lo = Infinity,
        hi = -Infinity;
      for (const [u, v] of [
        [-0.5, -0.42],
        [0.5, -0.42],
        [-0.5, 0.42],
        [0.5, 0.42],
        [0, 0],
      ] satisfies Point[]) {
        const h = ground(x + (u * c + v * n) * s, z + (v * c - u * n) * s);
        lo = Math.min(lo, h);
        hi = Math.max(hi, h);
      }
      return { lo, hi };
    };
    // Turned to face the harbor, within jitter radians either way.
    const facing = (x: number, z: number, jitter: number) =>
      Math.atan2(HARBOR.x - x, HARBOR.z - z) + (R() - 0.5) * 2 * jitter;
    const house = (x: number, z: number, s: number, ry: number) => {
      const { lo, hi } = footprint(x, z, s, ry);
      // The floor is level with the uphill corner, rounded to a terrace step so neighbors share levels.
      const y = Math.max(0.42, Math.ceil((hi - 0.12) / TERRACE) * TERRACE);
      houses.push({ x, z, r: s * 0.6 });
      props[VILLAS[Math.floor(R() * VILLAS.length)]!].push({ x, y, z, s, ry });
      // The model's own footing reaches 0.4 of its size down; a deeper drop gets a stone base under it.
      const drop = y - lo;
      if (drop > s * 0.36)
        footings.push(
          painted(
            new THREE.BoxGeometry(s * 0.98, drop + 0.15, s * 0.82)
              .translate(0, y - s * 0.3 - (drop + 0.15) / 2, 0)
              .rotateY(ry)
              .translate(x, 0, z),
            '#d9c7a4',
            { ao: 0.9 },
          ),
        );
    };
    const clear = (x: number, z: number, r: number) =>
      houses.every((h) => Math.hypot(h.x - x, h.z - z) > h.r + r);
    houses.push({ ...CHAPEL, r: 1.6 });
    for (let x = -17.2; x < 17.4; x += 1.9 + R() * 0.7) {
      if (LANES.some((l) => Math.abs(x - l) < 1)) continue;
      const z = QUAY_Z + 3.2 + R() * 0.3,
        s = 1.45 + R() * 0.35;
      if (clear(x, z, s * 0.6)) house(x, z, s, Math.PI + (R() - 0.5) * 0.1);
    }
    for (let x = -16.6; x < 16.6; x += 2.2 + R() * 1.2) {
      if (R() < 0.45 || LANES.some((l) => Math.abs(x - l) < 1)) continue;
      const z = QUAY_Z + 5.4 + R() * 0.6,
        s = 1.35 + R() * 0.3;
      if (clear(x, z, s * 0.6)) house(x, z, s, Math.PI + (R() - 0.5) * 0.24);
    }
    // The headlands: houses in loose rows along the slope, a terrace step apart, each row a little higher up the hill.
    for (const side of [-1, 1])
      for (let n = 0, tries = 0; n < 11 && tries < 600; tries++) {
        const x = side * (18.8 + R() * 8),
          z = QUAY_Z - 3.8 + R() * 10;
        const h = ground(x, z);
        if (h < 0.8 || h > 4.2) continue;
        // Near a terrace's level, so the houses gather in rows along the contours.
        if (Math.abs(h / (TERRACE * 2) - Math.round(h / (TERRACE * 2))) > 0.22) continue;
        if (BREAKWATER.some((l) => polyDist(x, z, l) < 2)) continue;
        const gx = ground(x + 0.5, z) - ground(x - 0.5, z),
          gz = ground(x, z + 0.5) - ground(x, z - 0.5);
        if (Math.hypot(gx, gz) > 0.8) continue;
        const s = 1.3 + R() * 0.35;
        if (!clear(x, z, s * 0.6)) continue;
        house(x, z, s, facing(x, z, 0.15));
        n++;
      }
    props.chapel.push({ ...CHAPEL, y: ground(CHAPEL.x, CHAPEL.z) - 0.03, s: 2.1, ry: 0.15 });
    for (const [x, z, ry] of [
      [11.5, QUAY_Z + 12.6, 0.2],
      [15.2, QUAY_Z + 13.4, 0.3],
      [-13.5, QUAY_Z + 12.8, -0.2],
    ] satisfies [number, number, number][])
      props.windmill.push({ x, y: ground(x, z) - 0.05, z, s: 1.3, ry });
    props.lighthouse.push({ x: MOLE_TIP[0], y: 0.6, z: MOLE_TIP[1], s: 1.5, ry: 0 });
    // Groves of olives and cypresses between the houses and on the hill above them.
    for (let n = 0, tries = 0; n < 70 && tries < 2000; tries++) {
      const x = (R() - 0.5) * 64,
        z = QUAY_Z - 3 + R() * 19,
        g = portGround(x, z);
      if (g.h < 0.9 || g.paved || fbm2(x * 0.15 + 3, z * 0.15) < 0.45) continue;
      if (!clear(x, z, 0.5)) continue;
      if (props.windmill.some((w) => Math.hypot(w.x - x, w.z - z) < 1.2)) continue;
      if (R() < 0.35)
        props.cypress.push({ x, y: g.h - 0.05, z, s: 0.8 + R() * 0.35, ry: R() * TAU });
      else props.olive.push({ x, y: g.h - 0.03, z, s: 0.55 + R() * 0.2, ry: R() * TAU });
      n++;
    }
    // Rubble along the outside of the breakwater, and the mole itself: dressed blocks along its top, with a parapet on
    // its seaward side.
    const stones: THREE.BufferGeometry[] = [];
    const block = (
      x: number,
      y: number,
      z: number,
      w: number,
      h: number,
      d: number,
      ry: number,
      hex: string,
    ) =>
      stones.push(
        painted(new THREE.BoxGeometry(w, h, d).rotateY(ry).translate(x, y, z), hex, { ao: 0.95 }),
      );
    const STONE = ['#e8c995', '#dcb985', '#efd6a6', '#d4ad78'];
    stones.push(...footings);
    for (const line of BREAKWATER)
      for (let i = 1; i < line.length; i++) {
        const [ax, az] = line[i - 1]!,
          [bx, bz] = line[i]!,
          len = Math.hypot(bx - ax, bz - az);
        const nx = -(bz - az) / len,
          nz = (bx - ax) / len,
          yaw = Math.atan2(-(bz - az), bx - ax);
        for (let t = 0; t < len; t += 1.1) {
          const k = t / len;
          const side = Math.sign(nx * (ax + (bx - ax) * k) + nz * (az + (bz - az) * k)) || 1;
          props.searock.push({
            x: ax + (bx - ax) * k + nx * side * 1.2,
            y: -0.2,
            z: az + (bz - az) * k + nz * side * 1.2,
            s: 0.75 + R() * 0.45,
            ry: R() * TAU,
          });
        }
        for (let t = 0, n = 0; t < len - 0.05; n++) {
          const L = Math.min(0.7 + R() * 0.5, len - t),
            m = (t + L / 2) / len;
          const cx = ax + (bx - ax) * m,
            cz = az + (bz - az) * m;
          const side = Math.sign(nx * cx + nz * cz) || 1;
          block(cx, 0.54, cz, L - 0.05, 0.16, 0.86, yaw, STONE[n % 4]!);
          block(
            cx + nx * side * 0.5,
            0.72,
            cz + nz * side * 0.5,
            L - 0.06,
            0.36,
            0.26,
            yaw,
            STONE[(n + 2) % 4]!,
          );
          t += L;
        }
      }
    // The quay's edge: a course of big coping stones, and bollards to tie up to.
    for (let x = -18.3, n = 0; x < 18.3; n++) {
      const L = Math.min(0.8 + R() * 0.5, 18.3 - x);
      block(x + L / 2, 0.47, QUAY_Z + 0.22, L - 0.05, 0.14, 0.5, 0, STONE[n % 4]!);
      x += L;
    }
    // Cargo on the quay between the piers: stacked crates, and amphorae standing in groups.
    for (let x = -17.2; x < 17.2; x += 1.3 + R() * 1.8) {
      if (nearPier(x, 1.1)) continue;
      const z = QUAY_Z + 1.0 + R() * 1.0;
      if (R() < 0.5)
        for (let k = 0, n = 1 + Math.floor(R() * 3); k < n; k++)
          block(
            x + (k % 2) * 0.36 - 0.18,
            0.42 + 0.14 + (k > 1 ? 0.28 : 0),
            z + (R() - 0.5) * 0.1,
            0.32,
            0.28,
            0.32,
            R() * 0.4,
            ['#b5824c', '#9c6b3c', '#c4935a'][k % 3]!,
          );
      else
        for (let k = 0; k < 3; k++)
          props.urn.push({
            x: x + Math.cos(k * 2.1) * 0.22,
            y: 0.4,
            z: z + Math.sin(k * 2.1) * 0.22,
            s: 0.3 - k * 0.03,
            ry: R() * TAU,
          });
    }
    const posts: THREE.BufferGeometry[] = [];
    for (let i = 0; i < PIERS; i++)
      for (const sx of [-0.62, 0.62])
        posts.push(
          painted(
            new THREE.CylinderGeometry(0.07, 0.09, 0.2, 8).translate(
              pierX(i) + sx,
              0.6,
              QUAY_Z + 0.35,
            ),
            '#3a3350',
            { rough: 0.4 },
          ),
        );
    // The piers: plank decks on posts, a bollard at each end.
    for (let i = 0; i < PIERS; i++) {
      const x = pierX(i);
      for (let z = QUAY_Z + 0.2, k = 0; z > PIER_TIP; z -= 0.68, k++) {
        const len = Math.min(0.68, z - PIER_TIP);
        posts.push(
          painted(
            new THREE.BoxGeometry(0.66, 0.1, len - 0.05).translate(x, 0.34, z - len / 2),
            ['#c08a52', '#b17a45', '#c99860'][k % 3]!,
          ),
        );
        if (k % 2 === 0)
          for (const sx of [-1, 1])
            posts.push(
              painted(
                new THREE.CylinderGeometry(0.06, 0.07, 1.05, 6).translate(
                  x + sx * 0.3,
                  -0.12,
                  z - len + 0.1,
                ),
                '#6b4a30',
              ),
            );
      }
      for (const sx of [-0.24, 0.24])
        posts.push(
          painted(
            new THREE.CylinderGeometry(0.05, 0.06, 0.26, 6).translate(x + sx, 0.5, PIER_TIP + 0.12),
            '#5a3a26',
          ),
        );
    }
    for (const list of [stones, posts]) {
      const geo = mergeGeometries(list);
      solids.push({ geo: geometryData(geo), hull: geometryData(inkHull(geo)) });
    }
  }

  // ---- sea: clear over the sand at the shores, deepening away from them, with foam at every shore. Its texture holds,
  // per texel, the distance to any land (where foam breaks) and to natural shore only (how deep the water is): the
  // quay and the breakwater stand in deep water, so the harbor is not drawn as shallows.
  const DW = Math.round((SEA.x1 - SEA.x0) / SEA.res),
    DH = Math.round((SEA.z1 - SEA.z0) / SEA.res);
  const D2 = Math.SQRT2;
  // Two chamfer passes give each texel its distance to the nearest texel of land.
  function chamfer(land: Uint8Array): Float32Array {
    const dist = new Float32Array(DW * DH);
    for (let j = 0; j < DH; j++)
      for (let i = 0; i < DW; i++) dist[j * DW + i] = land[j * DW + i] ? 0 : 1e9;
    for (let j = 0; j < DH; j++)
      for (let i = 0; i < DW; i++) {
        let d = dist[j * DW + i]!;
        if (i > 0) d = Math.min(d, dist[j * DW + i - 1]! + 1);
        if (j > 0) d = Math.min(d, dist[(j - 1) * DW + i]! + 1);
        if (i > 0 && j > 0) d = Math.min(d, dist[(j - 1) * DW + i - 1]! + D2);
        if (i < DW - 1 && j > 0) d = Math.min(d, dist[(j - 1) * DW + i + 1]! + D2);
        dist[j * DW + i] = d;
      }
    for (let j = DH - 1; j >= 0; j--)
      for (let i = DW - 1; i >= 0; i--) {
        let d = dist[j * DW + i]!;
        if (i < DW - 1) d = Math.min(d, dist[j * DW + i + 1]! + 1);
        if (j < DH - 1) d = Math.min(d, dist[(j + 1) * DW + i]! + 1);
        if (i < DW - 1 && j < DH - 1) d = Math.min(d, dist[(j + 1) * DW + i + 1]! + D2);
        if (i > 0 && j < DH - 1) d = Math.min(d, dist[(j + 1) * DW + i - 1]! + D2);
        dist[j * DW + i] = d;
      }
    return dist;
  }
  const anyLand = new Uint8Array(DW * DH),
    shore = new Uint8Array(DW * DH);
  for (let j = 0; j < DH; j++)
    for (let i = 0; i < DW; i++) {
      const x = SEA.x0 + (i + 0.5) * SEA.res,
        z = SEA.z0 + (j + 0.5) * SEA.res;
      let isl = -9;
      for (const o of islands.values()) isl = Math.max(isl, o.heightAt(x, z));
      const port = portGround(x, z).h;
      anyLand[j * DW + i] = isl > 0 || port > 0 ? 1 : 0;
      shore[j * DW + i] = isl > 0 || (port > 0 && Math.abs(x) > 19.5) ? 1 : 0;
    }
  const distAll = chamfer(anyLand),
    distShore = chamfer(shore);
  const distBytes = new Uint8Array(DW * DH * 2);
  const toByte = (d: number) => Math.min(255, ((d * SEA.res) / SEA.far) * 255);
  for (let k = 0; k < DW * DH; k++) {
    distBytes[k * 2] = toByte(distAll[k]!);
    distBytes[k * 2 + 1] = toByte(Math.min(distShore[k]!, distAll[k]! + 2.2 / SEA.res));
  }
  const dist: TextureBytes = { width: DW, height: DH, data: distBytes };
  const terrain: Terrain = { islands: islandTerrain, port: portTerrain };
  return { terrain, solids, props, staticFlags, dist, bake: bakeSea(dist, SEA) };
}

// ---- the sea's colour and depth, which never change
// The shaders' value noise (NOISE in paint.ts) on the CPU, in the GPU's 32-bit floats where the hash needs them.
const f32 = Math.fround;
const fract = (x: number) => x - Math.floor(x);
const H1 = f32(123.34),
  H2 = f32(456.21),
  H3 = f32(45.32);
function h21(x: number, y: number): number {
  let px = f32(fract(f32(x * H1))),
    py = f32(fract(f32(y * H2)));
  const d = f32(f32(px * f32(px + H3)) + f32(py * f32(py + H3)));
  px = f32(px + d);
  py = f32(py + d);
  return fract(f32(px * py));
}
function vn(x: number, y: number): number {
  const ix = Math.floor(x),
    iy = Math.floor(y);
  let fx = x - ix,
    fy = y - iy;
  fx = fx * fx * (3 - 2 * fx);
  fy = fy * fy * (3 - 2 * fy);
  const a = h21(ix, iy),
    b = h21(ix + 1, iy),
    c = h21(ix, iy + 1),
    d = h21(ix + 1, iy + 1);
  return (a + (b - a) * fx) * (1 - fy) + (c + (d - c) * fx) * fy;
}
const fbm = (x: number, y: number) =>
  vn(x, y) * 0.5 + vn(x * 2.1 + 7, y * 2.1 + 7) * 0.3 + vn(x * 4.3 + 3, y * 4.3 + 3) * 0.2;
// A colour given in sRGB-like terms, in linear light (NOISE's S).
// Math.pow, not **, so that the build's bake can give it the same bits on every machine (board/build/portable-math.ts).
const S = (r: number, g: number, b: number): RGB => [
  Math.pow(r, 2.2),
  Math.pow(g, 2.2),
  Math.pow(b, 2.2),
];
const SHALLOW = S(0.58, 0.91, 0.82),
  TURQUOISE = S(0.22, 0.76, 0.77),
  TEAL = S(0.08, 0.53, 0.7),
  DEEP = S(0.11, 0.36, 0.59),
  WASH_DEEP = S(0.08, 0.26, 0.49),
  WASH_GREEN = S(0.12, 0.42, 0.57);

/**
 * The sea's unchanging colour and depth at world point (x, z), where the water is `deep` deep before the sea floor's
 * own ripple: [linear r, g, b, depth].
 */
function seaDepth(
  x: number,
  z: number,
  deep: number,
): [r: number, g: number, b: number, depth: number] {
  const d = deep + (fbm(x * 0.22, z * 0.22) - 0.5) * 1.1;
  // Depth: pale aqua over the sand, turquoise, teal, then the open sea's ultramarine.
  let c = mix3(SHALLOW, TURQUOISE, smooth(0.15, 1.2, d));
  c = mix3(c, TEAL, smooth(1.1, 3.4, d));
  c = mix3(c, DEEP, smooth(3, 7, d));
  // The open sea in broad washes of colour, as if painted: greener in places, deeper in others.
  const wash = fbm(x * 0.045, z * 0.045);
  c = mix3(c, mix3(WASH_DEEP, WASH_GREEN, smooth(0.3, 0.75, wash)), smooth(6, 8, deep) * 0.85);
  // The darker edge where the sand shelf drops away.
  const k = 1 - 0.09 * smooth(0.5, 0, Math.abs(d - 1.45));
  return [c[0] * k, c[1] * k, c[2] * k, d];
}

/**
 * The sea's unchanging colour and depth over the rectangle `sea`, at twice the resolution of the distance texture
 * `dist` (buildGround's): RGBA bytes, row 0 at sea.z0, as the sea's material reads them. Colour is
 * stored as its square root, so the dark water keeps its gradations in 8 bits, and depth in alpha in units of sea.far.
 */
function bakeSea(dist: TextureBytes, sea: typeof SEA): TextureBytes {
  const dw = dist.width,
    dh = dist.height,
    src = dist.data;
  const w = dw * 2,
    h = dh * 2;
  const out = new Uint8Array(w * h * 4);
  const unorm = (v: number) => Math.round(clamp(v, 0, 1) * 255);
  for (let py = 0; py < h; py++) {
    // The distance texture's texels around this one, as the GPU samples them with linear filtering.
    const ty = (py + 0.5) / 2 - 0.5,
      y0 = Math.floor(ty),
      fy = ty - y0;
    const r0 = clamp(y0, 0, dh - 1) * dw,
      r1 = clamp(y0 + 1, 0, dh - 1) * dw;
    const z = sea.z0 + ((py + 0.5) / h) * (sea.z1 - sea.z0);
    for (let px = 0; px < w; px++) {
      const tx = (px + 0.5) / 2 - 0.5,
        x0 = Math.floor(tx),
        fx = tx - x0;
      const c0 = clamp(x0, 0, dw - 1),
        c1 = clamp(x0 + 1, 0, dw - 1);
      const g = (k: number) => src[k * 2 + 1]! / 255;
      const deep =
        ((g(r0 + c0) * (1 - fx) + g(r0 + c1) * fx) * (1 - fy) +
          (g(r1 + c0) * (1 - fx) + g(r1 + c1) * fx) * fy) *
        sea.far;
      const x = sea.x0 + ((px + 0.5) / w) * (sea.x1 - sea.x0);
      const c = seaDepth(x, z, deep);
      const o = (py * w + px) * 4;
      out[o] = unorm(Math.sqrt(c[0]));
      out[o + 1] = unorm(Math.sqrt(c[1]));
      out[o + 2] = unorm(Math.sqrt(c[2]));
      out[o + 3] = unorm(c[3] / sea.far);
    }
  }
  return { width: w, height: h, data: out };
}
