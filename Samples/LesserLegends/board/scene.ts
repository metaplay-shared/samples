// The 3D board for Lesser Legends: a sculpted island diorama with ink outlines and halftone light. The entry of the board
// bundle, board.js. createBoard() builds the scene from the map it is given and then draws whatever getState() returns
// each frame (the map, figures, highlights and effects use the shapes in types.ts; positions are axial hex coordinates).
// What every battle shares is the kit (board-kit.ts); the pieces and effects (board-pieces.ts), the input
// (board-input.ts) and the camera's framing (board-framing.ts) each have a module of their own.
import * as THREE from 'three';
import { OrbitControls } from 'three/addons/controls/OrbitControls.js';
import { keyVelocity } from './camera.ts';
import type { ZoomRange } from './camera.ts';
import { key, neighborsOf, planeX, planeZ } from './hex.ts';
import { hash2 as hash, shared } from './paint.ts';
import { getStage } from './stage.ts';
import type { StageView } from './stage.ts';
import { TERRAINS, isKnown } from './protocol.ts';
import {
  DN,
  FAR,
  MAX_MARKS,
  PING_REACH,
  SETTINGS,
  SPAN,
  drawMarks,
  heroRgb,
  place,
  prepareBoard,
} from './board-kit.ts';
import type { Mark, PlaceOptions, Placed } from './board-kit.ts';
import { Pieces, markOf } from './board-pieces.ts';
import type { BoardPing, Cell, PoseFrame } from './board-pieces.ts';
import { BoardInput } from './board-input.ts';
import {
  ISLAND_REACH,
  VIEW,
  fitZoomRange,
  frameView,
  framedPoints,
  islandEdges,
  orbitGlide,
  keepOverIsland,
  lockPitch as lockPitchOf,
} from './board-framing.ts';
import type { CloseUp, IslandBound } from './board-framing.ts';
import type { BoardState, Hex, TerrainCell } from './types.ts';
import type { Inset } from './marker.ts';

// The board bundle also carries the home screen's hero showcase and sea chart, so all load the standees from one module,
// and all draw with the page's one renderer.
export { createHeroShowcase } from './showcase.ts';
export type { HeroShowcase, HeroShowcaseOptions } from './showcase.ts';
export { createSeaChart } from './chart.ts';
export type * from './chart-types.ts';
export { getStage, pageRenderConfig, webglRenderer } from './stage.ts';
export type { Stage } from './stage.ts';
export type { RenderConfig } from './render-config.ts';
export type { ChartTier, ShipState } from './protocol.ts';
export type { BoardState } from './types.ts';
export type { Inset } from './marker.ts';
export type { BoardPing } from './board-pieces.ts';
export { prepareBoard };

export interface BoardOptions {
  /** The map to draw. */
  terrain: TerrainCell[];
  getState?: () => BoardState;
  onHover?: (hex: Hex | null, ev: PointerEvent | null) => void;
  /**
   * A hex was clicked. `figure` is the hex of the figure whose standee is under the pointer, or null: the standee stands
   * over hexes behind its own, so a click that means the figure may land on another hex.
   */
  onClick?: (hex: Hex, ev: PointerEvent, figure: Hex | null) => void;
  /** A touch or pen was held in place on a hex. Its release is not a click. */
  onHold?: (hex: Hex, ev: PointerEvent) => void;
  /** Called after each frame the board draws, to place what follows its figures, such as name tags (figureTop). */
  onDrawn?: () => void;
  /** Whether the board may take a key that drives the camera. Unset, it takes every one. */
  takesKey?: (ev: KeyboardEvent) => boolean;
  /** Whether outlines are drawn (default true). */
  ink?: boolean;
  /** Whether the light is halftone (default true). */
  tone?: boolean;
  /** Close-up: [x, z, distance, pitch in degrees (default 41.3)]. */
  at?: CloseUp;
  /** A fixed animation time, for screenshots. */
  still?: number;
  /** Slow motion factor for piece and effect motion, for reviewing animation. */
  speed?: number;
  /** Frames drawn a second at most; 0 or unset for the display's rate. */
  fps?: number;
  /** false turns off the automatic render-scale drop on slow frames. */
  adaptive?: boolean;
  /** false turns the glow pass off. */
  bloom?: boolean;
  /** The sample count, instead of the board's choice for the display. */
  msaa?: number;
  /** Screen pixels covered by interface panels on each side. */
  inset?: Partial<Inset>;
}

export interface Board {
  stats: { calls: number; triangles: number; frames: number; scale: number };
  setOptions(o: { ink?: boolean; tone?: boolean }): void;
  /** Marks a hex as hovered without a pointer, for screenshots. */
  hover(q: number, r: number): void;
  /** Client pixel position of a hex center, for automated play tests. */
  screenOf(q: number, r: number): { x: number; y: number } | null;
  /** Client pixel position over a figure's head as last drawn, for a name tag; null while it is not drawn. */
  figureTop(id: number): { x: number; y: number } | null;
  /**
   * Take new panel sizes. The board's middle moves to the middle of what they leave free, and the framing follows
   * them. The camera is framed again only until the player has moved it; after, it keeps the point it looks at and
   * its distance, and only its pitch follows the new framing.
   */
  setInset(inset: Partial<Inset>): void;
  /** The screen pixels the board is told the panels cover. */
  inset(): Inset;
  /**
   * Where the camera looks on the ground, how far that is from the island and how far it may be, and where the
   * framing of the whole board looks, for automated tests.
   */
  view(): { x: number; z: number; fromIsland: number; reach: number; homeX: number; homeZ: number };
  /**
   * Each hero's latest ping: the hex, the hero who pinged, what it says and how far through its life the ping is,
   * from 0 to 1, for the speech balloons (board-bridge.js) and browser tests. A frame with no pings allocates nothing.
   */
  pings(): readonly BoardPing[];
  dispose(): void;
}

/**
 * Builds the board in an element, with the page's renderer (stage.ts) and the board's kit (prepareBoard), and shows it
 * there until it is disposed: the page's canvas moves into the element. Only the battle's island and pieces are built
 * here; the rest is made once a page, by prepareBoard.
 */
export async function createBoard(host: HTMLElement, opts: BoardOptions): Promise<Board> {
  const K = await prepareBoard();
  const stage = getStage();
  const { renderer, canvas } = stage;
  const { scene, camera, clouds, boat, distTex, distData, hexGeo, poolMat, composer, bloom } = K;
  const { finish, wisps } = K;
  const controls = new OrbitControls(camera, canvas);
  // The share of a drag's remaining glide that each 60 Hz frame takes (three's own default).
  const DAMPING = 0.05;
  Object.assign(controls, {
    enableDamping: true,
    dampingFactor: DAMPING,
    minDistance: 14,
    maxDistance: 70,
  });
  controls.mouseButtons = {
    LEFT: THREE.MOUSE.PAN,
    MIDDLE: THREE.MOUSE.DOLLY,
    RIGHT: THREE.MOUSE.ROTATE,
  };
  // One finger pans, as the left mouse button does. Two fingers zoom and turn the board, which the input below does
  // itself: the orbit controls have no twist.
  controls.touches = { ONE: THREE.TOUCH.PAN, TWO: null };
  controls.screenSpacePanning = false;
  // The camera's pitch follows its distance (board-framing.ts). A close-up (`at`) names its own pitch and leaves it free.
  const zoomRange: ZoomRange = {
    min: controls.minDistance,
    home: controls.maxDistance,
    max: controls.maxDistance,
  };
  const at = opts.at;
  const lockPitch = () => {
    if (!at) lockPitchOf(camera, controls, zoomRange);
  };
  // The orbit controls move the camera from their own pointer handlers too, and the middle button's dolly changes its
  // distance there.
  controls.addEventListener('change', lockPitch);
  // Screen pixels covered by interface panels. The board is framed inside what is left. setInset replaces it.
  const NO_INSET = { left: 0, right: 0, top: 0, bottom: 0 };
  const inset: Inset = { ...NO_INSET, ...opts.inset };
  // ---- the island's hexes, centered on the board's origin
  // A Void hex is no hex. A terrain the board does not know is drawn as floor.
  for (const c of opts.terrain) isKnown(TERRAINS, c.type, 'terrain', 'drawn as Floor');
  const cells: Cell[] = opts.terrain
    .filter((c) => c.type !== 'Void')
    .map((c) => ({ ...c, x: planeX(c.q, c.r), z: planeZ(c.r), y: 0, blocked: false }));
  const cx = (Math.min(...cells.map((c) => c.x)) + Math.max(...cells.map((c) => c.x))) / 2;
  const cz = (Math.min(...cells.map((c) => c.z)) + Math.max(...cells.map((c) => c.z))) / 2;
  const worldOf = (h: Hex): [number, number] => [planeX(h.q, h.r) - cx, planeZ(h.r) - cz];
  for (const c of cells) {
    c.x -= cx;
    c.z -= cz;
    c.blocked = c.type === 'Rock' || c.type === 'Tree';
    c.y = c.type === 'Water' ? -0.3 : (hash(c.q, c.r) - 0.5) * 0.05 + (c.blocked ? 0.05 : 0);
  }
  const framed = framedPoints(cells);
  // How far up the screen the island's middle is from the point the camera looks at, from the framing distance
  // (fitZoomRange), as a share of half the canvas's height. The view is shifted down by it. A close-up keeps the point
  // it looks at in the middle.
  let rise = 0;
  const fitZoom = () => {
    const framedRise = fitZoomRange(zoomRange, framed, camera.fov, canvas, inset);
    rise = at ? 0 : framedRise;
  };
  const frameBoard = () => {
    fitZoom();
    frameView(camera, controls, zoomRange, at);
  };
  frameBoard();

  // ---- board
  const byKey = new Map(cells.map((c) => [key(c.q, c.r), c]));

  // The island: what this battle adds to the kit's scene, taken out again when it closes.
  const island = new THREE.Group();
  scene.add(island);
  // Outlines that follow the ink option: the kit's and the island's.
  const inked = [...K.inked];
  function placeOnIsland(name: string, list: readonly Placed[], o?: PlaceOptions) {
    const { hull } = place(K, name, list, { ...o, to: island });
    if (hull) inked.push(hull);
  }

  const tiles: Record<'tileA' | 'tileB', Placed[]> = { tileA: [], tileB: [] };
  const props: Record<'ruinA' | 'ruinB' | 'urn' | 'olive', Placed[]> = {
    ruinA: [],
    ruinB: [],
    urn: [],
    olive: [],
  };
  const tufts: Placed[] = [];
  for (const c of cells) {
    const h = hash(c.q, c.r, 1);
    const kind = c.type === 'Water' ? 2 : c.blocked ? 1 : 0;
    tiles[h < 0.5 ? 'tileA' : 'tileB'].push({
      ...c,
      s: 1.01,
      ry: (Math.floor(hash(c.q, c.r, 2) * 6) * Math.PI) / 3,
      color: [kind, hash(c.q, c.r, 8), 0],
    });
    // Miniature scale: a blocked hex holds a small group of scenery pieces, none much taller than a figure.
    const group = (name: keyof typeof props, sizes: readonly number[], spread: number) =>
      sizes.forEach((s, i) => {
        const a = h * 6.28 + (i * 6.28) / sizes.length + (hash(c.q + i, c.r, 14) - 0.5) * 0.6;
        const d = sizes.length > 1 ? spread : 0;
        props[name].push({
          ...c,
          x: c.x + Math.cos(a) * d,
          z: c.z + Math.sin(a) * d,
          s: s * (0.92 + hash(c.q, c.r + i, 15) * 0.16),
          ry: hash(c.q + i, c.r, 4) * 6.28,
        });
      });
    if (c.type === 'Tree') group('olive', [0.7, 0.54, 0.46], 0.36);
    if (c.type === 'Rock') {
      const pick = Math.floor(hash(c.q, c.r, 3) * 5);
      if (pick === 4) group('urn', [0.62, 0.5, 0.42], 0.33);
      else {
        props[pick % 2 ? 'ruinB' : 'ruinA'].push({
          ...c,
          s: 0.74,
          ry: (hash(c.q, c.r, 4) - 0.5) * 1.2,
        });
      }
    }
    // Grass in the corners of some walkable hexes, and all around blocked ones.
    for (let i = 0; i < 6; i++) {
      if (c.type === 'Water' || c.spawn || hash(c.q * 7 + i, c.r, 9) > (c.blocked ? 0.75 : 0.1))
        continue;
      const a = (i * Math.PI) / 3 + Math.PI / 6 + (hash(c.q, c.r * 5 + i, 10) - 0.5) * 0.5;
      const d = c.blocked ? 0.5 + hash(i, c.q, 12) * 0.2 : 0.64;
      tufts.push({
        x: c.x + Math.cos(a) * d,
        y: c.y,
        z: c.z + Math.sin(a) * d,
        s: 0.55 + hash(c.q + i, c.r, 11) * 0.45,
        ry: a * 5,
      });
    }
  }
  for (const k of ['tileA', 'tileB'] as const)
    placeOnIsland(k, tiles[k], { ink: false, mat: 'tile', shadow: false });
  placeOnIsland('olive', props.olive, { ink: 'tree', mat: 'tree' });
  for (const k of ['ruinA', 'ruinB', 'urn'] as const) placeOnIsland(k, props[k]);
  placeOnIsland('tuft', tufts, { ink: false, mat: 'grass', shadow: false });

  // Rocks in the surf around the island, clouds, and a boat.
  const rocks: Placed[] = [];
  for (const c of cells)
    neighborsOf(c.q, c.r).forEach((n, i) => {
      if (byKey.has(key(n.q, n.r)) || hash(c.q + i, c.r, 5) < 0.45) return;
      const dq = n.q - c.q,
        dr = n.r - c.r;
      const a = hash(c.q, c.r + i, 6);
      const x = c.x + planeX(dq, dr) * (0.62 + a * 0.2);
      const z = c.z + planeZ(dr) * (0.62 + a * 0.2);
      rocks.push({
        x: x + (a - 0.5) * 0.5,
        y: -0.92,
        z: z + (hash(i, c.q, 7) - 0.5) * 0.5,
        s: 0.55 + a * 0.6,
        ry: a * 6.28,
      });
    });
  placeOnIsland('searock', rocks, { ink: 'thin' });

  // Distance from each texel to the nearest hex, capped at FAR. Squared distances are compared, with one
  // square root per texel; a row skips the hexes that are farther than FAR from it.
  const reach = FAR + 0.86;
  for (let j = 0; j < DN; j++) {
    const z = ((j + 0.5) / DN - 0.5) * SPAN;
    const near = cells.filter((c) => Math.abs(c.z - z) < reach);
    for (let i = 0; i < DN; i++) {
      const x = ((i + 0.5) / DN - 0.5) * SPAN;
      let best = reach * reach;
      for (const c of near) {
        const dx = c.x - x,
          dz = c.z - z,
          d2 = dx * dx + dz * dz;
        if (d2 < best) best = d2;
      }
      distData[j * DN + i] = (Math.max(0, Math.sqrt(best) - 0.86) / FAR) * 255;
    }
  }
  distTex.needsUpdate = true;
  for (const c of cells.filter((c) => c.type === 'Water')) {
    const m = new THREE.Mesh(hexGeo, poolMat);
    m.scale.setScalar(0.93);
    m.position.set(c.x, -0.07, c.z);
    island.add(m);
  }
  bloom.enabled = opts.bloom !== false;
  finish.uniforms.uGlow.value = bloom.enabled ? 1 : 0;
  // Multisampling is the largest per-pixel cost. Two samples are enough for the ink lines, and
  // dense displays (4K, high pixel ratio) do without.
  // The render scale, which the frame loop lowers when frames get slow (render-scale.ts). The kit keeps it from battle to
  // battle, so a battle starts at the scale the last one found, and judges the frames afresh.
  const adaptive = opts.adaptive !== false;
  const renderScale: { readonly scale: number } = adaptive ? K.renderScale : { scale: 1 };
  if (adaptive) K.renderScale.restart();
  const samples =
    opts.msaa ??
    (host.clientHeight * Math.min(devicePixelRatio, 2) * renderScale.scale > 1500 ? 0 : 2);
  for (const target of [composer.renderTarget1, composer.renderTarget2])
    if (target.samples !== samples) {
      target.samples = samples;
      target.dispose();
    }
  shared.uHoverAt.value = -9;

  // ---- game pieces and effects, driven by the game state
  const pieces = new Pieces(K, byKey, worldOf);

  // ---- pointer and keys (board-input.ts): hover and click on hexes, a held touch, a pinch, the wheel and the keys.
  const ray = new THREE.Raycaster(),
    ground = new THREE.Plane(new THREE.Vector3(0, 1, 0), 0),
    hit = new THREE.Vector3(),
    pinchOff = new THREE.Vector3(),
    UP = new THREE.Vector3(0, 1, 0);
  let hovered: Cell | null = null;
  // Aims the ray through the pointer.
  const aim = (ev: PointerEvent) => {
    const r = canvas.getBoundingClientRect();
    ray.setFromCamera(
      new THREE.Vector2(
        ((ev.clientX - r.left) / r.width) * 2 - 1,
        1 - ((ev.clientY - r.top) / r.height) * 2,
      ),
      camera,
    );
  };
  const cellAt = (ev: PointerEvent) => {
    aim(ev);
    return (
      (ray.ray.intersectPlane(ground, hit) &&
        cells.find((c) => Math.hypot(c.x - hit.x, c.z - hit.z) < 0.86)) ||
      null
    );
  };
  // The hex of the figure whose standee is under the pointer, or null: the nearest card the ray meets in the middle
  // of its picture, leaving out the clear corners of the card.
  const cards: THREE.Object3D[] = [];
  const figureCellAt = (ev: PointerEvent) => {
    aim(ev);
    cards.length = 0;
    for (const p of pieces.byId.values()) if (p.alive && p.mesh.visible) cards.push(p.card);
    for (const h of ray.intersectObjects(cards, false))
      if (h.uv && Math.abs(h.uv.x - 0.5) < 0.35 && h.uv.y < 0.92)
        for (const p of pieces.byId.values()) if (p.card === h.object) return p.cell;
    return null;
  };
  function setHover(c: Cell | null, ev: PointerEvent | null) {
    if (c !== hovered) {
      hovered = c;
      shared.uHoverAt.value = shared.uTime.value;
    }
    opts.onHover?.(c ? { q: c.q, r: c.r } : null, ev);
  }
  // Whether the player has moved the camera: set where a drag, a pinch, the wheel or the keys move it. Until they
  // have, a resize or new panel sizes frame the board afresh (fitView).
  let viewMoved = false;
  // The distance a wheel zoom is easing the camera to, or null.
  let zoomTo: number | null = null;
  const input = new BoardInput(
    {
      press: () => (zoomTo = null),
      hover: (ev, under) => setHover(under ? cellAt(ev) : null, ev),
      click: (ev) => {
        const fig = figureCellAt(ev);
        const c = cellAt(ev) || fig;
        if (c) opts.onClick?.({ q: c.q, r: c.r }, ev, fig && { q: fig.q, r: fig.r });
      },
      hold: (ev) => {
        const c = cellAt(ev);
        if (c) opts.onHold?.({ q: c.q, r: c.r }, ev);
      },
      moved: () => (viewMoved = true),
      pinch: (zoom, turn) => {
        pinchOff.subVectors(camera.position, controls.target);
        pinchOff.setLength(
          THREE.MathUtils.clamp(
            pinchOff.length() * zoom,
            controls.minDistance,
            controls.maxDistance,
          ),
        );
        // Turning the camera one way round the board turns the board the other way on screen, with the fingers.
        if (turn) pinchOff.applyAxisAngle(UP, turn);
        camera.position.copy(controls.target).add(pinchOff);
        lockPitch();
        if (zoom !== 1 || turn) viewMoved = true;
      },
      // The frame loop eases the camera to the distance the wheel heads for.
      wheel: (zoom) => {
        viewMoved = true;
        const from = zoomTo ?? camera.position.distanceTo(controls.target);
        zoomTo = THREE.MathUtils.clamp(from * zoom, controls.minDistance, controls.maxDistance);
      },
    },
    opts.takesKey,
  );
  // The orbit controls never see the wheel.
  const onWheel = (ev: WheelEvent) => {
    ev.preventDefault();
    ev.stopImmediatePropagation();
    input.wheel(ev);
  };
  const keyOff = new THREE.Vector3();
  // Across the board in camera distances a second, and around it in radians a second.
  const KEY_RATES = { pan: 0.3, turn: 1.2 };
  // The most time one frame's key step covers, in seconds, so the camera does not jump after the page stalls. It is
  // long enough for the one frame a second the lite board draws in software.
  const KEY_STEP = 1;
  // How quickly the camera takes up the speed the keys ask for, and slows to a stop once they are let go
  // (MathUtils.damp): it has some weight, without lagging behind the keys.
  const KEY_EASE = 8;
  // The camera's speed under the keys: on the ground, and its turn.
  const keyVel = { x: 0, z: 0, turn: 0 },
    KEY_AXES = ['x', 'z', 'turn'] as const;
  // The keyboard drives the camera while its keys are held: the frame loop moves it by the time each frame takes.
  function driveByKeys(dt: number) {
    const held = input.held;
    if (!held.size && !keyVel.x && !keyVel.z && !keyVel.turn) return;
    keyOff.subVectors(camera.position, controls.target);
    const want = keyVelocity(held, keyOff, KEY_RATES);
    for (const axis of KEY_AXES) {
      keyVel[axis] = THREE.MathUtils.damp(keyVel[axis], want[axis], KEY_EASE, dt);
      // Come to rest instead of creeping on forever.
      if (!held.size && Math.abs(keyVel[axis]) < 1e-3) keyVel[axis] = 0;
      if (keyVel[axis]) viewMoved = true;
    }
    keyOff.applyAxisAngle(UP, keyVel.turn * dt);
    controls.target.x += keyVel.x * dt;
    controls.target.z += keyVel.z * dt;
    camera.position.copy(controls.target).add(keyOff);
  }
  // Every listener is taken off again by one abort, in dispose.
  const listening = new AbortController();
  const { signal } = listening;
  addEventListener('keydown', input.keyDown, { signal });
  addEventListener('keyup', input.keyUp, { signal });
  addEventListener('blur', input.blur, { signal });
  canvas.addEventListener('wheel', onWheel, { passive: false, capture: true, signal });
  canvas.addEventListener('pointermove', input.move, { signal });
  canvas.addEventListener('pointerdown', input.pointerDown, { signal });
  canvas.addEventListener('pointerleave', input.leave, { signal });
  addEventListener('pointermove', input.drag, { signal });
  addEventListener('pointerup', input.up, { signal });
  addEventListener('pointercancel', input.cancel, { signal });

  const options = { ink: opts.ink ?? true, tone: opts.tone ?? true };
  function setOptions(o: { ink?: boolean; tone?: boolean }) {
    Object.assign(options, o);
    shared.uTone.value = options.tone ? 1 : 0;
    for (const m of inked) m.visible = options.ink;
    pieces.setInk(options.ink);
  }
  setOptions({});
  // The pixels drawn are the display's pixel ratio times the render scale (above). Setting them never touches the camera.
  // resize sets the drawing's size and projection for the canvas, and refits the view to it (fitView).
  function applyRenderScale() {
    const r = Math.min(devicePixelRatio, 2) * renderScale.scale;
    stats.scale = renderScale.scale;
    renderer.setPixelRatio(r);
    composer.setPixelRatio(r);
  }
  function resize() {
    const w = canvas.clientWidth || 1,
      h = canvas.clientHeight || 1;
    // A browser zoom changes the display's pixel ratio along with the canvas size.
    applyRenderScale();
    renderer.setSize(w, h, false);
    composer.setSize(w, h);
    camera.aspect = w / h;
    shared.uRes.value = h;
    fitView();
  }
  // Fits the view to the canvas's size and the panels' insets, for a resize and for new panel sizes alike. The island
  // moves to the middle of what the panels leave free: the point the camera looks at across, and the island's height
  // up and down (rise). The camera is framed afresh only until the player has moved it (viewMoved); after, it keeps the
  // point it looks at and its distance, and its pitch follows the new framing distance (lockPitch).
  function fitView() {
    const w = canvas.clientWidth || 1,
      h = canvas.clientHeight || 1;
    fitZoom();
    camera.setViewOffset(
      w,
      h,
      (inset.right - inset.left) / 2,
      (inset.bottom - inset.top) / 2 - (rise * h) / 2,
      w,
      h,
    );
    if (viewMoved) lockPitch();
    else frameView(camera, controls, zoomRange, at);
  }
  const observer = new ResizeObserver(resize);

  const stats = { calls: 0, triangles: 0, frames: 0, scale: 1 };
  let lastMs = 0,
    shake = 0,
    shakeTick: number | undefined = 0;
  const shakeOff = new THREE.Vector3();
  const zoomOff = new THREE.Vector3();
  // The camera looks at a point over the island (keepOverIsland), from where the framing put it. A close-up (`at`) is
  // left where it is put. The bound runs once a frame, before the frame is drawn, after everything that moves the
  // camera: a drag or a finger (the controls' pan), the keys, the wheel and a pinch. Where it holds the camera back, it
  // takes away the part of the keys' glide and of the controls' own damped pan (orbitGlide) that heads out to sea.
  const bound: IslandBound = {
    edges: islandEdges(cells, byKey),
    last: { x: controls.target.x, z: controls.target.z },
    fromIsland: 0,
  };
  const glides = [keyVel, orbitGlide(controls)];
  // What the pieces are posed for, set each frame.
  const pose: PoseFrame = {
    dt: 0,
    t: 0,
    camera,
    target: controls.target,
    canvas,
    inset,
    hovered: null,
    marks: [],
  };
  // opts.fps caps the frames drawn a second, and motion keeps real time between frames. Browser tests set it, because
  // with software WebGL the page's main thread waits on every frame drawn, and the tests' calls wait with it.
  const minFrameMs = opts.fps ? 1000 / opts.fps : 0;
  const maxStep = Math.max(0.05, minFrameMs / 1000);
  // gapMs: the time since the last frame, when the board drew back to back (stage.ts); else 0.
  function frame(ms: number, gapMs: number) {
    // The time this frame takes. The scene's motion runs at opts.speed, in steps of at most maxStep. The keys move the
    // camera at real time, so they keep their pace at a low frame rate, and only a stall longer than KEY_STEP is cut.
    const elapsed = (ms - lastMs) / 1000 || 0.016,
      dt = Math.min(elapsed, maxStep) * (opts.speed ?? 1);
    // With slow frames, fewer pixels (render-scale.ts).
    if (adaptive && K.renderScale.frame(ms, gapMs)) applyRenderScale();
    lastMs = ms;
    const t = opts.still ?? ms / 1000;
    shared.uTime.value = t;
    const state = opts.getState?.() ?? {};
    const list: Mark[] = [];
    pose.dt = dt;
    pose.t = t;
    pose.hovered = hovered;
    pose.marks = list;
    pieces.update(state, pose);

    // Pings, the partner's pointer and the hover draw over the highlights, which take the room left under the cap on marks.
    const over: Mark[] = [];
    for (const p of pieces.pings)
      over.push({ c: p.c, mode: 'ping', rgb: p.rgb, age: p.age, lift: 0.03, size: PING_REACH });
    const partner = state.pointer;
    const pointer = partner && byKey.get(key(partner.q, partner.r));
    if (partner && pointer)
      over.push({ c: pointer, mode: 'partner', rgb: heroRgb(partner.who), lift: 0.004 });
    if (hovered) over.push({ c: hovered, mode: 'hover', lift: 0.012 });
    for (const h of state.highlights ?? []) {
      const c = byKey.get(key(h.q, h.r));
      if (c && list.length < MAX_MARKS - over.length) list.push({ c, mode: markOf(h) });
    }
    list.push(...over);
    drawMarks(K, list);

    pieces.play(state.fx ?? [], dt);
    if ((state.shakeTick ?? 0) !== shakeTick) {
      shakeTick = state.shakeTick;
      shake = 1;
    }

    clouds.rotation.y = t * 0.004;
    boat.position.y = -0.95 + Math.sin(t * 1.3) * 0.05;
    boat.rotation.z = Math.sin(t * 1.1) * 0.06;
    boat.rotation.x = Math.sin(t * 0.9 + 1) * 0.04;
    driveByKeys(Math.min(elapsed, KEY_STEP));
    // The controls' glide after a drag slows by a share of what is left on each update: the share a 60 Hz frame takes,
    // scaled to this frame's time, so the glide lasts as long at a frame a second as at the display's rate.
    controls.dampingFactor = 1 - Math.pow(1 - DAMPING, Math.min(elapsed, KEY_STEP) * 60);
    if (zoomTo !== null) {
      const distance = zoomOff.subVectors(camera.position, controls.target).length();
      const next = distance + (zoomTo - distance) * (1 - Math.exp(-dt * 10));
      camera.position.copy(controls.target).addScaledVector(zoomOff, next / distance);
      if (Math.abs(zoomTo - next) < 0.01) zoomTo = null;
    }
    lockPitch();
    controls.update();
    if (!at) keepOverIsland(bound, camera, controls.target, glides);
    shake = Math.max(0, shake - dt * 3.5);
    shakeOff.set(
      Math.sin(t * 90) * 0.22 * shake * shake,
      Math.cos(t * 75) * 0.16 * shake * shake,
      0,
    );
    camera.position.add(shakeOff);
    renderer.info.reset();
    composer.render();
    camera.position.sub(shakeOff);
    // Reads between frames (cellAt for a press, screenOf) see the camera without the shake it was drawn with.
    camera.updateMatrixWorld();
    stats.calls = renderer.info.render.calls;
    stats.triangles = renderer.info.render.triangles;
    stats.frames++;
    opts.onDrawn?.();
  }
  /** Client pixel position of a point on the board, or null behind the camera. */
  const toClientAt = new THREE.Vector3();
  function toClient(x: number, y: number, z: number) {
    const v = toClientAt.set(x, y, z).project(camera),
      rect = canvas.getBoundingClientRect();
    if (v.z > 1) return null;
    return {
      x: rect.left + ((v.x + 1) / 2) * rect.width,
      y: rect.top + ((1 - v.y) / 2) * rect.height,
    };
  }
  const boardView: StageView = {
    settings: SETTINGS,
    wants: (ms) => !(minFrameMs && lastMs && ms - lastMs < minFrameMs),
    draw: frame,
    enter() {
      // The observer reports the canvas's size at once, which sizes the drawing buffer and frames the board.
      observer.observe(canvas);
      resize();
    },
    leave() {
      observer.disconnect();
    },
  };
  // An element that left the page while the kit was being made, as when the battle screen closed meanwhile, does not
  // take the canvas from the view now on the page.
  if (host.isConnected) {
    stage.show(boardView, host);
    K.shownBoard = boardView;
  }

  return {
    stats,
    setOptions,
    screenOf(q, r) {
      const c = byKey.get(key(q, r));
      return c ? toClient(c.x, c.y, c.z) : null;
    },
    figureTop(id) {
      const p = pieces.byId.get(id);
      return p?.mesh.visible ? toClient(p.tagAt.x, p.tagAt.y, p.tagAt.z) : null;
    },
    setInset(next) {
      Object.assign(inset, NO_INSET, next);
      fitView();
    },
    inset: () => ({ ...inset }),
    view: () => ({
      x: controls.target.x,
      z: controls.target.z,
      fromIsland: bound.fromIsland,
      reach: ISLAND_REACH,
      homeX: VIEW[3],
      homeZ: VIEW[5],
    }),
    pings: () => pieces.listPings(),
    hover: (q, r) => setHover(byKey.get(key(q, r)) ?? null, null),
    dispose() {
      stage.hide(boardView);
      listening.abort();
      input.dispose();
      controls.dispose();
      pieces.dispose();
      scene.remove(island);
      island.traverse((o) => {
        if (o instanceof THREE.InstancedMesh) o.dispose();
      });
      // What the kit draws with is left alone when a newer board shows it.
      if (K.shownBoard !== boardView) return;
      K.shownBoard = null;
      K.marks.count = 0;
      wisps.visible = false;
      // The composer's targets are the size of the screen, and its largest memory: they are freed until the next
      // battle, which makes them again at its size.
      composer.setPixelRatio(1);
      composer.setSize(1, 1);
    },
  };
}
