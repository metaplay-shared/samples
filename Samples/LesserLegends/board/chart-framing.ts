// What the Sea Chart's camera frames (chart.ts): the whole chart, grown to take in every place in use, or the player's
// own search; and the view that fits a part of the chart into what the interface leaves free of the canvas.
import * as THREE from 'three';
import { QUAY_Z } from './chart-ground.ts';
import type { Inset } from './marker.ts';
import { shoreOf } from './chart-layout.ts';
import type { Island } from './chart-ground.ts';
import { MOUTH_OUT } from './chart-layout.ts';
import type { Layout, Token } from './chart-layout.ts';
import type { ChartState } from './chart-types.ts';

/** A part of the chart: its west, east, north and south edges, in world units. */
export interface Box {
  x0: number;
  x1: number;
  z0: number;
  z1: number;
}

/** Where the camera looks at on the sea, and how far back it is. */
export interface View {
  x: number;
  z: number;
  dist: number;
}

// What the chart frames: the port, the islands and their nearest anchorages.
export const FRAME: Readonly<Box> = { x0: -26.5, x1: 26.5, z0: -30, z1: QUAY_Z + 3 };
// While the player searches, the camera frames no less of the chart than this, in world units across and deep.
const FOCUS_MIN = [26, 18] as const;

// An island and the anchorages around it.
const islandReach = (isl: Island) => shoreOf(isl) + 1.5;
export const islandBox = (isl: Island): Box => {
  const r = islandReach(isl);
  return { x0: isl.x - r, x1: isl.x + r, z0: isl.z - r, z1: isl.z + r };
};

/**
 * What the camera frames for a state laid out as `target`, with the tokens where they are now. While the player's own
 * search is on show: the player's ship where it is and where it goes, and the island it waits at, or the moorings
 * outside the port for any island; once the search has found its battle, that battle's anchorage and the ships of its
 * party, so the partner is seen to sail in. Otherwise the whole chart, grown to take in every place in use, so it zooms
 * out when battles spread past its usual frame.
 */
export function framing(
  st: Partial<ChartState>,
  target: Layout,
  tokens: ReadonlyMap<string, Token>,
  islands: ReadonlyMap<string, Island>,
): Box {
  const b = { x0: Infinity, x1: -Infinity, z0: Infinity, z1: -Infinity };
  const grow = (x: number, z: number, m: number) => {
    b.x0 = Math.min(b.x0, x - m);
    b.x1 = Math.max(b.x1, x + m);
    b.z0 = Math.min(b.z0, z - m);
    b.z1 = Math.max(b.z1, z + m);
  };
  if (st.search) {
    // A ship with room for its name above it.
    // Where a ship is bound: the motion's place for it, which for a ship kept in place through a muster is not the
    // layout's.
    const boundFor = (key: string) => {
      const tok = tokens.get(key);
      return tok && !tok.leaving ? tok.to : null;
    };
    const take = (key: string) => {
      const to = boundFor(key);
      if (to) grow(to.x, to.z, 4);
      const tok = tokens.get(key);
      if (tok) grow(tok.x, tok.z, 4);
    };
    const mine = boundFor(st.me ?? '');
    const found = mine?.battle ? target.battles.get(mine.battle) : null;
    if (found) {
      grow(found.slot.pole.x, found.slot.pole.z, 3);
      for (const m of found.b.party ?? []) if (m.ship) take(m.ship);
      take(st.me!);
    } else {
      take(st.me!);
      const ship = (st.ships ?? []).find((s) => s.id === st.me);
      const isl = islands.get((ship?.state === 'searching' ? ship.island : st.search.island) ?? '');
      if (isl) {
        grow(isl.x, isl.z, islandReach(isl));
      } else grow(MOUTH_OUT.x, MOUTH_OUT.z - 3, 4);
    }
    if (Number.isFinite(b.x0)) {
      // Never closer than a part of the chart this size, so the sea around the ships stays in view.
      const mx = (b.x0 + b.x1) / 2,
        mz = (b.z0 + b.z1) / 2;
      const w = Math.max(b.x1 - b.x0, FOCUS_MIN[0]) / 2,
        d = Math.max(b.z1 - b.z0, FOCUS_MIN[1]) / 2;
      return { x0: mx - w, x1: mx + w, z0: mz - d, z1: mz + d };
    }
  }
  Object.assign(b, FRAME);
  for (const to of target.tokens.values()) grow(to.x, to.z, 2.2);
  for (const { slot } of target.battles.values()) grow(slot.pole.x, slot.pole.z, 2.4);
  return b;
}

/** Puts the camera at `view`, looking down at `pitch` radians onto the sea. */
export function placeCamera(
  camera: THREE.PerspectiveCamera,
  view: View,
  pitch: number,
  look: THREE.Vector3,
): void {
  look.set(view.x, 0, view.z);
  camera.position.set(view.x, view.dist * Math.sin(pitch), view.z + view.dist * Math.cos(pitch));
  camera.lookAt(look);
  camera.updateMatrixWorld();
}

const ndc = new THREE.Vector3();

/**
 * The view that frames `bounds` in the free part of a canvas `w` by `h` pixels that `inset` leaves, with the camera's
 * projection already offset to it. Pulls back until every corner fits the free area, and slides along the ground until
 * the box is in its middle. Moves the camera while it works.
 */
export function fitView(
  camera: THREE.PerspectiveCamera,
  bounds: Box,
  inset: Inset,
  w: number,
  h: number,
  pitch: number,
  look: THREE.Vector3,
): View {
  const freeX = Math.max(0.2, (w - inset.left - inset.right) / w),
    freeY = Math.max(0.2, (h - inset.top - inset.bottom) / h);
  // The view offset puts the look point at the free area's middle, which in the canvas's terms is at (cx, cy).
  const cx = (inset.left - inset.right) / w,
    cy = (inset.bottom - inset.top) / h;
  const view = { x: (bounds.x0 + bounds.x1) / 2, z: (bounds.z0 + bounds.z1) / 2, dist: 90 };
  for (let k = 0; k < 8; k++) {
    placeCamera(camera, view, pitch, look);
    let lo = Infinity,
      hi = -Infinity,
      wide = 0;
    for (const x of [bounds.x0, bounds.x1])
      for (const z of [bounds.z0, bounds.z1]) {
        ndc.set(x, 0, z).project(camera);
        lo = Math.min(lo, ndc.y - cy);
        hi = Math.max(hi, ndc.y - cy);
        wide = Math.max(wide, Math.abs(ndc.x - cx));
      }
    const perNdc =
      (view.dist * Math.tan(THREE.MathUtils.degToRad(camera.fov / 2))) / Math.sin(pitch);
    view.z -= ((hi + lo) / 2) * perNdc * 0.9;
    view.dist *= Math.max(wide / (0.98 * freeX), (hi - lo) / (1.96 * freeY));
  }
  return view;
}
