// The battle's pieces and effects (scene.ts): a standee for each figure, posed each frame from the game state, and the
// one-shot effects the state lists: floating words, hit bursts, projectiles and pings.
import * as THREE from 'three';
import { key, planeX, planeZ } from './hex.ts';
import { keepInView } from './marker.ts';
import type { Inset } from './marker.ts';
import { cardLean, hash2 as hash, shared } from './paint.ts';
import { FLOAT_COLOR, HIGHLIGHT_KINDS, SIDES, isKnown, lookup, warnUnknown } from './protocol.ts';
import type { FloatCls, HighlightKind } from './protocol.ts';
import {
  CLIP_Y,
  STANDEE,
  WHITE,
  baseGeo,
  buildStandee,
  clipGeo,
  plasticMaterial,
  shadowPoolGeo,
  shadowPoolMat,
} from './standee.ts';
import type { LoadedStandee } from './standee.ts';
import { MARK_INK, MINI, PING_FADE, heroRgb } from './board-kit.ts';
import type { Kit, Mark, Rgb } from './board-kit.ts';
import type { BoardState, Figure, Fx, Hex, Highlight, TerrainCell } from './types.ts';

// An enemy that arrives with a wave drops onto its hex: from DROP_H above it, falling for DROP_S seconds.
const DROP_H = 6;
const DROP_S = 0.42;
/** How long a ping shows, in seconds. */
const PING_LIFE = 3.5;
/** How much shorter a ping's trail is than the way between the two hexes: it leaves the base and ends in the hex. */
const PING_TRAIL_TRIM = 1.3;
/**
 * How a float of a class is drawn, where it differs from a plain float: a `step` float, which names a step of a card
 * as it resolves by itself, is twice as wide, so a step's whole name keeps the size of a short word, and it stays up
 * longer and rises less, so it can be read before the step's effects.
 */
const FLOAT_STYLE: Partial<Record<FloatCls, FloatStyle>> = {
  step: { width: 1024, life: 1.5, rise: 0.4 },
};
const FLOAT_PLAIN: FloatStyle = { width: 512, life: 0.95, rise: 1.0 };
/** How much higher each row of floats over one place starts: a little more than a float's height, 0.65. */
const FLOAT_ROW = 0.75;

/** Where a float showing over a place is: the place, as `floatKey` makes it, and the row it started in. */
export interface FloatSpot {
  at: string;
  row: number;
}

/**
 * The row a new float over a place starts in: the lowest that no float still showing there took, so a hit's damage and
 * the reward for the kill do not cover each other.
 */
export function floatRow(showing: readonly (FloatSpot | undefined)[], at: Hex): number {
  const place = floatKey(at);
  const taken = new Set(showing.flatMap((spot) => (spot?.at === place ? [spot.row] : [])));
  let row = 0;
  while (taken.has(row)) row++;
  return row;
}
export const floatKey = (at: Hex) => key(at.q, at.r);
// What pings() returns while no ping shows.
const NO_PINGS: readonly BoardPing[] = Object.freeze([]);
const ARROW = {
  heal: new THREE.Color('#5fe04a'),
  attack: new THREE.Color('#ff3b30'),
  mine: new THREE.Color('#ffc83d'),
};
// Screen pixels an arrow's middle keeps from the interface panels, so the whole arrow shows.
const ARROW_MARGIN = 30;
const arrowAt = new THREE.Vector3();

/** A float's sprite width in pixels, how long it shows in seconds, and how far it rises. */
interface FloatStyle {
  width: number;
  life: number;
  rise: number;
}

/** A hex of the battle's island, where the board draws it: centered on the island, at the height of its top. */
export type Cell = TerrainCell & { x: number; y: number; z: number; blocked: boolean };

/** A ping as pings() lists it. */
export type BoardPing = Hex & { id: number; who: string; fig: number; txt: string; age: number };

/**
 * A one-shot effect playing: `t` seconds into its `life`. `step` poses it for `k`, from 0 to 1 through its life, and
 * `dispose` frees what only it uses, when it ends.
 */
interface Effect {
  t: number;
  life: number;
  obj: THREE.Object3D;
  dispose?: () => void;
  step: (e: Effect, k: number) => void;
  /** A float's place and row. */
  float?: FloatSpot;
}

/** A ping showing: its hex, the hero's color and how far through its life it is. The frame marks its hex. */
interface Ping {
  id: number;
  c: Cell;
  who: string;
  fig: number;
  txt: string;
  rgb: Rgb;
  age: number;
  effect: Effect;
  /** Set once the hero pings again: it fades out at once, and pings() no longer lists it. */
  replaced?: boolean;
}

type Built = ReturnType<typeof buildStandee>;

/** A figure's piece and the state of its motion. */
interface Piece {
  card: Built['card'];
  edge: Built['edge'];
  rim: string;
  // A figure may be drawn larger than its art's normal size (a captain, a boss).
  size: number;
  flipper: THREE.Group;
  hinge: THREE.Group;
  /** Outlines that follow the ink option. */
  inks: THREE.Mesh[];
  // Height of the card's top above the clip, in base units.
  top: number;
  // How far the figure's head is from the card's middle line, across the card, in base units.
  head: number;
  flip: number;
  arrow: THREE.Sprite;
  mesh: THREE.Group;
  pool: THREE.Mesh;
  bar: THREE.Sprite;
  barMap: THREE.CanvasTexture;
  barCtx: CanvasRenderingContext2D;
  hero: boolean;
  cell: Cell;
  x: number;
  y: number;
  z: number;
  ox: number;
  oz: number;
  hop: number;
  // How far through its drop onto the board the piece is: 0 just added and high above its hex, 1 landed.
  drop: number;
  // How hard the piece wobbles when it lands: a dropped piece lands harder than one that hops.
  landing: number;
  hit: number;
  gone: number;
  land: number;
  fade: number;
  lift: number;
  hp: number;
  phase: number;
  /** Where a name tag over the piece points to (BoardOptions.onDrawn): over the head, and over its arrow if it has one. */
  tagAt: THREE.Vector3;
  alive: boolean;
  /** Hovered, active, or a valid target: pieces standing in front of it fade out. */
  focus: boolean;
}

/** What the pieces are posed for in a frame. The scene keeps one and sets it each frame. */
export interface PoseFrame {
  /** The scene's motion this frame, in seconds, and the animation time. */
  dt: number;
  t: number;
  camera: THREE.PerspectiveCamera;
  /** The point the camera looks at. */
  target: THREE.Vector3;
  /** The canvas, whose size keeps the arrows inside the inset. */
  canvas: HTMLElement;
  inset: Inset;
  hovered: Cell | null;
  /** The frame's hex marks: a held piece adds its selection. */
  marks: Mark[];
}

/** The mark of a highlight: its kind, or a move's for a kind the board does not know. */
export const markOf = (h: Highlight): HighlightKind =>
  isKnown(HIGHLIGHT_KINDS, h.kind, 'highlight kind', 'marked as a move') ? h.kind : 'move';

/** A floating word, such as the damage over a hit, as a sprite as wide as its class's style, in its class's color. */
function textSprite(txt: string, cls: FloatCls) {
  const { width } = FLOAT_STYLE[cls] ?? FLOAT_PLAIN;
  const cv = Object.assign(document.createElement('canvas'), { width, height: 128 });
  const g = cv.getContext('2d')!;
  // Long words shrink to fit the sprite.
  let size = 76;
  g.font = `italic 900 ${size}px system-ui, sans-serif`;
  size = Math.min(size, (size * (width - 42)) / g.measureText(txt).width);
  g.font = `italic 900 ${size}px system-ui, sans-serif`;
  g.textAlign = 'center';
  g.textBaseline = 'middle';
  g.lineJoin = 'round';
  g.lineWidth = size * 0.24;
  g.strokeStyle = '#17162f';
  g.strokeText(txt, width / 2, 66);
  g.fillStyle = lookup(FLOAT_COLOR, cls, 'info', 'float cls');
  g.fillText(txt, width / 2, 66);
  const tex = new THREE.CanvasTexture(cv);
  tex.colorSpace = THREE.SRGBColorSpace;
  return new THREE.Sprite(
    new THREE.SpriteMaterial({ map: tex, depthTest: false, transparent: true }),
  );
}

/**
 * A ping's pin: the signal's hexagon in the hero's color `rgb`, its foot drawn out to a point and an exclamation mark in
 * it, inked like the board's other marks. The sprite stands on its point.
 */
function pinSprite(rgb: Rgb) {
  const cv = Object.assign(document.createElement('canvas'), { width: 128, height: 160 });
  const g = cv.getContext('2d')!;
  g.beginPath();
  for (const [x, y] of [
    [64, 8],
    [110, 34],
    [110, 86],
    [64, 152],
    [18, 86],
    [18, 34],
  ] as const)
    g.lineTo(x, y);
  g.closePath();
  g.lineJoin = 'round';
  g.lineWidth = 12;
  g.strokeStyle = '#17162f';
  g.stroke();
  g.fillStyle = `rgb(${rgb.map((v) => Math.round(v * 255)).join(',')})`;
  g.fill();
  g.fillStyle = '#fff0c9';
  g.font = '900 72px system-ui, sans-serif';
  g.textAlign = 'center';
  g.textBaseline = 'middle';
  g.fillText('!', 64, 64);
  const tex = new THREE.CanvasTexture(cv);
  tex.colorSpace = THREE.SRGBColorSpace;
  const s = new THREE.Sprite(
    new THREE.SpriteMaterial({ map: tex, depthTest: false, transparent: true }),
  );
  s.center.set(0.5, 0);
  return s;
}

/**
 * The battle's game pieces, one per figure, keyed by figure id, and the effects in play. They are added to the kit's
 * scene, and dispose() takes them out again.
 */
export class Pieces {
  /** The pieces, by figure id. */
  readonly byId = new Map<number, Piece>();
  /** The pings showing. */
  readonly pings = new Set<Ping>();
  /** Whether the pieces' outlines show. */
  private ink = true;
  private readonly effects: Effect[] = [];
  private readonly seenFx = new Set<number>();
  private readonly kit: Kit;
  private readonly byKey: ReadonlyMap<string, Cell>;
  private readonly worldOf: (h: Hex) => [number, number];

  /** `byKey` is the island's hexes by key, and `worldOf` where a hex position is on the board. */
  constructor(kit: Kit, byKey: ReadonlyMap<string, Cell>, worldOf: (h: Hex) => [number, number]) {
    this.kit = kit;
    this.byKey = byKey;
    this.worldOf = worldOf;
  }

  /** Shows or hides the pieces' outlines. */
  setInk(on: boolean): void {
    this.ink = on;
    for (const p of this.byId.values()) for (const m of p.inks) m.visible = on;
  }

  /**
   * Poses every figure of the state for the frame, adds the pieces of new figures and takes away those of figures that
   * left the state.
   */
  update(state: BoardState, f: PoseFrame): void {
    const { dt, t, camera, marks } = f;
    const { wisps } = this.kit;
    // Cards hinge back in their clips to face the camera, so the art is not foreshortened: a lot when the
    // camera is high, hardly at all when it is low. Bases stay flat on the board.
    const LEAN = cardLean(camera, f.target);
    // Figures that can be picked for an attack or a heal, by hex.
    const marked = new Map<string, HighlightKind>();
    for (const h of state.highlights ?? []) {
      const kind = markOf(h);
      if (kind !== 'move') marked.set(key(h.q, h.r), kind);
    }
    const live = new Set<number>();
    let aura: Piece | null = null;
    for (const fig of state.figs ?? []) {
      live.add(fig.id);
      const p = this.byId.get(fig.id) ?? this.add(fig);
      const c = this.byKey.get(key(fig.q, fig.r)) ?? p.cell;
      if (c !== p.cell) {
        // One hop per hex. The art faces right for heroes and left for bandits; the card flips over
        // when the piece moves the other way.
        const dx = c.x - p.cell.x;
        if (Math.abs(dx) > 0.1) p.flip = dx > 0 === p.hero ? 1 : -1;
        p.cell = c;
        p.hop = 0;
        // A piece moved while it is still dropping lands as hard as the drop.
        if (p.drop === 1) p.landing = 0.14;
      }
      const k = 1 - Math.exp(-dt * 16);
      p.x += (c.x - p.x) * k;
      p.z += (c.z - p.z) * k;
      p.y += (c.y - p.y) * k;
      const lungeX = fig.lunge ? planeX(fig.lunge.q, fig.lunge.r) : 0,
        lungeZ = fig.lunge ? planeZ(fig.lunge.r) : 0;
      p.ox += (lungeX - p.ox) * (1 - Math.exp(-dt * 30));
      p.oz += (lungeZ - p.oz) * (1 - Math.exp(-dt * 30));
      p.hop = Math.min(1, p.hop + dt / 0.2);
      p.drop = Math.min(1, p.drop + dt / DROP_S);
      p.hit = fig.hitFlash ? 1 : Math.max(0, p.hit - dt * 5);
      p.gone = fig.alive ? 0 : Math.min(1, p.gone + dt / 0.4);
      // Standees are rigid game pieces: they hop and land with a wobble, the active one is held just
      // above the board, a hit knocks one back on its base, and a defeated one falls flat.
      p.land = p.hop < 1 || p.drop < 1 ? 0 : p.land + dt;
      const wobble = Math.sin(p.land * 22) * Math.exp(-p.land * 7) * p.landing + p.hit * 0.22;
      // How high a dropping piece still is, as a share of the drop's height.
      const falling = 1 - p.drop ** 2;
      const active = fig.id === state.activeId && fig.alive;
      const mine = fig.id === state.controlledId && fig.alive;
      const held = active || mine;
      p.lift += ((held ? 1 : 0) - p.lift) * (1 - Math.exp(-dt * 10));
      p.mesh.scale.setScalar(MINI * p.size * (1 - Math.max(0, p.gone - 0.6) / 0.4));
      p.flipper.scale.x += (p.flip - p.flipper.scale.x) * (1 - Math.exp(-dt * 14));
      p.mesh.position.set(
        p.x + p.ox,
        p.y +
          p.lift * (0.1 + Math.sin(t * 2.4) * 0.03) +
          Math.sin(p.hop * Math.PI) * 0.28 +
          falling * DROP_H,
        p.z + p.oz,
      );
      // The piece turns to face the camera. The card leans back in its clip, and a defeated one falls flat.
      p.mesh.rotation.set(
        -wobble * 0.6,
        Math.atan2(camera.position.x - p.mesh.position.x, camera.position.z - p.mesh.position.z),
        wobble + p.lift * Math.sin(t * 1.7) * 0.03,
      );
      const fall = Math.min(1, p.gone / 0.6) ** 2;
      p.hinge.rotation.x = LEAN;
      p.flipper.rotation.x = (-1.45 - LEAN) * fall;
      p.mesh.visible = p.gone < 1;
      // The shadow pool stays on the ground and shrinks while the piece is in the air.
      p.pool.visible = p.mesh.visible;
      // On a water hex it lies on the water surface.
      p.pool.position.set(p.x + p.ox, Math.max(p.y, -0.07) + 0.02, p.z + p.oz);
      p.pool.scale.setScalar(
        MINI *
          p.size *
          1.3 *
          (1 - Math.sin(p.hop * Math.PI) * 0.25 - p.lift * 0.1) *
          (1 - p.gone) *
          (1 - 0.7 * falling),
      );
      const card = p.card.material.uniforms;
      card.uFlash.value = p.hit * 0.85;
      // Laminated card: a shine sweeps across it every few seconds.
      card.uShine.value = (((t + p.phase) / 5) % 1) * 5 - 0.3;
      p.bar.visible = fig.alive;
      p.alive = fig.alive;
      const mark = fig.alive ? marked.get(key(fig.q, fig.r)) : undefined;
      // The die-cut band is in the owner's color; it turns red or green and pulses on a target.
      card.uBand.value
        .set(mark === 'heal' ? '#3dff55' : mark ? '#ff2f24' : p.rim)
        .lerp(WHITE, mark ? 0.15 + Math.sin(t * 6) * 0.15 : 0);
      // The controlled hero is marked for the whole battle while it stands, so it does not fade the pieces in front of it.
      p.focus =
        fig.alive && (!!mark || active || (f.hovered?.q === fig.q && f.hovered?.r === fig.r));
      // Where the top of the leaning card is over the figure's head, for the arrow.
      const lean = p.hinge.rotation.x + p.flipper.rotation.x,
        scale = p.mesh.scale.y,
        back = Math.sin(-lean) * p.top * scale,
        yaw = p.mesh.rotation.y;
      // Across the card to the figure's head, which turns over with the card.
      const across = p.head * scale * p.flipper.scale.x;
      const topX = p.mesh.position.x - Math.sin(yaw) * back + Math.cos(yaw) * across,
        topZ = p.mesh.position.z - Math.cos(yaw) * back - Math.sin(yaw) * across,
        topY = (CLIP_Y + Math.cos(lean) * p.top) * scale;
      // A target carries a red or green arrow. The hero the player controls carries a gold one.
      p.arrow.visible = !!mark || mine;
      if (p.arrow.visible) {
        p.arrow.material.color.copy(
          mark === 'heal' ? ARROW.heal : mark ? ARROW.attack : ARROW.mine,
        );
        p.arrow.scale.setScalar(mark ? 0.5 : 0.72);
        p.arrow.position.set(
          topX,
          p.mesh.position.y + topY + 0.4 + Math.abs(Math.sin(t * 4.5)) * 0.18,
          topZ,
        );
        // A piece on the board's far edge or under a side panel would have its arrow under the interface: draw the
        // arrow where it shows, at the same depth.
        arrowAt.copy(p.arrow.position).project(camera);
        const kept = keepInView(
          arrowAt,
          f.canvas.clientWidth || 1,
          f.canvas.clientHeight || 1,
          f.inset,
          ARROW_MARGIN,
        );
        if (kept.x !== arrowAt.x || kept.y !== arrowAt.y)
          p.arrow.position.copy(arrowAt.set(kept.x, kept.y, arrowAt.z).unproject(camera));
      }
      p.tagAt.set(topX, p.mesh.position.y + topY + (p.arrow.visible ? 1.2 : 0.35), topZ);
      // The health bar sits at the foot of the piece, on its own hex, so bars never collide in a crowd.
      p.bar.position.set(
        p.mesh.position.x + Math.sin(yaw) * 0.68 * p.size,
        p.mesh.position.y + 0.08,
        p.mesh.position.z + Math.cos(yaw) * 0.68 * p.size,
      );
      if (p.hp !== fig.hp) this.drawHealth(p, (p.hp = fig.hp), fig.maxHp);
      if (held) marks.push({ c: { x: p.x, y: p.y, z: p.z }, mode: 'selected' });
      if (fig.aura && fig.alive) aura = p;
    }
    wisps.visible = aura !== null;
    if (aura) wisps.position.copy(aura.mesh.position);
    // Pieces standing in front of a piece in focus (hovered, active, or a valid target) fade out.
    for (const p of this.byId.values()) {
      let cover = false;
      if (!p.focus && p.alive)
        for (const o of this.byId.values()) {
          const dz = p.z - o.z;
          if (o.focus && dz > 0.3 && dz < 3.6 && Math.abs(p.x - o.x) < 1.1) cover = true;
        }
      p.fade += ((cover ? 1 : 0) - p.fade) * (1 - Math.exp(-dt * 10));
      p.card.material.uniforms.uFade.value = p.edge.uniforms.uFade.value = p.fade;
    }
    let slot = 0;
    for (const p of this.byId.values())
      if (p.alive && slot < 8)
        shared.uPieces.value[slot++]!.set(
          p.mesh.position.x,
          p.mesh.position.y + 0.8,
          p.mesh.position.z - 0.2,
          1,
        );
    while (slot < 8) shared.uPieces.value[slot++]!.w = 0;
    for (const [id, p] of this.byId) if (!live.has(id)) this.remove(id, p);
    wisps.children.forEach((a, i) => {
      a.rotation.y = t * (1.6 + i * 0.5) + i * 2.1;
      a.rotation.z = Math.sin(t * 1.3 + i) * 0.12;
    });
  }

  /** Plays each effect of the list once, by its id, and moves every effect in play on by `dt` seconds. */
  play(fx: readonly Fx[], dt: number): void {
    for (const f of fx)
      if (!this.seenFx.has(f.id)) {
        this.seenFx.add(f.id);
        this.spawn(f);
      }
    const { effects } = this;
    for (let i = effects.length - 1; i >= 0; i--) {
      const e = effects[i]!;
      e.t += dt;
      if (e.t >= e.life) {
        this.kit.scene.remove(e.obj);
        e.dispose?.();
        effects.splice(i, 1);
      } else e.step(e, e.t / e.life);
    }
  }

  /**
   * Each hero's latest ping: the hex, the hero who pinged, what it says and how far through its life the ping is, from 0
   * to 1. A frame with no pings allocates nothing.
   */
  listPings(): readonly BoardPing[] {
    if (!this.pings.size) return NO_PINGS;
    const out: BoardPing[] = [];
    for (const { id, c, who, fig, txt, age, replaced } of this.pings)
      if (!replaced) out.push({ id, q: c.q, r: c.r, who, fig, txt, age });
    return out;
  }

  /** Takes every piece and effect off the board. */
  dispose(): void {
    for (const [id, p] of this.byId) this.remove(id, p);
    for (const e of this.effects) {
      this.kit.scene.remove(e.obj);
      e.dispose?.();
    }
    this.effects.length = 0;
  }

  private drawHealth(p: Piece, hp: number, max: number) {
    const g = p.barCtx;
    g.clearRect(0, 0, 176, 48);
    g.fillStyle = '#17162f';
    g.beginPath();
    g.roundRect(0, 0, 176, 48, 14);
    g.fill();
    const w = (176 - 16 - (max - 1) * 4) / max;
    for (let i = 0; i < max; i++) {
      g.fillStyle = i >= hp ? '#4a3d6b' : p.hero ? '#5fe04a' : '#ff5a3c';
      g.beginPath();
      g.roundRect(8 + i * (w + 4), 9, w, 30, 5);
      g.fill();
      if (i < hp) {
        g.fillStyle = 'rgba(255,255,255,.4)';
        g.fillRect(10 + i * (w + 4), 12, w - 4, 7);
      }
    }
    p.barMap.needsUpdate = true;
  }

  private add(f: Figure): Piece {
    const { scene, INK, arrowTex, baseMats } = this.kit;
    // A figure with no picture of its own stands in as a guard, so new content cannot stop the board. The kit loaded
    // every standee (board-kit.ts, warm).
    const d = lookup(STANDEE, f.art, 'guard', 'standee art') as LoadedStandee;
    const rim = f.rim ?? d.rim;
    let baseMat = baseMats.get(rim);
    if (!baseMat) baseMats.set(rim, (baseMat = plasticMaterial(rim, true)));
    // `hinge` leans the card and its clip back to face the camera. `flipper` flips the card over and lets a
    // defeated one fall flat out of the clip.
    const { mesh, hinge, flipper, card, edge } = buildStandee(d, baseMat);
    // Outlines that follow the ink option, with the scenery's outlines.
    const baseInk = new THREE.Mesh(baseGeo, INK.piece),
      clipInk = new THREE.Mesh(clipGeo, INK.pieceThin);
    const inks = [baseInk, clipInk];
    for (const m of inks) m.visible = this.ink;
    mesh.add(baseInk);
    hinge.add(clipInk);
    const pool = new THREE.Mesh(shadowPoolGeo, shadowPoolMat);
    pool.renderOrder = 4;
    const cv = Object.assign(document.createElement('canvas'), { width: 176, height: 48 });
    const tex = new THREE.CanvasTexture(cv);
    tex.colorSpace = THREE.SRGBColorSpace;
    const bar = new THREE.Sprite(new THREE.SpriteMaterial({ map: tex, depthTest: true }));
    bar.scale.set(0.96, 0.26, 1);
    bar.renderOrder = 10;
    // Arrow that bobs above a figure while it is a valid target.
    const arrow = new THREE.Sprite(new THREE.SpriteMaterial({ map: arrowTex, depthTest: false }));
    arrow.scale.set(0.5, 0.5, 1);
    arrow.renderOrder = 11;
    arrow.visible = false;
    scene.add(mesh, pool, bar, arrow);
    const c = this.byKey.get(key(f.q, f.r))!;
    isKnown(SIDES, f.side, 'figure side', 'drawn as an enemy');
    const p: Piece = {
      card,
      edge,
      rim,
      size: f.scale ?? 1,
      flipper,
      hinge,
      inks,
      top: d.h,
      head: (d.head - 0.5) * d.w,
      flip: 1,
      arrow,
      mesh,
      pool,
      bar,
      barMap: tex,
      barCtx: cv.getContext('2d')!,
      hero: f.side === 'hero',
      cell: c,
      x: c.x,
      y: c.y,
      z: c.z,
      ox: 0,
      oz: 0,
      hop: 1,
      drop: f.drop ? 0 : 1,
      landing: f.drop ? 0.3 : 0.14,
      hit: 0,
      gone: 0,
      land: 9,
      fade: 0,
      lift: 0,
      hp: -1,
      phase: hash(c.q, c.r, 13) * 6.28,
      tagAt: new THREE.Vector3(c.x, c.y, c.z),
      alive: false,
      focus: false,
    };
    this.byId.set(f.id, p);
    return p;
  }

  // Takes a piece off the board and frees what only it uses. Shared geometry, materials and textures stay.
  private remove(id: number, p: Piece) {
    this.kit.scene.remove(p.mesh, p.pool, p.bar, p.arrow);
    p.card.material.dispose();
    p.edge.dispose();
    p.barMap.dispose();
    p.bar.material.dispose();
    p.arrow.material.dispose();
    this.byId.delete(id);
  }

  private spawn(f: Fx) {
    const { scene, INK, burstTex, ballGeo, ballMat } = this.kit;
    const type: string = f.type;
    if (f.type === 'ping') this.spawnPing(f);
    else if (f.type === 'float') {
      const [x, z] = this.worldOf(f.at),
        s = textSprite(f.txt, f.cls),
        style = FLOAT_STYLE[f.cls] ?? FLOAT_PLAIN,
        // The sprite keeps the canvas's proportions: 2.6 wide for a 512 pixel canvas.
        wide = (2.6 * style.width) / 512,
        row = floatRow(
          this.effects.map((e) => e.float),
          f.at,
        );
      s.renderOrder = 12;
      scene.add(s);
      this.effects.push({
        t: 0,
        life: style.life,
        obj: s,
        float: { at: floatKey(f.at), row },
        dispose: () => {
          s.material.map!.dispose();
          s.material.dispose();
        },
        step: (e, k) => {
          const pop = 1 + 0.5 * Math.exp(-k * 14) * Math.cos(k * 30);
          s.scale.set(wide * pop, 0.65 * pop, 1);
          s.position.set(x, 1.7 + FLOAT_ROW * row + k * style.rise, z);
          s.material.opacity = Math.min(1, (1 - k) * 3);
        },
      });
    } else if (f.type === 'slash') {
      const [x, z] = this.worldOf(f.at),
        s = new THREE.Sprite(
          new THREE.SpriteMaterial({ map: burstTex, depthTest: false, transparent: true }),
        );
      s.renderOrder = 11;
      scene.add(s);
      this.effects.push({
        t: 0,
        life: 0.32,
        obj: s,
        dispose: () => s.material.dispose(),
        step: (e, k) => {
          const r = 0.5 + 1.4 * (1 - (1 - k) ** 3);
          s.scale.set(r, r, 1);
          s.position.set(x, 0.75, z);
          s.material.rotation = k * 0.5;
          s.material.opacity = Math.min(1, (1 - k) * 2.5);
        },
      });
    } else if (f.type === 'proj') {
      const [x0, z0] = this.worldOf(f.from),
        [x1, z1] = this.worldOf(f.to);
      const ball = new THREE.Mesh(ballGeo, ballMat);
      ball.add(new THREE.Mesh(ballGeo, INK.thick));
      scene.add(ball);
      this.effects.push({
        t: 0,
        life: 0.22,
        obj: ball,
        step: (e, k) =>
          ball.position.set(
            x0 + (x1 - x0) * k,
            0.75 + Math.sin(k * Math.PI) * 0.6,
            z0 + (z1 - z0) * k,
          ),
      });
    } else warnUnknown('effect type', type, 'not drawn');
  }

  // The word is the battle screen's: a speech balloon over the hero who pinged (board-bridge.js). The board marks
  // the hex: its mark fills it, glowing, and sends out rings, a thick outline is drawn over whatever stands on it,
  // a pin in the hero's color drops over it, above the head of a figure on it, and dashes march to it from the
  // hero who pinged.
  private spawnPing(f: Extract<Fx, { type: 'ping' }>) {
    const { scene, pingInkGeo, pingBandGeo, pingRingMat, pingTrailGeo, pingTrailMat } = this.kit;
    const { byId, pings } = this;
    const c = this.byKey.get(key(f.at.q, f.at.r));
    if (!c) return;
    const rgb = heroRgb(f.who);
    // The figure on the hex, whose head the pin stands over (tagAt, set as the figure is drawn).
    let on: Piece | null = null;
    for (const p of byId.values()) if (p.cell === c) on = p;
    const pin = pinSprite(rgb);
    pin.renderOrder = 12;
    const color = new THREE.Color().setRGB(...rgb, THREE.SRGBColorSpace);
    const ink = new THREE.Mesh(pingInkGeo, pingRingMat.clone());
    ink.material.color.setRGB(...MARK_INK);
    const band = new THREE.Mesh(pingBandGeo, pingRingMat.clone());
    for (const [m, order] of [
      [ink, 7],
      [band, 8],
    ] as const) {
      m.position.set(c.x, c.y + 0.05, c.z);
      m.renderOrder = order;
    }
    const trail = new THREE.Mesh(pingTrailGeo, pingTrailMat.clone());
    trail.material.uniforms.uTime = shared.uTime;
    trail.material.uniforms.uColor.value.copy(color);
    trail.renderOrder = 6;
    const group = new THREE.Group().add(pin, ink, band, trail);
    const effect: Effect = {
      t: 0,
      life: PING_LIFE,
      obj: group,
      dispose: () => {
        pings.delete(ping);
        pin.material.map!.dispose();
        pin.material.dispose();
        ink.material.dispose();
        band.material.dispose();
        trail.material.dispose();
      },
      step: (e, k) => {
        ping.age = k;
        const fade = Math.min(1, (1 - k) / (1 - PING_FADE));
        // The pin drops in with a bounce and bobs over the hex.
        const drop = Math.max(0, 1 - k * 8);
        const pop = 1 + 0.35 * Math.exp(-k * 18) * Math.cos(k * 60);
        pin.scale.set(1.1 * pop, 1.375 * pop, 1);
        const base = on ? on.tagAt.y + 0.1 : c.y + 0.5;
        pin.position.set(c.x, base + drop * 1.2 + Math.sin(e.t * 4) * 0.08, c.z);
        pin.material.opacity = fade;
        // The outline pops out to the hex's edge and glows, pulsing, brighter than the scene.
        const size = 1 + 0.25 * Math.exp(-k * 14);
        ink.scale.setScalar(size);
        band.scale.setScalar(size);
        band.material.color.copy(color).multiplyScalar(1.8 + 1.4 * (0.5 + 0.5 * Math.sin(e.t * 7)));
        ink.material.opacity = band.material.opacity = fade;
        // The trail runs from where the hero who pinged stands now, from the edge of its base into the hex.
        const from = byId.get(ping.fig)?.mesh.position;
        const dx = from ? c.x - from.x : 0;
        const dz = from ? c.z - from.z : 0;
        const dist = Math.hypot(dx, dz);
        const len = dist - PING_TRAIL_TRIM;
        trail.visible = !!from && len > 0.3;
        if (!from || !trail.visible) return;
        const ux = dx / dist;
        const uz = dz / dist;
        const start = PING_TRAIL_TRIM * 0.55;
        trail.position.set(
          from.x + ux * (start + len / 2),
          Math.max(c.y, from.y) + 0.04,
          from.z + uz * (start + len / 2),
        );
        trail.rotation.y = -Math.atan2(dz, dx);
        trail.scale.set(len, 1, 0.2);
        trail.material.uniforms.uLen.value = len;
        trail.material.uniforms.uFade.value = fade;
      },
    };
    const ping: Ping = { id: f.id, c, who: f.who, fig: f.fig, txt: f.txt, rgb, age: 0, effect };
    // A hero's new ping replaces its last: the last one fades out at once, and pings() no longer lists it.
    for (const p of pings)
      if (p.fig === ping.fig) {
        p.replaced = true;
        p.effect.t = Math.max(p.effect.t, PING_LIFE * PING_FADE);
      }
    pings.add(ping);
    scene.add(group);
    this.effects.push(effect);
  }
}
