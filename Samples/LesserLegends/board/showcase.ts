// The hero showcase on the home screen: one hero's standee on its plastic base, turning slowly on a clear
// background, drawn the same way as the pieces on the board, with the page's one renderer.
import * as THREE from 'three';
import {
  CLIP_Y,
  STANDEE,
  baseGeo,
  buildStandee,
  loadStandee,
  plasticMaterial,
  shadowPoolGeo,
  shadowPoolMat,
} from './standee.ts';
import { INK_RGB } from './style.ts';
import { REST_MS, getStage } from './stage.ts';
import type { Showcase } from './stage.ts';
import { isKnown } from './protocol.ts';

// Ink outline for the base: the base drawn again, slightly larger and inside out.
const inkMaterial = new THREE.ShaderMaterial({
  side: THREE.BackSide,
  vertexShader: 'void main(){ gl_Position=projectionMatrix*modelViewMatrix*vec4(position,1.); }',
  fragmentShader: `void main(){ gl_FragColor=vec4(${INK_RGB},1.); }`,
});
// How far the card leans back in its clip, as on the board, and the size of a hero that is not selected.
const LEAN = -0.12;
const SMALL = 0.84;

/** The renderer settings a showcase draws with: a clear background, and no shadows. */
const SETTINGS = { toneMapping: THREE.NeutralToneMapping, clearColor: 0x000000, clearAlpha: 0 };

export interface HeroShowcaseOptions {
  /** The standee's art key, such as thessa. */
  art: string;
  /** Whether this is the hero the player plays: it sways more, and hops and spins when it becomes selected. */
  selected?: boolean;
  /** Where in its sway the piece starts, in radians, so heroes side by side do not move in step. */
  phase?: number;
  /** Draw one pose that does not move, for reduced motion and screenshots. */
  still?: boolean;
  /** Frames per second, or 0 for the display's rate. */
  fps?: number;
}

export interface HeroShowcase {
  setSelected(on: boolean): void;
  dispose(): void;
}

/**
 * Draws a hero's standee on a canvas, with the page's renderer (stage.ts): the canvas gets a 2D context, and each frame
 * is copied into it.
 */
export async function createHeroShowcase(
  canvas: HTMLCanvasElement,
  opts: HeroShowcaseOptions,
): Promise<HeroShowcase> {
  const known = isKnown(Object.keys(STANDEE), opts.art, 'standee art', 'shown as guard');
  const d = await loadStandee(known ? opts.art : 'guard');
  const stage = getStage();
  const ctx = canvas.getContext('2d')!;
  const scene = new THREE.Scene();
  const camera = new THREE.PerspectiveCamera(26, 1, 0.5, 100);

  // The piece: a base in the hero's color with a gold ring, the clip, and the card with its cardboard layers.
  const baseMat = plasticMaterial(d.rim, true);
  const { mesh: piece, hinge, card: cardMesh, edge } = buildStandee(d, baseMat);
  const card = cardMesh.material;
  card.uniforms.uBand.value.set(d.rim);
  hinge.rotation.x = LEAN;
  const baseInk = new THREE.Mesh(baseGeo, inkMaterial);
  baseInk.scale.set(1.035, 1.12, 1.035);
  baseInk.position.y = -0.012;
  piece.add(baseInk);
  const pool = new THREE.Mesh(shadowPoolGeo, shadowPoolMat);
  pool.position.y = 0.01;
  scene.add(piece, pool);

  // Frame the piece so its base stands at the bottom of the canvas and the card's top is near the top. The
  // card can turn, so its width counts on both axes.
  const height = CLIP_Y + d.h;
  const reach = Math.max(d.w / 2, 0.84);
  const corners: THREE.Vector3[] = [];
  for (const x of [-reach, reach])
    for (const z of [-reach, reach]) {
      corners.push(new THREE.Vector3(x, 0, z));
      corners.push(new THREE.Vector3(x, CLIP_Y + Math.cos(LEAN) * d.h, z + Math.sin(LEAN) * d.h));
    }
  const ndc = new THREE.Vector3();
  // Whether the next frame must be drawn whatever the time and the frame rate: after a resize, which clears the canvas,
  // after a lost context comes back, and for a still pose after a change.
  let dirty = true;
  function resize() {
    const w = canvas.clientWidth || 1,
      h = canvas.clientHeight || 1,
      r = Math.min(devicePixelRatio, 2);
    canvas.width = Math.max(1, Math.floor(w * r));
    canvas.height = Math.max(1, Math.floor(h * r));
    camera.aspect = w / h;
    camera.zoom = 1;
    camera.clearViewOffset();
    camera.position.set(0, height * 0.75, height * 4);
    camera.lookAt(0, height * 0.45, 0);
    camera.updateMatrixWorld();
    camera.updateProjectionMatrix();
    let lowY = Infinity,
      highY = -Infinity,
      wideX = 0;
    for (const c of corners) {
      ndc.copy(c).project(camera);
      lowY = Math.min(lowY, ndc.y);
      highY = Math.max(highY, ndc.y);
      wideX = Math.max(wideX, Math.abs(ndc.x));
    }
    // Zoom until the piece fills the height (or the width), then shift the view so the base is at the bottom.
    const zoom = Math.min(1.84 / (highY - lowY), 0.96 / wideX);
    camera.zoom = zoom;
    const shift = -0.94 - lowY * zoom;
    camera.setViewOffset(w, h, 0, (shift * h) / 2, w, h);
    camera.updateProjectionMatrix();
    dirty = true;
  }
  let selected = !!opts.selected;
  // The piece's size: full for the selected hero, smaller for the other. It changes smoothly inside the canvas, so
  // the page's layout never changes with the selection.
  let size = selected ? 1 : SMALL;
  // Seconds since the hero was last selected: it hops and spins once.
  let since = selected ? 0 : 9;
  const phase = opts.phase ?? 0;
  let last = 0,
    shown = 0,
    drawn = 0;
  // Poses the piece for time t and draws it.
  function draw(t: number) {
    // The selected hero sways a long way, to show the card's cardboard edge; the other barely moves.
    const sway = Math.sin(t * 0.55 + phase) * (selected ? 0.6 : 0.18);
    const spin = since < 0.9 ? Math.PI * 2 * (1 - (1 - since / 0.9) ** 3) : 0;
    const hop = since < 0.45 ? Math.sin((since / 0.45) * Math.PI) * 0.45 : 0;
    piece.scale.setScalar(size);
    piece.rotation.set(0, sway + spin, 0);
    piece.position.y = hop;
    pool.scale.setScalar(1.25 * (1 - hop * 0.4));
    // Laminated card: a shine sweeps across it every few seconds.
    card.uniforms.uShine.value = (((t + phase) / 5) % 1) * 5 - 0.3;
    stage.drawCut(scene, camera, canvas, ctx, SETTINGS);
  }
  const view: Showcase = {
    // Whether this frame draws the piece. A hero that moves is drawn every frame. One at rest is drawn only in a frame
    // the stage allows for it (restFrame), so the page draws no more frames than its main view does, and the hero that
    // is not selected, which barely moves, at most at the rest rate.
    due(ms, restFrame) {
      if (opts.still) {
        const go = dirty;
        dirty = false;
        return go;
      }
      if (opts.fps && !dirty && ms - shown < 1000 / opts.fps) return false;
      shown = ms;
      // A frame's step is capped, so a stall does not jump the motion, but never below the capped frame interval, so
      // motion keeps real time at a low opts.fps.
      const dt = Math.min((ms - last) / 1000 || 0.016, Math.max(0.1, opts.fps ? 1 / opts.fps : 0));
      last = ms;
      since += dt;
      size += ((selected ? 1 : SMALL) - size) * (1 - Math.exp(-dt * 8));
      const busy = dirty || since < 0.9 || Math.abs(size - (selected ? 1 : SMALL)) >= 0.001;
      if (!busy && (!restFrame || (!selected && ms - drawn < REST_MS))) return false;
      dirty = false;
      drawn = ms;
      return true;
    },
    draw(ms) {
      draw(opts.still ? 3 : ms / 1000);
    },
  };
  const observer = new ResizeObserver(resize);
  observer.observe(canvas);
  resize();
  stage.addShowcase(view);
  // A frame drawn while the context was lost copied nothing: the next one is drawn whatever the time.
  const offRestore = stage.onRestore(() => (dirty = true));

  return {
    setSelected(on: boolean) {
      if (on && !selected) since = opts.still ? 9 : 0;
      selected = on;
      if (opts.still) size = on ? 1 : SMALL;
      dirty = true;
    },
    dispose() {
      stage.removeShowcase(view);
      offRestore();
      observer.disconnect();
      card.dispose();
      edge.dispose();
      baseMat.dispose();
    },
  };
}
