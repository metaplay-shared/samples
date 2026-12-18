// What the board's camera frames (scene.ts): the whole island in what the interface panels leave free of the canvas, the
// pitch that goes with each distance, and the bound that keeps the camera looking at a point over the island.
import * as THREE from 'three';
import type { OrbitControls } from 'three/addons/controls/OrbitControls.js';
import { framedRise, keepNearAlong, pitchAt, shiftedFramingDistance } from './camera.ts';
import type { FramedPoint, GroundPoint, ZoomRange } from './camera.ts';
import { SQ3, key, neighborsOf } from './hex.ts';
import type { Inset } from './marker.ts';
import type { Hex } from './types.ts';

/** The framing view: the camera's position, then the point it looks at. */
export const VIEW = [0, 21.5, 23.5, 0, 0, 0.9] as const;
// The camera's pitch follows its distance: steep from far away, more level as it comes down to the board,
// and the framing view's own pitch at the framing distance. The player turns the board freely, and
// changes the pitch only by zooming. A close-up (`at`) names its own pitch and leaves it free.
const PITCH = {
  low: THREE.MathUtils.degToRad(17),
  home: Math.atan2(VIEW[1] - VIEW[4], VIEW[2] - VIEW[5]),
  high: THREE.MathUtils.degToRad(68),
};

/** A close-up: the point on the board it looks at, its distance, and its pitch in degrees (41.3 unless given). */
export type CloseUp = readonly [x: number, z: number, distance: number, pitch?: number];

// What the framing view has to show of each hex: its four outer corners on the ground, and the top of a figure standing
// on it with its name tag.
const FIGURE_TOP = 3;
// The share of the free area the island fills, which leaves its shore and the sea a margin around it.
const FILL = 0.9;
// The nearest the framing view comes, however small the island: the pitch levels out between this distance and the
// closest zoom (pitchAt), and a framing view next to the closest zoom would leave that change no room.
const NEAREST_FRAMING = 24;

/** The points the framing view has to show of the island's hexes, as offsets from the point the camera looks at. */
export function framedPoints(cells: readonly GroundPoint[]): FramedPoint[] {
  return cells.flatMap((c): FramedPoint[] => {
    const x = c.x - VIEW[3],
      z = c.z - VIEW[5];
    return [
      [x - SQ3 / 2, -VIEW[4], z - 1],
      [x + SQ3 / 2, -VIEW[4], z - 1],
      [x - SQ3 / 2, -VIEW[4], z + 1],
      [x + SQ3 / 2, -VIEW[4], z + 1],
      [x, FIGURE_TOP - VIEW[4], z],
    ];
  });
}

/**
 * Sets the framing distance, where the camera has the framing view's own pitch: far enough that the framed points fit
 * the area the inset leaves free of the canvas (taken as 1600 by 1000 while it has no size yet), for a camera with the
 * given vertical field of view in degrees, and no farther, so a small island is drawn as large as a big one. It follows
 * the canvas's size and the panels, whether or not the camera is framed. Returns how far up the screen the framed
 * points' middle is from the point the camera looks at, as a share of half the canvas's height, at that distance: the
 * view is shifted down by it, so the island is centered in the free area and not only the point it looks at.
 */
export function fitZoomRange(
  zoom: ZoomRange,
  framed: readonly FramedPoint[],
  fov: number,
  canvas: HTMLCanvasElement,
  inset: Inset,
): number {
  const w = canvas.clientWidth || 1600,
    h = canvas.clientHeight || 1000;
  const area = {
    pitch: PITCH.home,
    fov: THREE.MathUtils.degToRad(fov),
    aspect: w / h,
    width: (FILL * (w - inset.left - inset.right)) / w,
    height: (FILL * (h - inset.top - inset.bottom)) / h,
  };
  zoom.home = THREE.MathUtils.clamp(
    shiftedFramingDistance(framed, area),
    NEAREST_FRAMING,
    zoom.max,
  );
  return framedRise(framed, area, zoom.home);
}

const lookOff = new THREE.Vector3(),
  lookAround = new THREE.Spherical();

/**
 * Sets the pitch for the camera's distance, both on the camera and as the controls' bound. Called wherever the distance
 * or the zoom range changes, so the camera is never read with one distance and another distance's pitch.
 */
export function lockPitch(
  camera: THREE.PerspectiveCamera,
  controls: OrbitControls,
  zoom: ZoomRange,
): void {
  lookAround.setFromVector3(lookOff.subVectors(camera.position, controls.target));
  const polar = Math.PI / 2 - pitchAt(lookAround.radius, zoom, PITCH);
  controls.minPolarAngle = controls.maxPolarAngle = polar;
  lookAround.phi = polar;
  camera.position.setFromSpherical(lookAround).add(controls.target);
  // What reads the camera between frames (cellAt for a press, screenOf) sees it as it is now, not as last drawn.
  camera.lookAt(controls.target);
  camera.updateMatrixWorld();
}

/**
 * Frames the whole board under the tactical camera at the framing distance (fitZoomRange), or a close-up when `at` is
 * given. The player can zoom from high above down to a low view across the board toward the horizon.
 */
export function frameView(
  camera: THREE.PerspectiveCamera,
  controls: OrbitControls,
  zoom: ZoomRange,
  at: CloseUp | undefined,
): void {
  controls.target.set(VIEW[3], VIEW[4], VIEW[5]);
  camera.position
    .set(VIEW[0], VIEW[1], VIEW[2])
    .sub(controls.target)
    .setLength(zoom.home)
    .add(controls.target);
  if (at) {
    controls.maxPolarAngle = 1.42;
    controls.minPolarAngle = 0.35;
    const pitch = THREE.MathUtils.degToRad(at[3] ?? 41.3);
    controls.target.set(at[0], 0.6, at[1]);
    camera.position.set(at[0], 0.6 + at[2] * Math.sin(pitch), at[1] + at[2] * Math.cos(pitch));
  } else lockPitch(camera, controls, zoom);
  controls.update();
}

/** How far from the lines between neighboring hex centers the camera may look. */
export const ISLAND_REACH = 1;

/**
 * The island's outline for keepOverIsland: a line between each pair of neighboring hexes, and a lone hex's center
 * twice.
 */
export function islandEdges(
  cells: readonly IslandHex[],
  byKey: ReadonlyMap<string, IslandHex>,
): [GroundPoint, GroundPoint][] {
  return cells.flatMap((c): [GroundPoint, GroundPoint][] => {
    const next = neighborsOf(c.q, c.r)
      .map((n) => byKey.get(key(n.q, n.r)))
      .filter((n): n is IslandHex => !!n && (n.q > c.q || (n.q === c.q && n.r > c.r)));
    return next.length ? next.map((n): [GroundPoint, GroundPoint] => [c, n]) : [[c, c]];
  });
}

/** A hex of the island, where the board draws it. */
type IslandHex = Hex & GroundPoint;

/**
 * The orbit controls' own damped pan, for keepOverIsland to take the part of it that heads out to sea. _panOffset is
 * private to three's OrbitControls: should an upgrade take it away, there is none, and only the drag's glide is left as
 * it is.
 */
export function orbitGlide(controls: OrbitControls): GroundPoint | undefined {
  return (controls as unknown as { _panOffset?: THREE.Vector3 })._panOffset;
}

/** Where the island bound last left the point the camera looks at, and how far that is from the island. */
export interface IslandBound {
  readonly edges: readonly (readonly [GroundPoint, GroundPoint])[];
  readonly last: GroundPoint;
  fromIsland: number;
}

/**
 * Keeps the camera looking at a point over the island: within ISLAND_REACH of the island's edges, so the bound follows
 * the island's own outline, and runs straight along a straight coast. Part of the island stays in the middle of the
 * view, however the camera moves.
 *
 * It runs once a frame, before the frame is drawn, after everything that moves the camera. It follows the path from
 * where it last left the camera, so a long move, as in a slow frame, stops where it first meets the edge instead of
 * jumping across a bay. Where it holds the camera back, it also takes away the part of each glide that heads out to
 * sea, such as the keys' and the controls' own damped pan, so turning back answers at once.
 */
export function keepOverIsland(
  bound: IslandBound,
  camera: THREE.Camera,
  target: THREE.Vector3,
  glides: readonly (GroundPoint | undefined)[],
): void {
  const kept = keepNearAlong(bound.edges, bound.last, target, ISLAND_REACH),
    dx = kept.x - target.x,
    dz = kept.z - target.z;
  bound.fromIsland = kept.distance;
  bound.last.x = kept.x;
  bound.last.z = kept.z;
  if (!dx && !dz) return;
  target.x += dx;
  target.z += dz;
  camera.position.x += dx;
  camera.position.z += dz;
  // (dx, dz) points back toward the island.
  for (const glide of glides) {
    if (!glide) continue;
    const out = (glide.x * dx + glide.z * dz) / (dx * dx + dz * dz);
    if (out < 0) {
      glide.x -= out * dx;
      glide.z -= out * dz;
    }
  }
}
