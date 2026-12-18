// Camera math for the board: the pitch that goes with each zoom distance, and what two fingers on the screen ask for.

/** The camera's distances from the point it looks at: the closest, the one that frames the whole board, and the farthest. */
export interface ZoomRange {
  min: number;
  home: number;
  max: number;
}

/** The camera's pitch above the ground, in radians, at the three distances of a ZoomRange. */
export interface PitchRange {
  low: number;
  home: number;
  high: number;
}

/**
 * The camera's pitch at a distance. The camera looks down steeply from far away and levels out as it comes
 * down to the board. The pitch changes evenly with each zoom step, which multiplies the distance.
 */
export function pitchAt(distance: number, zoom: ZoomRange, pitch: PitchRange): number {
  const along = (from: number, to: number) =>
    to > from ? Math.min(Math.max(Math.log(distance / from) / Math.log(to / from), 0), 1) : 0;
  if (distance < zoom.home)
    return pitch.low + (pitch.home - pitch.low) * along(zoom.min, zoom.home);
  return pitch.home + (pitch.high - pitch.home) * along(zoom.home, zoom.max);
}

export interface Point {
  x: number;
  y: number;
}

/** Two fingers on the screen: how far apart they are, and the direction from the first to the second. */
export interface Span {
  dist: number;
  angle: number;
}

export function spanOf(a: Point, b: Point): Span {
  return { dist: Math.hypot(b.x - a.x, b.y - a.y), angle: Math.atan2(b.y - a.y, b.x - a.x) };
}

/**
 * What moving two fingers from one span to another asks of the camera: `zoom` multiplies its distance, so
 * spreading the fingers brings it closer, and `twist` is how far the fingers turned, in radians, clockwise
 * on the screen.
 */
export function pinchStep(from: Span, to: Span): { zoom: number; twist: number } {
  const turn = to.angle - from.angle;
  return {
    zoom: to.dist > 0 && from.dist > 0 ? from.dist / to.dist : 1,
    // The direction wraps at half a turn, so take the short way round.
    twist: Math.atan2(Math.sin(turn), Math.cos(turn)),
  };
}

/**
 * The keys that drive the camera, by physical key (`KeyboardEvent.code`), as the pair of key lists that move each way
 * and back. The arrow keys pan as W, A, S and D do.
 */
const DRIVE = {
  forward: [
    ['KeyW', 'ArrowUp'],
    ['KeyS', 'ArrowDown'],
  ],
  right: [
    ['KeyD', 'ArrowRight'],
    ['KeyA', 'ArrowLeft'],
  ],
  turn: [['KeyQ'], ['KeyE']],
} as const;

/** The keys keyVelocity reads. */
export const DRIVE_KEYS: ReadonlySet<string> = new Set(Object.values(DRIVE).flat(2));

/**
 * How fast the held keys ask the camera to move, a second. W and S (or the up and down arrows) move it forward and back
 * across the board, away from and toward the camera along the ground, and A and D (or the left and right arrows) to the
 * left and right: `x` and `z` are that velocity on the ground, at `rates.pan` camera distances a second, so the board
 * crosses the screen at the same pace at every zoom.
 * Q and E turn the view left and right around the point it looks at: `turn` is how fast to turn the camera's offset
 * around the vertical axis, at `rates.turn` radians a second. `offset` is the camera's position less that point.
 * Opposite keys held together cancel out.
 */
export function keyVelocity(
  held: ReadonlySet<string>,
  offset: { x: number; y: number; z: number },
  rates: { pan: number; turn: number },
): { x: number; z: number; turn: number } {
  const anyHeld = (keys: readonly string[]) => keys.some((k) => held.has(k));
  const axis = ([plus, minus]: readonly [readonly string[], readonly string[]]) =>
    Number(anyHeld(plus)) - Number(anyHeld(minus));
  const forward = axis(DRIVE.forward),
    right = axis(DRIVE.right);
  // Forward is -offset along the ground, and right is a quarter turn clockwise from it, seen from above.
  const x = right * offset.z - forward * offset.x,
    z = -forward * offset.z - right * offset.x,
    along = Math.hypot(x, z);
  const scale = along ? (rates.pan * Math.hypot(offset.x, offset.y, offset.z)) / along : 0;
  return { x: x * scale, z: z * scale, turn: axis(DRIVE.turn) * rates.turn };
}

/** A point on the ground. */
export interface GroundPoint {
  x: number;
  z: number;
}

/**
 * Keeps a point on the ground within `reach` of the nearest of `segments`, each a line between two points (the same
 * point twice for a lone one): a point farther out moves straight back toward the nearest point of the nearest
 * segment until it is `reach` away. Returns where the point ends up, and how far that is from the segments.
 */
export function keepNear(
  segments: readonly (readonly [GroundPoint, GroundPoint])[],
  x: number,
  z: number,
  reach: number,
): { x: number; z: number; distance: number } {
  let nx = x,
    nz = z,
    best = Infinity;
  for (const [a, b] of segments) {
    const ex = b.x - a.x,
      ez = b.z - a.z,
      length2 = ex * ex + ez * ez;
    const along = length2
      ? Math.min(Math.max(((x - a.x) * ex + (z - a.z) * ez) / length2, 0), 1)
      : 0;
    const px = a.x + ex * along,
      pz = a.z + ez * along,
      d = Math.hypot(x - px, z - pz);
    if (d < best) [nx, nz, best] = [px, pz, d];
  }
  if (best <= reach) return { x, z, distance: best };
  const pull = reach / best;
  return { x: nx + (x - nx) * pull, z: nz + (z - nz) * pull, distance: reach };
}

/**
 * Moves a point on the ground from `from` to `to` while keeping it within `reach` of `segments` (keepNear) the whole
 * way, in pieces of half the reach: a long move stops where it first meets the edge of the reach, and does not jump
 * across a stretch outside the reach at least one reach wide to land beyond it. `from` is within reach. Returns where
 * the point ends up, and how far that is from the segments.
 */
export function keepNearAlong(
  segments: readonly (readonly [GroundPoint, GroundPoint])[],
  from: GroundPoint,
  to: GroundPoint,
  reach: number,
): { x: number; z: number; distance: number } {
  const piece = reach / 2,
    pieces = Math.max(1, Math.ceil(Math.hypot(to.x - from.x, to.z - from.z) / piece));
  let at = keepNear(segments, from.x, from.z, reach);
  // Each piece heads for `to` from where the last one ended, so a move held back at the edge slides along it.
  for (let i = 0; i < pieces; i++) {
    const left = Math.hypot(to.x - at.x, to.z - at.z);
    if (left === 0) break;
    const step = Math.min(1, piece / left);
    at = keepNear(segments, at.x + (to.x - at.x) * step, at.z + (to.z - at.z) * step, reach);
  }
  return at;
}

/** A point of the board, as its x, y and z from the point the camera looks at. */
export type FramedPoint = readonly [number, number, number];

/** What a framing has to fit the board into. */
export interface FramingArea {
  /** The camera's pitch above the ground, in radians. It looks along the board's z axis, toward smaller z. */
  pitch: number;
  /** The camera's vertical field of view, in radians. */
  fov: number;
  /** The screen's width over its height. */
  aspect: number;
  /** The shares of the screen's width and height that the board may fill, around the point the camera looks at. */
  width: number;
  height: number;
}

/**
 * The closest distance from the point the camera looks at from which every point is inside the area. A point's place
 * on the screen is its offset across or up the view over its depth, so each point and each direction asks for a
 * distance of its own, and the framing takes the farthest of them. An area with no width or no height fits nothing, and
 * asks for an infinite distance.
 */
export function framingDistance(points: Iterable<FramedPoint>, area: FramingArea): number {
  const sin = Math.sin(area.pitch),
    cos = Math.cos(area.pitch);
  const reachY = Math.tan(area.fov / 2) * area.height,
    reachX = Math.tan(area.fov / 2) * area.aspect * area.width;
  // With no room to fit the board into, as when the panels cover the screen, stand as far back as the caller allows.
  if (!(reachX > 0 && reachY > 0)) return Infinity;
  let distance = 0;
  for (const [x, y, z] of points) {
    // How much nearer the camera the point is than the point it looks at, and how far up the view it is from it.
    const nearer = y * sin + z * cos,
      up = y * cos - z * sin;
    distance = Math.max(distance, Math.abs(x) / reachX + nearer, Math.abs(up) / reachY + nearer);
  }
  return distance;
}

/** The framed points as the camera sees them: across, toward it and up, from the point it looks at. */
function place(points: readonly FramedPoint[], pitch: number) {
  const sin = Math.sin(pitch),
    cos = Math.cos(pitch);
  return points.map(([x, y, z]) => ({ x, nearer: y * sin + z * cos, up: y * cos - z * sin }));
}

/** How far up the screen the highest and the lowest point are from a distance, as the tangents of their angles. */
function spanAt(placed: readonly { nearer: number; up: number }[], distance: number) {
  let top = -Infinity,
    bottom = Infinity;
  for (const p of placed) {
    const t = p.up / (distance - p.nearer);
    top = Math.max(top, t);
    bottom = Math.min(bottom, t);
  }
  return { top, bottom };
}

/**
 * The closest distance from which every point fits the area once the view is shifted up or down to center them
 * (framedRise). framingDistance keeps the point the camera looks at in the area's middle, so it keeps the same reach
 * above that point and below: a board whose figures stand up from its far edge reaches higher than its near edge goes
 * low, and is framed smaller than the area allows. Here only the points' height on the screen has to fit, wherever it
 * sits. Across, the view stays centered, as in framingDistance.
 */
export function shiftedFramingDistance(points: readonly FramedPoint[], area: FramingArea): number {
  const tan = Math.tan(area.fov / 2);
  const reachY = tan * area.height,
    reachX = tan * area.aspect * area.width;
  if (!(reachX > 0 && reachY > 0) || points.length === 0) return Infinity;
  const placed = place(points, area.pitch);
  let across = 0,
    nearest = -Infinity;
  for (const p of placed) {
    across = Math.max(across, Math.abs(p.x) / reachX + p.nearer);
    nearest = Math.max(nearest, p.nearer);
  }
  // Centered on the point looked at, the points fit from framingDistance's distance, and from nowhere nearer than the
  // nearest point. Between the two, the farther the camera, the smaller the points' height on the screen.
  let far = framingDistance(points, area),
    near = nearest;
  for (let i = 0; i < 50; i++) {
    const mid = (near + far) / 2;
    const { top, bottom } = spanAt(placed, mid);
    if (top - bottom <= 2 * reachY) far = mid;
    else near = mid;
  }
  return Math.max(far, across);
}

/**
 * How far above the point the camera looks at the middle of the points' height is on the screen, from a distance, as a
 * share of half the screen's height. Shifting the view down by it centers the points up and down.
 */
export function framedRise(
  points: readonly FramedPoint[],
  area: Pick<FramingArea, 'pitch' | 'fov'>,
  distance: number,
): number {
  if (points.length === 0 || !Number.isFinite(distance)) return 0;
  const { top, bottom } = spanAt(place(points, area.pitch), distance);
  return (top + bottom) / 2 / Math.tan(area.fov / 2);
}
