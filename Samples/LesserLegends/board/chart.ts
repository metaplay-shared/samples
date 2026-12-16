// The Sea Chart on the home screen: a live map of the archipelago. Every online player is a ship, and every running
// battle shows on its island. createSeaChart() draws whatever getState() returns each frame (the shapes are in
// chart-types.ts); it never changes that state. Where everything goes is a pure function of the state, ordered by id, so
// every client shows the same picture. Ships, cards, flags, rings and effects are each one instanced draw, so the
// chart stays smooth with hundreds of ships.
import * as THREE from 'three';
import { mergeGeometries } from 'three/addons/utils/BufferGeometryUtils.js';
import {
  SUN_I,
  arrowTexture,
  cardLean,
  gullWing,
  hash2,
  inkMaterial,
  paintMaterial,
  sceneUniforms,
} from './paint.ts';
import { STANDEE, loadStandees } from './standee.ts';
import type { LoadedStandee } from './standee.ts';
import { CHART_SUN, SKY, SUN_COLOR, finishMaterial, seaMaterial } from './chart-art.ts';
import { HOME_ART, MODEL_PACKS } from './asset-list.ts';
import { dataTexture, loadChartGround, loadModel, loadPack } from './assets.ts';
import { REST_MS, getStage } from './stage.ts';
import type { StageView } from './stage.ts';
import { RenderScale } from './render-scale.ts';
import { TIER, lookup, warnUnknown } from './protocol.ts';
import { BREAK_S, BattleLife, RISE_S, leavingPoseAt, poseAt } from './battle-life.ts';
import type { Pose } from './battle-life.ts';
import { hashId } from './hash.ts';
import { BOSS, ISLANDS, QUAY_Z, SEA, TAU, chartIslands, painted } from './chart-ground.ts';
import type { PropName } from './chart-ground.ts';
import { Motion, WIND_YAW, chartLayout, rocksOf, step } from './chart-layout.ts';
import type { Layout, Slot, TokenPlace } from './chart-layout.ts';
import { FRAME, fitView, framing, islandBox, placeCamera } from './chart-framing.ts';
import type { Box, View } from './chart-framing.ts';
import type { Inset } from './marker.ts';
import {
  FLUTTER,
  FX,
  cardMaterial,
  effectsMaterial,
  flagMaterial,
  gullMaterial,
  markMaterial,
} from './chart-shaders.ts';
import type {
  ChartKind,
  ChartLabel,
  ChartState,
  SeaChart,
  SeaChartOptions,
} from './chart-types.ts';

// ---- the chart's fixed geography, in world units (x east, z south toward the viewer, y up; the sea is at y 0)
// Ship tokens are drawn at this scale of their model, which is 1.7 long.
const SHIP = 1.05;
// Height of a hero's card on deck, whatever the art's own height.
const CARD_H = 1.75;
const PLAIN_SAIL = '#b9a27c';
// How tall a battle's banner pole stands.
const BANNER_H = 2.6;
// A banner standing still at its full height.
const STANDING: Pose = { up: 1, open: 1, turn: 0, hoist: 0, droop: 0 };
// Seconds the shock ring takes to run out across the water from a battle breaking out.
const RING_S = 1.1;
// A lost battle's banner: its pole leans and its cloth hangs by these angles, in radians, drained of color, in a plume
// of smoke of this color.
const LOST_LEAN = 0.3;
const LOST_HANG = 1.25;
const LOST_FLAG = '#9a94b4';
const LOST_SMOKE: [number, number, number] = [0.42, 0.38, 0.52];
const Z_AXIS = new THREE.Vector3(0, 0, 1);
// The flight in to a battle's island: how long it takes, in milliseconds, which is BattleEntry's FlyLead and CloseTime
// together (WebClient/Services/BattleEntry.cs), and how much closer than the island's own framing it ends.
const FLY_MS = 900;
const FLY_IN = 0.55;

// ---- small helpers
const clamp = THREE.MathUtils.clamp;

/**
 * Builds the sea chart, to draw with the page's renderer (stage.ts) once show() puts it in an element. Options: getState,
 * onPick(kind, id, event), onHover(kind, id, event), pickable, fps, still, ink, shadows, finish, onDemand, and at
 * ([x, z, distance, pitch in degrees] close-up, for the look test). See chart-types.ts. The chart is meant to be made once a page: hide() takes it off
 * the page, keeping everything it has built, and show() puts it back in an element as if it were new.
 */
export async function createSeaChart(opts: SeaChartOptions = {}): Promise<SeaChart> {
  const drawInk = opts.ink !== false;
  const drawShadows = opts.shadows !== false;
  const drawFinish = opts.finish !== false;
  const still = opts.still !== undefined;
  const U = sceneUniforms(0);
  const stage = getStage();
  const { renderer, canvas } = stage;
  // The shadows fall only from scenery that never moves, so they are drawn once.
  const SETTINGS = {
    toneMapping: THREE.NeutralToneMapping,
    shadows: drawShadows,
    shadowType: THREE.PCFShadowMap,
    shadowAutoUpdate: false,
  };
  const scene = new THREE.Scene();
  scene.background = new THREE.Color(0.02, 0.2, 0.55);
  const camera = new THREE.PerspectiveCamera(32, 1.6, 2, 600);
  const inset: Inset = { left: 0, right: 0, top: 0, bottom: 0 };
  // With onDemand, whether something besides the state changed what the next frame shows: the size, the inset or the hover.
  let redraw = true;
  const PITCH = THREE.MathUtils.degToRad(47);
  const look = new THREE.Vector3();

  const sun = new THREE.DirectionalLight(SUN_COLOR, SUN_I);
  sun.position.copy(CHART_SUN).multiplyScalar(80);
  sun.castShadow = drawShadows;
  sun.shadow.mapSize.set(2048, 2048);
  Object.assign(sun.shadow, { bias: -0.0004, normalBias: 0.04, radius: 3 });
  Object.assign(sun.shadow.camera, {
    left: -54,
    right: 54,
    top: 50,
    bottom: -50,
    near: 10,
    far: 200,
  });
  scene.add(sun, sun.target, new THREE.HemisphereLight(SKY.sky, SKY.ground, SKY.intensity));

  // The islands of the game config, in its order. Their places are fixed when the chart is created.
  const state0: Partial<ChartState> = opts.getState?.() ?? {};
  const islands = chartIslands((state0.islands ?? []).map((i) => i.id));
  // How far each island's shore nearest the viewer (the chart's camera looks from +z) lies from its middle: the first
  // land coming in from the sea straight towards the viewer, as a beach finds its shore. Its name plate stands on it.
  const nearShore = new Map(
    [...islands.values()].map((isl) => [isl.id, isl.shoreAt(Math.PI / 2)] as const),
  );
  const names = MODEL_PACKS['chart-models']!;
  const [G, ground, standees] = await Promise.all([
    (async (): Promise<Record<string, THREE.BufferGeometry>> =>
      Object.fromEntries(
        await Promise.all(names.map(async (n) => [n, await loadModel(n)] as const)),
      ))(),
    loadChartGround(islands),
    loadStandees(HOME_ART),
  ]);
  const HAZE = 150;
  const MAT = {
    paint: paintMaterial({ haze: HAZE, u: U }),
    tree: paintMaterial({ wind: 0.85, haze: HAZE, u: U }),
    grass: paintMaterial({ wind: 0, haze: HAZE, u: U }),
    sail: paintMaterial({ sail: true, haze: HAZE, u: U }),
    terrain: paintMaterial({ terrain: true, haze: HAZE, u: U }),
  };
  const INK = {
    thick: inkMaterial(2.6, null, false, U),
    thin: inkMaterial(2, null, false, U),
    tree: inkMaterial(2.4, 0.85, false, U),
  };
  const owned: { dispose(): void }[] = [];
  const dummy = new THREE.Object3D();
  dummy.rotation.order = 'YXZ';

  // One instanced mesh for a list of { x, y, z, s, ry } and, with ink drawn, its ink outline sharing the same instances.
  function place(
    geo: THREE.BufferGeometry | undefined,
    list:
      | readonly { x: number; y?: number; z: number; s?: number; rx?: number; ry?: number }[]
      | undefined,
    {
      ink = 'thick',
      shadow = true,
      mat = 'paint',
      to = scene,
    }: {
      ink?: keyof typeof INK | false;
      shadow?: boolean;
      mat?: keyof typeof MAT;
      to?: THREE.Object3D;
    } = {},
  ) {
    if (!geo || !list) throw new Error("A piece of the chart's scenery has no model or no places");
    if (!list.length) return null;
    const mesh = new THREE.InstancedMesh(geo, MAT[mat], list.length);
    list.forEach((p, i) => {
      dummy.position.set(p.x, p.y ?? 0, p.z);
      dummy.rotation.set(p.rx ?? 0, p.ry ?? 0, 0);
      dummy.scale.setScalar(p.s ?? 1);
      dummy.updateMatrix();
      mesh.setMatrixAt(i, dummy.matrix);
    });
    mesh.castShadow = shadow;
    mesh.receiveShadow = true;
    mesh.frustumCulled = false;
    to.add(mesh);
    if (ink && drawInk) {
      const hull = new THREE.InstancedMesh(geo, INK[ink], list.length);
      hull.instanceMatrix = mesh.instanceMatrix;
      hull.frustumCulled = false;
      to.add(hull);
    }
    return mesh;
  }

  // ---- the ground, the port's stonework and timber, and the scenery: all of it never changes (chart-ground.ts)
  for (const g of ground.terrain) {
    const mesh = new THREE.Mesh(g, MAT.terrain);
    mesh.receiveShadow = mesh.castShadow = true;
    scene.add(mesh);
    owned.push(g);
  }
  for (const { geo, hull } of ground.solids) {
    owned.push(geo, hull);
    const mesh = new THREE.Mesh(geo, MAT.paint);
    mesh.castShadow = mesh.receiveShadow = true;
    scene.add(mesh);
    if (drawInk) scene.add(new THREE.Mesh(hull, INK.thin));
  }
  const { props, staticFlags } = ground;
  place(G.oliveS, props.olive, { ink: 'tree', mat: 'tree' });
  for (const k of [
    'ruinA',
    'ruinB',
    'urn',
    'villaA',
    'villaB',
    'villaC',
    'villaD',
    'villaE',
    'villaF',
    'chapel',
    'windmill',
    'lighthouse',
    'well',
    'throne',
  ] satisfies PropName[])
    place(G[k] ?? G[`${k}S`], props[k]);
  place(G.cypress, props.cypress, { ink: 'tree', mat: 'tree' });
  place(G.tuftS, props.tuft, { ink: false, mat: 'grass', shadow: false });
  place(G.searockS, props.searock, { ink: false, shadow: false });

  // ---- sea: clear over the sand at the shores, deepening away from them, with foam at every shore. Its textures are
  // the ground's: the distance to land and the colour and depth that never change.
  const distTex = dataTexture(ground.dist, THREE.RGFormat);
  owned.push(distTex);
  const ROSE: [number, number] = [-23, -24];
  const seaBake = dataTexture(ground.bake, THREE.RGBAFormat);
  owned.push(seaBake);
  const seaMat = seaMaterial({
    u: U,
    dist: distTex,
    bake: seaBake,
    sea: SEA,
    rose: ROSE,
    haze: HAZE,
  });
  const seaGeo = new THREE.PlaneGeometry(900, 900).rotateX(-Math.PI / 2);
  owned.push(seaGeo);
  const sea = new THREE.Mesh(seaGeo, seaMat);
  sea.receiveShadow = true;
  scene.add(sea);

  // ---- ships: one hull mesh for every ship, its ink, one card mesh per hero picture, and Braggas's flagships
  // An instanced mesh of things that come and go, the frame setting how many it draws, and with ink drawn its thin ink
  // outline sharing the same instances.
  const liveInstances = (geo: THREE.BufferGeometry, mat: THREE.Material, max: number) => {
    const m = new THREE.InstancedMesh(geo, mat, max);
    m.frustumCulled = false;
    m.count = 0;
    scene.add(m);
    let ink: THREE.InstancedMesh | null = null;
    if (drawInk) {
      ink = new THREE.InstancedMesh(geo, INK.thin, max);
      ink.instanceMatrix = m.instanceMatrix;
      ink.frustumCulled = false;
      ink.count = 0;
      scene.add(ink);
    }
    return { m, ink, n: 0 };
  };
  const MAX_SHIPS = 1200;
  const { m: hulls, ink: hullInk } = liveInstances(G.skiff!, MAT.sail, MAX_SHIPS);
  hulls.setColorAt(0, new THREE.Color());
  const { m: flagships, ink: flagshipInk } = liveInstances(G.flagship!, MAT.paint, 200);
  // Hero cards: the board's die-cut standees, printed with the band in the hero's color. Their back is cardboard.
  interface Card {
    mesh: THREE.InstancedMesh<THREE.BufferGeometry, THREE.ShaderMaterial>;
    d: LoadedStandee;
    n: number;
    scale: number;
  }
  const cards = new Map<string, Card>();
  for (const [i, art] of HOME_ART.entries()) {
    const d = standees[i]!;
    const mat = cardMaterial(d.map, U);
    const mesh = new THREE.InstancedMesh(d.geo, mat, MAX_SHIPS);
    mesh.setColorAt(0, new THREE.Color());
    mesh.frustumCulled = false;
    mesh.count = 0;
    scene.add(mesh);
    cards.set(art, { mesh, d, n: 0, scale: CARD_H / d.h });
  }
  // A hero the chart has no card for sails with Thessa's.
  const cardOf = (hero: string): Card => {
    const card = cards.get(hero);
    if (card) return card;
    warnUnknown('chart hero', hero, 'drawn as thessa');
    return cards.get('thessa')!;
  };

  // ---- flags: battle banners on the beach, a flag at the masthead of each ship in a battle (at half mast when that
  // hero is down), the pennant a ship has earned, and the standards on the court. One mesh; the cloth waves in the
  // vertex shader. aFlag: color and shape (0 banner, 1 pennant, 2 flag; FLUTTER more is a banner that whips in the
  // wind, as a running battle's does).
  const MAX_FLAGS = 3000;
  const flagGeo = new THREE.PlaneGeometry(1, 1, 10, 2).translate(0.5, 0, 0);
  const aFlag = new THREE.InstancedBufferAttribute(new Float32Array(MAX_FLAGS * 4), 4);
  flagGeo.setAttribute('aFlag', aFlag);
  const flags = new THREE.InstancedMesh(flagGeo, flagMaterial(U), MAX_FLAGS);
  flags.frustumCulled = false;
  flags.count = 0;
  scene.add(flags);
  // Poles for the banners: on the beach, or on a float for a battle anchored offshore.
  const poleParts = () => [
    painted(new THREE.CylinderGeometry(0.045, 0.06, 1, 6).translate(0, 0.5, 0), '#6b4a30'),
    painted(new THREE.SphereGeometry(0.1, 8, 6).translate(0, 1.04, 0), '#ffc83d', { rough: 0.3 }),
  ];
  const poleGeo = mergeGeometries(poleParts());
  const floatGeo = mergeGeometries([
    ...poleParts(),
    painted(new THREE.CylinderGeometry(0.34, 0.4, 0.16, 10).translate(0, 0.02, 0), '#e75b3a'),
    painted(new THREE.CylinderGeometry(0.36, 0.36, 0.05, 10).translate(0, 0.12, 0), '#fff0c9'),
  ]);
  owned.push(poleGeo, floatGeo, flagGeo);
  const MAX_POLES = 600;
  const beachPoles = liveInstances(poleGeo, MAT.paint, MAX_POLES),
    floatPoles = liveInstances(floatGeo, MAT.paint, MAX_POLES);
  // The lanterns of ships waiting for a partner.
  const lanternGeo = painted(new THREE.SphereGeometry(0.12, 10, 8), '#ffd36b', {
    glow: 1,
    rough: 0.3,
  });
  owned.push(lanternGeo);
  const lanterns = new THREE.InstancedMesh(lanternGeo, MAT.paint, MAX_SHIPS);
  lanterns.frustumCulled = false;
  lanterns.count = 0;
  scene.add(lanterns);

  // ---- marks on the water: a wake and a soft shadow under every ship, the gold ring of the player's own ship, the
  // countdown ring of a ship waiting for a partner, the hover ring, and the shock rings of a battle breaking out. One
  // mesh. aMark: color, mode; aArg: mode values.
  const MAX_MARKS = 3000;
  const markGeo = new THREE.PlaneGeometry(2, 2).rotateX(-Math.PI / 2);
  const aMark = new THREE.InstancedBufferAttribute(new Float32Array(MAX_MARKS * 4), 4);
  const aArg = new THREE.InstancedBufferAttribute(new Float32Array(MAX_MARKS * 4), 4);
  markGeo.setAttribute('aMark', aMark);
  markGeo.setAttribute('aArg', aArg);
  owned.push(markGeo);
  const marks = new THREE.InstancedMesh(markGeo, markMaterial(U), MAX_MARKS);
  marks.frustumCulled = false;
  marks.count = 0;
  marks.renderOrder = 2;
  scene.add(marks);

  // ---- effects: smoke when a battle's party takes down an enemy, the impact of a battle breaking out, a star burst in
  // the tier's color and confetti when a battle is won, a dark cloud of smoke when one is lost, the glow around lanterns,
  // a ring of dust where a battle's banner springs up or sinks, and the comic clashes that pop beside a running battle's
  // banner. Billboards in one mesh. aP: position and size, a negative size being a share of the view's height, so a
  // battle's beats read at any zoom; aQ: birth, life, kind, seed; aC: color. A clash loops on its own: its aQ holds its
  // phase and period instead of a birth and a life (battle-life.ts), so a running battle costs the frame one instance
  // and no timers.
  const MAX_FX = 2048;
  const fxGeo = new THREE.PlaneGeometry(2, 2);
  const aP = new THREE.InstancedBufferAttribute(new Float32Array(MAX_FX * 4), 4);
  const aQ = new THREE.InstancedBufferAttribute(new Float32Array(MAX_FX * 4), 4);
  const aC = new THREE.InstancedBufferAttribute(new Float32Array(MAX_FX * 3), 3);
  fxGeo.setAttribute('aP', aP);
  fxGeo.setAttribute('aQ', aQ);
  fxGeo.setAttribute('aC', aC);
  owned.push(fxGeo);
  const effects = new THREE.InstancedMesh(fxGeo, effectsMaterial(U), MAX_FX);
  effects.frustumCulled = false;
  effects.count = 0;
  effects.renderOrder = 8;
  scene.add(effects);
  // The effects playing: a billboard each, born at a time for a life, both in seconds.
  interface Effect {
    x: number;
    y: number;
    z: number;
    s: number;
    born: number;
    life: number;
    kind: number;
    c: readonly [number, number, number];
  }
  const live: Effect[] = [];

  // The arrow over the player's own ship.
  const arrowTex = arrowTexture('#ffc83d');
  owned.push(arrowTex);
  const arrow = new THREE.Sprite(new THREE.SpriteMaterial({ map: arrowTex, depthTest: false }));
  arrow.scale.set(1.3, 1.3, 1);
  arrow.renderOrder = 11;
  arrow.visible = false;
  scene.add(arrow);

  // Gulls circling the port and the islands, animated in the vertex shader.
  {
    const wing = gullWing();
    const g = new THREE.InstancedBufferGeometry();
    g.copy(wing as THREE.InstancedBufferGeometry);
    const n = 9,
      seed = new Float32Array(n * 4),
      home: [number, number][] = [
        [0, QUAY_Z - 3],
        ...Object.values(ISLANDS).map((d): [number, number] => [d.x, d.z]),
        [12, QUAY_Z - 1],
        [-12, QUAY_Z - 1],
        [-20, -14],
        [18, -16],
        [0, -4],
      ];
    for (let i = 0; i < n; i++)
      seed.set([home[i]![0], home[i]![1], hash2(i, 1, 3), hash2(i, 2, 3)], i * 4);
    g.setAttribute('aSeed', new THREE.InstancedBufferAttribute(seed, 4));
    g.instanceCount = n;
    owned.push(g, wing);
    const m = new THREE.Mesh(g, gullMaterial(U));
    m.frustumCulled = false;
    scene.add(m);
  }

  // ---- the finish over the picture, drawn last
  let finish: THREE.Mesh<THREE.PlaneGeometry, ReturnType<typeof finishMaterial>> | null = null;
  if (drawFinish) {
    const geo = new THREE.PlaneGeometry(2, 2);
    owned.push(geo);
    finish = new THREE.Mesh(geo, finishMaterial());
    finish.material.uniforms.uClouds.value = opts.at ? 0 : 1;
    finish.frustumCulled = false;
    finish.renderOrder = 1e9;
    scene.add(finish);
  }

  // ---- framing: the whole chart in the part of the canvas that the interface leaves free. The chart grows to take in
  // anchorages in use outside it, and the camera glides to the new framing.
  let bounds: Box = { ...FRAME };
  const view: View = { x: 0, z: 0, dist: 90 },
    want: View = { x: 0, z: 0, dist: 90 };
  const placeView = () => {
    if (!opts.at) placeCamera(camera, view, PITCH, look);
  };
  function frameView(snap: boolean) {
    const w = canvas.clientWidth || 1600,
      h = canvas.clientHeight || 1000;
    camera.aspect = w / h;
    camera.setViewOffset(
      w,
      h,
      (inset.right - inset.left) / 2,
      (inset.bottom - inset.top) / 2,
      w,
      h,
    );
    camera.updateProjectionMatrix();
    if (opts.at) {
      const pitch = THREE.MathUtils.degToRad(opts.at[3] ?? 54);
      look.set(opts.at[0], 0.6, opts.at[1]);
      camera.position.set(
        opts.at[0],
        0.6 + opts.at[2] * Math.sin(pitch),
        opts.at[1] + opts.at[2] * Math.cos(pitch),
      );
      camera.lookAt(look);
      camera.updateMatrixWorld();
      return;
    }
    Object.assign(want, fitView(camera, bounds, inset, w, h, PITCH, look));
    if (snap) Object.assign(view, want);
    placeView();
  }
  // The view that frames `box`, worked out without moving the camera or changing what it frames now.
  function viewOf(box: Box): View {
    const keep = { bounds, want: { ...want } };
    bounds = box;
    frameView(false);
    const out = { ...want };
    bounds = keep.bounds;
    Object.assign(want, keep.want);
    return out;
  }
  // The flight in to a battle's island, while the state names one, and the island a chart just shown pulls back
  // out from, until its first state has been read.
  let flight: { island: string; from: View; to: View; start: number } | null = null;
  let pullBack = false;
  let pulledBack = false;
  // The pixels drawn are the display's pixel ratio, at most 1.5, times the render scale, which the frame loop lowers when
  // frames get slow (render-scale.ts). Each showing of the chart judges its frames afresh.
  const adaptive = opts.adaptive !== false && !still;
  const renderScale = new RenderScale();
  function applyRenderScale() {
    renderer.setPixelRatio(Math.min(devicePixelRatio, 1.5) * renderScale.scale);
    stats.scale = renderScale.scale;
  }
  function resize() {
    redraw = true;
    const w = canvas.clientWidth || 1,
      h = canvas.clientHeight || 1;
    applyRenderScale();
    renderer.setSize(w, h, false);
    if (finish) finish.material.uniforms.uAspect.value = w / h;
    U.uRes.value = h;
    // A view pulled back over a battle's island eases out from there, even when the canvas is first sized after it.
    frameView(!pulledBack);
  }
  // The canvas's size is followed while the chart is shown.
  const observer = new ResizeObserver(resize);

  // ---- layout and motion (chart-layout.ts)
  const { layout } = chartLayout(islands);
  const motion = new Motion(still, rocksOf(islands));
  const tokens = motion.tokens;

  // ---- battle events: smoke when kills go up, the end of a battle (a star burst and confetti in the tier's color when
  // it is won, a dark cloud of smoke when it is lost), and the banners' life (battle-life.ts): the impact of a battle
  // breaking out, and a ring of dust where a banner springs up or sinks away.
  // What the last state showed of each battle.
  const seen = new Map<string, { kills: number; ended: boolean }>();
  // Where a banner stands: its anchorage, and the tier that colors it.
  type BannerAt = { slot: Slot; tier: string };
  const life = new BattleLife<BannerAt>(still);
  // The clashes to draw this frame: for each, its place, and its battle's period, phase and seed.
  const clashes: number[] = [];
  const dust = (pole: Slot['pole'], born: number, s: number) =>
    live.push({
      x: pole.x,
      y: pole.y + 0.35,
      z: pole.z,
      s,
      born,
      life: 0.8,
      kind: FX.dust,
      c: [0.93, 0.8, 0.6],
    });
  // quiet: the state the chart starts from, whose battles are already there.
  function events(target: Layout, t: number, quiet = false) {
    const { risen, left } = life.update(
      [...target.battles].map(([id, { b, slot }]) => ({
        id,
        ended: !!b.ended,
        won: !!b.won,
        at: { slot, tier: b.tier },
      })),
      t,
      quiet,
    );
    for (const id of risen) {
      const { pole } = target.battles.get(id)!.slot;
      dust(pole, t + 0.1, 2.4);
      live.push({
        x: pole.x,
        y: pole.y + 1.6,
        z: pole.z,
        s: -0.17,
        born: t,
        life: 1.2,
        kind: FX.impact,
        c: [1, 1, 1],
      });
    }
    for (const l of left) dust(l.at.slot.pole, t + 0.15, 1.9);
    for (const [id, { b, slot }] of target.battles) {
      const was = seen.get(id);
      seen.set(id, { kills: b.kills ?? 0, ended: !!b.ended });
      if (!was || (still && opts.fxAge === undefined)) continue;
      // A still picture can show the effects at a given age, for the look test.
      const t0 = still ? t - opts.fxAge! : t;
      const at = slot.smoke ?? { x: slot.pole.x, y: 1.4, z: slot.pole.z };
      for (let k = was.kills; k < (b.kills ?? 0) && k < was.kills + 3; k++)
        for (let i = 0; i < 3; i++)
          live.push({
            x: at.x + (hashId(id, k * 3 + i) - 0.5) * 1.2,
            y: at.y + i * 0.25,
            z: at.z + (hashId(id, k * 7 + i) - 0.5) * 1.2,
            s: 0.95 + i * 0.2,
            born: t0 + i * 0.12 + (k - was.kills) * 0.35,
            life: 3.2,
            kind: FX.smoke,
            c: [1, 1, 1],
          });
      if (b.ended && !was.ended) {
        const top = { x: slot.pole.x, y: slot.pole.y + BANNER_H + 0.5, z: slot.pole.z };
        if (b.won) {
          const c = new THREE.Color(lookup(TIER, b.tier, 'None', 'tier'));
          live.push({ ...top, s: -0.17, born: t0, life: 1.5, kind: FX.burst, c: [c.r, c.g, c.b] });
          live.push({
            ...top,
            s: -0.3,
            born: t0 + 0.1,
            life: 2.4,
            kind: FX.confetti,
            c: [c.r, c.g, c.b],
          });
        } else {
          live.push({
            ...top,
            y: top.y - 0.6,
            s: -0.12,
            born: t0,
            life: 2.2,
            kind: FX.lost,
            c: LOST_SMOKE,
          });
          for (let i = 0; i < 3; i++)
            live.push({
              x: top.x + (hashId(id, i) - 0.5) * 0.6,
              y: top.y,
              z: top.z,
              s: -0.04,
              born: t0 + 0.5 + i * 0.25,
              life: 2.4,
              kind: FX.smoke,
              c: LOST_SMOKE,
            });
        }
      }
    }
    for (const id of seen.keys()) if (!target.battles.has(id)) seen.delete(id);
  }

  // ---- pointer: hover and pick by distance on screen to each thing's anchor
  // A thing the pointer can pick: where it is on screen, in client pixels, how near the pointer must come, and its rank
  // among things that overlap.
  interface Anchor {
    kind: ChartKind;
    id: string;
    px: number;
    py: number;
    on: boolean;
    r: number;
    rank: number;
  }
  let anchors: Anchor[] = [];
  let hovered: { kind: ChartKind; id: string } | null = null;
  const screen = new THREE.Vector3();
  const toScreen = (x: number, y: number, z: number, rect: DOMRect) => {
    screen.set(x, y, z).project(camera);
    return {
      x: rect.left + ((screen.x + 1) / 2) * rect.width,
      y: rect.top + ((1 - screen.y) / 2) * rect.height,
      on: screen.z < 1 && Math.abs(screen.x) <= 1 && Math.abs(screen.y) <= 1,
    };
  };
  // Screen pixels per world unit at the chart's middle, for pick radii.
  let unitPx = 20;
  // The kinds a click picks and the pointer hovers, or null for every kind.
  const pickable = opts.pickable ? new Set(opts.pickable) : null;
  function pickAt(cx: number, cy: number): Anchor | null {
    let best: Anchor | null = null,
      bestD = Infinity;
    for (const a of anchors) {
      if (!a.on || (pickable && !pickable.has(a.kind))) continue;
      const d = Math.hypot(cx - a.px, cy - a.py) / a.r;
      // Ships come before battles, and battles before islands, wherever they overlap.
      const score = d + a.rank;
      if (d < 1 && score < bestD) {
        best = a;
        bestD = score;
      }
    }
    return best;
  }
  function setHover(a: Anchor | null, ev: PointerEvent) {
    const k = a ? `${a.kind}:${a.id}` : null;
    if (k === (hovered ? `${hovered.kind}:${hovered.id}` : null)) return;
    hovered = a ? { kind: a.kind, id: a.id } : null;
    redraw = true;
    canvas.style.cursor = a ? 'pointer' : '';
    opts.onHover?.(a?.kind ?? null, a?.id ?? null, ev);
  }
  // A pick is a click: the press and the release on the chart, less than 8 pixels apart, so a drag picks nothing. It is
  // reported on the click, which ends the gesture, so what the pick opens does not receive the click itself.
  let down: { x: number; y: number } | null = null;
  const onMove = (ev: PointerEvent) => setHover(pickAt(ev.clientX, ev.clientY), ev);
  const onDown = (ev: PointerEvent) => (down = { x: ev.clientX, y: ev.clientY });
  const onClick = (ev: PointerEvent) => {
    const from = down;
    down = null;
    if (!from || Math.abs(ev.clientX - from.x) + Math.abs(ev.clientY - from.y) > 8) return;
    const a = pickAt(ev.clientX, ev.clientY);
    if (a) opts.onPick?.(a.kind, a.id, ev);
  };
  const onLeave = (ev: PointerEvent) => setHover(null, ev);

  // ---- the frame
  const stats = { calls: 0, triangles: 0, frames: 0, ms: 0, gpuMs: 0, scale: 1 };
  const col = new THREE.Color();
  // Colors by their hex, parsed once rather than every frame.
  const colors = new Map<string, THREE.Color>();
  const setCol = (hex: string) => {
    let c = colors.get(hex);
    if (!c) colors.set(hex, (c = new THREE.Color(hex)));
    return col.copy(c);
  };
  const mat4 = new THREE.Matrix4();
  const quat = new THREE.Quaternion();
  const euler = new THREE.Euler(0, 0, 0, 'YXZ');
  const vpos = new THREE.Vector3();
  const vscl = new THREE.Vector3();
  const heroColor = (hero: string) => {
    const d = STANDEE[hero];
    return d?.chart ?? d?.rim ?? '#e75b3a';
  };
  const windQuat = new THREE.Quaternion().setFromEuler(new THREE.Euler(0, WIND_YAW, 0, 'YXZ'));
  let stillOrFirst = true;
  let lastState: Partial<ChartState> | null = null;
  let target: Layout = { tokens: new Map(), battles: new Map() };
  let lastMs = 0;
  const minFrameMs = opts.fps ? 1000 / opts.fps : 0;
  const maxStep = Math.max(0.05, minFrameMs / 1000);
  let shadowDrawn = false;
  let labelList: ChartLabel[] = [];

  // Sends the first n instances of an attribute to the GPU, not the whole of its room.
  function upload(attr: THREE.BufferAttribute | null, n: number) {
    if (!attr || !n) return;
    attr.clearUpdateRanges();
    attr.addUpdateRange(0, n * attr.itemSize);
    attr.needsUpdate = true;
  }

  // The frame rate. The fps option caps it. Without fps, the display's rate is drawn while something moves; while
  // nothing sails, no effect plays and the camera is still, only the water moves, and 30 frames a second show it.
  // onDemand goes further and skips every frame in which nothing changed, whatever the rate.
  let calm = false;

  // Whether a frame is due at this time. The stage (stage.ts) may draw one that is not, when a hero showcase drew into
  // the canvas.
  function wants(ms: number) {
    const changed = redraw || (opts.getState?.() ?? {}) !== lastState;
    if (opts.onDemand && !changed) return false;
    if (minFrameMs && lastMs && ms - lastMs < minFrameMs) return false;
    if (!minFrameMs && calm && !changed && lastMs && ms - lastMs < REST_MS) return false;
    return true;
  }

  // gapMs: the time since the last frame, when the chart drew back to back (stage.ts); else 0.
  function frame(ms: number, gapMs: number) {
    const st: Partial<ChartState> = opts.getState?.() ?? {};
    redraw = false;
    const t0 = performance.now();
    const dt = Math.min((ms - lastMs) / 1000 || 0.016, maxStep);
    // With slow frames, fewer pixels.
    if (adaptive && renderScale.frame(ms, gapMs)) applyRenderScale();
    lastMs = ms;
    const t = opts.still ?? ms / 1000;
    U.uTime.value = t;
    if (finish) finish.material.uniforms.uTime.value = t;
    if (st !== lastState) {
      lastState = st;
      target = layout(st);
      motion.sync(target);
      events(target, t);
      if (st.enter && !still) {
        // The flight in to the battle's island: from wherever the camera is, down to a close-up of the island, slowly at
        // first and faster as it goes. The cover of the battle's entrance closes as it arrives.
        const isl = islands.get(st.enter);
        if (flight?.island !== st.enter && isl) {
          const to = viewOf(islandBox(isl));
          to.dist *= FLY_IN;
          flight = { island: st.enter, from: { ...view }, to, start: ms };
          Object.assign(want, to);
        }
      } else {
        // A flight cut short, as by a battle that left before it opened, eases back to the framing.
        const cut = flight !== null;
        flight = null;
        const b = framing(st, target, tokens, islands);
        if (
          cut ||
          b.x0 !== bounds.x0 ||
          b.x1 !== bounds.x1 ||
          b.z0 !== bounds.z0 ||
          b.z1 !== bounds.z1
        ) {
          bounds = b;
          frameView(stillOrFirst);
        }
      }
      // A chart just shown after a battle starts close over that battle's island, and eases back out from it.
      if (pullBack) {
        const isl = !still && islands.get(st.back ?? '');
        if (isl) Object.assign(view, viewOf(islandBox(isl)));
        pulledBack = !!isl;
        pullBack = false;
      }
      stillOrFirst = still;
    }
    if (flight) {
      const k = clamp((ms - flight.start) / FLY_MS, 0, 1) ** 2;
      for (const key of ['x', 'z', 'dist'] as const)
        view[key] = flight.from[key] + (flight.to[key] - flight.from[key]) * k;
    } else {
      const ease = 1 - Math.exp(-dt * 1.2);
      view.x += (want.x - view.x) * ease;
      view.z += (want.z - view.z) * ease;
      view.dist += (want.dist - view.dist) * ease;
    }
    placeView();
    const me = st.me ?? null;
    const rect = canvas.getBoundingClientRect();
    const camYawOf = (x: number, z: number) =>
      Math.atan2(camera.position.x - x, camera.position.z - z);
    const LEAN = cardLean(camera, look);
    // Where a waiting ship's label goes once it lies at its place `to`, heading as the place says and without the
    // swell: the label point below, for a ship that has arrived, which the web client's flare stands on from the start.
    const restOf = (to: TokenPlace, S: number, card: Card, cs: number) => {
      const cx = to.x - Math.cos(to.heading) * 0.3 * S,
        cz = to.z + Math.sin(to.heading) * 0.3 * S,
        cy = -0.05 + 0.34 * S;
      const yaw = camYawOf(cx, cz);
      const back = Math.sin(-LEAN) * card.d.h * cs;
      const lx = cx - Math.sin(yaw) * back,
        lz = cz - Math.cos(yaw) * back;
      const p = toScreen(lx, cy + Math.cos(LEAN) * card.d.h * cs + 0.25, lz, rect);
      return { x: p.x, y: p.y, visible: p.on };
    };
    let nh = 0,
      nm = 0,
      nf = 0,
      nl = 0;
    for (const c of cards.values()) c.n = 0;
    flagships.count = 0;
    beachPoles.n = floatPoles.n = 0;
    const halos: [number, number, number][] = [];
    // turn: how far the cloth has spun round its pole, in turns.
    const flag = (
      x: number,
      y: number,
      z: number,
      hex: string,
      shape: number,
      w: number,
      hgt: number,
      turn = 0,
      droop = 0,
    ) => {
      if (nf >= MAX_FLAGS) return;
      const q =
        turn || droop
          ? quat.setFromEuler(euler.set(0, WIND_YAW + turn * TAU, -droop * LOST_HANG))
          : windQuat;
      mat4.compose(vpos.set(x, y, z), q, vscl.set(w, hgt, 1));
      flags.setMatrixAt(nf, mat4);
      setCol(hex);
      aFlag.setXYZW(nf++, col.r, col.g, col.b, shape);
    };
    const mark = (
      x: number,
      z: number,
      sx: number,
      sz: number,
      yaw: number,
      mode: number,
      hex: string,
      arg = 0,
    ) => {
      if (nm >= MAX_MARKS) return;
      euler.set(0, yaw, 0);
      quat.setFromEuler(euler);
      mat4.compose(vpos.set(x, 0.02 + nm * 1e-6, z), quat, vscl.set(sx, 1, sz));
      marks.setMatrixAt(nm, mat4);
      setCol(hex);
      aMark.setXYZW(nm, col.r, col.g, col.b, mode);
      aArg.setXYZW(nm++, arg, 0, 0, 0);
    };
    const nextAnchors: Anchor[] = [];
    const nextLabels: ChartLabel[] = [];
    const hoveredIs = (kind: ChartKind, id: string) => hovered?.kind === kind && hovered.id === id;
    let mine: { x: number; y: number; z: number } | null = null;
    let sailing = false;
    for (const [key, tok] of tokens) {
      step(tok, dt);
      if (tok.route.length) sailing = true;
      // Every token the motion holds has had its place since its first sync.
      const to = tok.to!;
      if (tok.leaving && !tok.route.length) {
        tokens.delete(key);
        continue;
      }
      const boss = to.kind === 'boss';
      const S = boss ? 1.25 : SHIP;
      const beached = to.mode === 'beached' && !tok.route.length;
      const bob = beached ? 0 : Math.sin(t * 1.3 + tok.phase) * 0.04;
      const roll = beached ? 0.05 : Math.sin(t * 1.1 + tok.phase) * 0.05 + tok.speed * 0.05;
      const pitch = beached ? -0.06 : Math.sin(t * 0.9 + tok.phase * 2) * 0.03;
      const y = (beached ? 0.02 : -0.05) + bob;
      euler.set(roll, tok.h, pitch);
      quat.setFromEuler(euler);
      mat4.compose(vpos.set(tok.x, y, tok.z), quat, vscl.set(S, S, S));
      if (boss) {
        if (flagships.count < 200) flagships.setMatrixAt(flagships.count++, mat4);
      } else if (nh < MAX_SHIPS) {
        hulls.setMatrixAt(nh, mat4);
        hulls.setColorAt(nh++, setCol(to.kind === 'plain' ? PLAIN_SAIL : heroColor(to.hero)));
      }
      // Bow direction, and the point on deck where the hero's card stands.
      const bx = -Math.cos(tok.h),
        bz = Math.sin(tok.h);
      const deck = boss ? 0.75 : 0.3;
      const cx = tok.x + bx * deck * S,
        cz = tok.z + bz * deck * S,
        cy = y + 0.34 * S;
      const card = cardOf(to.hero);
      const cs = card.scale * (boss ? 1.25 : 1) * (to.kind === 'plain' ? 0.9 : 1);
      const yaw = camYawOf(cx, cz);
      if (card.n < MAX_SHIPS) {
        euler.set(LEAN, yaw, 0);
        quat.setFromEuler(euler);
        mat4.compose(vpos.set(cx, cy, cz), quat, vscl.set(cs, cs, cs));
        card.mesh.setMatrixAt(card.n, mat4);
        card.mesh.setColorAt(
          card.n++,
          setCol(boss ? BOSS : to.kind === 'plain' ? '#8f8270' : heroColor(to.hero)),
        );
      }
      // The top of the card, leaning back, is where the ship's name goes.
      const topY = cy + Math.cos(LEAN) * card.d.h * cs + 0.25;
      const back = Math.sin(-LEAN) * card.d.h * cs;
      const lx = cx - Math.sin(yaw) * back,
        lz = cz - Math.cos(yaw) * back;
      // Wake and shadow on the water.
      if (!beached)
        mark(tok.x, tok.z, S * 1.15, S * 1.15, tok.h + Math.PI, 0, '#ffffff', tok.speed);
      const mast = { x: tok.x + bx * -0.12 * S, y: y + 1.68 * S, z: tok.z + bz * -0.12 * S };
      if (to.battle && !boss)
        flag(
          mast.x,
          to.down ? y + 0.95 * S : mast.y - 0.05,
          mast.z,
          to.kind === 'plain' ? '#d8ccb4' : heroColor(to.hero),
          2,
          0.5,
          0.32,
        );
      if (to.pennant)
        flag(mast.x, mast.y + 0.06, mast.z, lookup(TIER, to.pennant, 'None', 'tier'), 1, 1.1, 0.24);
      if (to.mode === 'searching' && !tok.route.length) {
        // A lantern at the masthead, and a ring around the ship that drains as the wait for a partner runs out.
        if (nl < MAX_SHIPS) {
          mat4.compose(vpos.set(mast.x, mast.y + 0.12, mast.z), quat.identity(), vscl.set(1, 1, 1));
          lanterns.setMatrixAt(nl++, mat4);
        }
        halos.push([mast.x, mast.y + 0.12, mast.z]);
        const left =
          to.searchLeft == null || !to.searchWait ? 1 : clamp(to.searchLeft / to.searchWait, 0, 1);
        mark(tok.x, tok.z, 1.25, 1.25, 0, 2, left < 0.25 ? '#ff7a4a' : '#ffd36b', left);
      }
      const isShip = to.kind === 'ship' && !tok.leaving;
      if (isShip && key === me) {
        mark(tok.x, tok.z, 1.35, 1.35, 0, 1, '#ffc83d');
        mine = { x: lx, y: topY + 0.55, z: lz };
      }
      if (isShip) {
        const p = toScreen(lx, topY, lz, rect);
        nextLabels.push({
          kind: 'ship',
          id: key,
          x: p.x,
          y: p.y,
          visible: p.on,
          moving: tok.route.length > 0,
          rest: to.mode === 'searching' ? restOf(to, S, card, cs) : undefined,
        });
        const c = toScreen(tok.x, y + 0.7 * S, tok.z, rect);
        nextAnchors.push({
          kind: 'ship',
          id: key,
          px: c.x,
          py: c.y,
          on: c.on,
          r: Math.max(14, unitPx * 1.0),
          rank: 0,
        });
        if (hoveredIs('ship', key)) mark(tok.x, tok.z, 1.3, 1.3, 0, 3, '#ffffff');
      }
      if (to.battle && hoveredIs('battle', to.battle))
        mark(tok.x, tok.z, 1.3, 1.3, 0, 3, '#ffffff');
    }
    // Battle banners on their poles: the pole springing up out of the island and the cloth unfurling as the battle breaks
    // out, with a shock ring on the water, whipping in the wind while the battle runs, with a clash popping beside them
    // now and then, hoisted and spun round when the battle is won or drooping when it is lost, and sinking away once it
    // has left. A banner stands in its pose (battle-life.ts). Returns the top of its pole, in a scratch object.
    const h = BANNER_H;
    clashes.length = 0;
    const top = { x: 0, y: 0 };
    const banner = (
      slot: Slot,
      tier: string,
      { up, open, turn, hoist, droop }: Pose,
      wide: boolean,
      running: boolean,
    ) => {
      const poles = slot.beach ? beachPoles : floatPoles;
      const py =
        (slot.beach ? slot.pole.y : -0.05 + Math.sin(t * 1.2 + slot.x) * 0.04) -
        (1 - Math.min(up, 1)) * (h + 0.3);
      const tall = h * (Math.max(up, 1) + hoist);
      // A drooping pole on the beach leans back against the wind. One on a float stays upright with its float.
      const lean = slot.beach ? droop * LOST_LEAN : 0;
      if (poles.n < MAX_POLES) {
        mat4.compose(
          vpos.set(slot.pole.x, py, slot.pole.z),
          lean ? quat.setFromAxisAngle(Z_AXIS, lean) : quat.identity(),
          vscl.set(1, tall, 1),
        );
        poles.m.setMatrixAt(poles.n++, mat4);
      }
      const k = (0.35 + 0.65 * up) * (1 + hoist);
      top.x = slot.pole.x - Math.sin(lean) * tall;
      top.y = py + Math.cos(lean) * tall;
      flag(
        slot.pole.x - Math.sin(lean) * (tall - 0.08),
        py + Math.cos(lean) * (tall - 0.08),
        slot.pole.z,
        droop ? LOST_FLAG : lookup(TIER, tier, 'None', 'tier'),
        running ? FLUTTER : 0,
        (wide ? 1.35 : 1.15) * k * Math.max(open, 0.05),
        0.78 * k,
        turn,
        droop,
      );
      return top;
    };
    for (const l of life.leaving) {
      const pose = leavingPoseAt(l, t);
      if (pose.up > 0) banner(l.at.slot, l.at.tier, pose, false, false);
    }
    for (const [id, { b, slot }] of target.battles) {
      const entry = life.banners.get(id);
      const running = !b.ended && !still;
      const since = entry ? t - entry.up : Infinity;
      const { x, y } = banner(
        slot,
        b.tier,
        entry ? poseAt(entry, t) : STANDING,
        hoveredIs('battle', id),
        running,
      );
      // The second ring runs behind the first, so the mark is drawn until both have faded out.
      if (since < RING_S * 1.25)
        mark(slot.pole.x, slot.pole.z, 7, 7, 0, 4, '#fff0c9', since / RING_S);
      if (running && entry && since >= BREAK_S)
        clashes.push(
          x,
          y - 0.15,
          slot.pole.z,
          entry.beat.period,
          entry.beat.phase,
          entry.beat.seed,
        );
      const p = toScreen(x, y + 0.1, slot.pole.z, rect);
      nextLabels.push({ kind: 'battle', id, x: p.x, y: p.y, visible: p.on && since >= RISE_S });
      const c = toScreen(x + 0.5, y - 0.5, slot.pole.z, rect);
      nextAnchors.push({
        kind: 'battle',
        id,
        px: c.x,
        py: c.y,
        on: c.on,
        r: Math.max(18, unitPx * 1.3),
        rank: 0.6,
      });
    }
    for (const f of staticFlags) flag(f.x, f.y, f.z, f.color, 0, f.w, f.hgt);
    for (const s of st.islands?.length ? st.islands : [...islands.keys()].map((id) => ({ id }))) {
      const isl = islands.get(s.id);
      if (!isl) continue;
      const c = toScreen(isl.x, isl.def.H * 0.6, isl.z, rect);
      // The name plate stands on the shore nearest the viewer, clear of the battles' banners on the island, with its
      // foot just off the sand so that no water shows between the plate and the island.
      const shore = toScreen(isl.x, 0, isl.z + nearShore.get(isl.id)! + 0.3, rect);
      nextLabels.push({ kind: 'island', id: s.id, x: shore.x, y: shore.y, visible: shore.on });
      nextAnchors.push({
        kind: 'island',
        id: s.id,
        px: c.x,
        py: c.y,
        on: c.on,
        r: unitPx * isl.def.R * 0.95,
        rank: 1.2,
      });
    }
    anchors = nextAnchors;
    labelList = nextLabels;

    // Effects: the live ones, then a glow around each lantern.
    let ne = 0;
    for (let i = live.length - 1; i >= 0; i--)
      if (t > live[i]!.born + live[i]!.life) live.splice(i, 1);
    for (const e of live) {
      if (ne >= MAX_FX || t < e.born) continue;
      aP.setXYZW(ne, e.x, e.y, e.z, e.s);
      aQ.setXYZW(ne, e.born, e.life, e.kind, (e.x * 7.3) % 1);
      aC.setXYZ(ne++, ...e.c);
    }
    for (const [x, y, z] of halos) {
      if (ne >= MAX_FX) break;
      aP.setXYZW(ne, x, y, z, 0.7);
      aQ.setXYZW(ne, 0, 0, FX.glow, (x * 3.1) % 1);
      aC.setXYZ(ne++, 1, 0.72, 0.3);
    }
    for (let i = 0; i < clashes.length && ne < MAX_FX; i += 6) {
      aP.setXYZW(ne, clashes[i]!, clashes[i + 1]!, clashes[i + 2]!, 0.85);
      aQ.setXYZW(ne, clashes[i + 4]!, clashes[i + 3]!, FX.clash, clashes[i + 5]!);
      aC.setXYZ(ne++, 1, 0.78, 0.24);
    }

    // Hand the counts and changed instances to the GPU. A mesh with nothing to draw is hidden, so the renderer skips it.
    const show = (mesh: THREE.InstancedMesh | null, n: number) => {
      if (!mesh) return;
      mesh.count = n;
      mesh.visible = n > 0;
    };
    show(hulls, nh);
    show(hullInk, nh);
    show(flagships, flagships.count);
    show(flagshipInk, flagships.count);
    upload(hulls.instanceMatrix, nh);
    upload(hulls.instanceColor, nh);
    upload(flagships.instanceMatrix, flagships.count);
    for (const c of cards.values()) {
      show(c.mesh, c.n);
      upload(c.mesh.instanceMatrix, c.n);
      upload(c.mesh.instanceColor, c.n);
    }
    for (const p of [beachPoles, floatPoles]) {
      show(p.m, p.n);
      show(p.ink, p.n);
      upload(p.m.instanceMatrix, p.n);
    }
    show(flags, nf);
    for (const a of [flags.instanceMatrix, aFlag]) upload(a, nf);
    show(marks, nm);
    for (const a of [marks.instanceMatrix, aMark, aArg]) upload(a, nm);
    show(lanterns, nl);
    upload(lanterns.instanceMatrix, nl);
    show(effects, ne);
    for (const a of [aP, aQ, aC]) upload(a, ne);
    arrow.visible = !!mine;
    if (mine) arrow.position.set(mine.x, mine.y + 0.6 + Math.abs(Math.sin(t * 3)) * 0.25, mine.z);

    life.prune(t);
    calm =
      !sailing &&
      !live.length &&
      !life.busy(t) &&
      Math.abs(want.dist - view.dist) < 0.01 &&
      Math.abs(want.x - view.x) + Math.abs(want.z - view.z) < 0.01;

    renderer.info.reset();
    if (!shadowDrawn && drawShadows) {
      renderer.shadowMap.needsUpdate = true;
      shadowDrawn = true;
    }
    // With opts.gpuTimer, how long the GPU takes to draw a frame, measured on one frame in flight at a time.
    if (timer && !timer.q) {
      timer.q = gl.createQuery();
      gl.beginQuery(timer.ext.TIME_ELAPSED_EXT, timer.q);
      timer.open = true;
    }
    renderer.render(scene, camera);
    if (timer?.open) {
      gl.endQuery(timer.ext.TIME_ELAPSED_EXT);
      timer.open = false;
    } else if (timer?.q && gl.getQueryParameter(timer.q, gl.QUERY_RESULT_AVAILABLE)) {
      if (!gl.getParameter(timer.ext.GPU_DISJOINT_EXT))
        stats.gpuMs += (gl.getQueryParameter(timer.q, gl.QUERY_RESULT) / 1e6 - stats.gpuMs) * 0.1;
      gl.deleteQuery(timer.q);
      timer.q = null;
    }
    stats.calls = renderer.info.render.calls;
    stats.triangles = renderer.info.render.triangles;
    stats.frames++;
    // Once the chart is on screen, the battle's art is fetched in the background, so the first battle need not wait.
    if (stats.frames === 1)
      setTimeout(() => {
        loadPack('board-models').catch(() => {});
        loadStandees().catch(() => {});
      });
    stats.ms += (performance.now() - t0 - stats.ms) * 0.1;
    // Pixels per world unit around the middle of the chart.
    const a = toScreen(look.x, 0, look.z, rect),
      b = toScreen(look.x + 1, 0, look.z, rect);
    unitPx = Math.hypot(b.x - a.x, b.y - a.y);
  }
  // three.js draws only with WebGL 2.
  const gl = renderer.getContext() as WebGL2RenderingContext;
  const timerExt = opts.gpuTimer ? gl.getExtension('EXT_disjoint_timer_query_webgl2') : null;
  const timer: { ext: NonNullable<typeof timerExt>; q: WebGLQuery | null; open: boolean } | null =
    timerExt ? { ext: timerExt, q: null, open: false } : null;

  // Starts the chart over from the state, as a chart just made would: ships stand in their places, no effects play, and
  // the camera frames the chart at once.
  function reset() {
    motion.reset();
    seen.clear();
    life.reset();
    live.length = 0;
    lastState = null;
    hovered = null;
    anchors = [];
    labelList = [];
    bounds = { ...FRAME };
    flight = null;
    pullBack = true;
    pulledBack = false;
    stillOrFirst = true;
    calm = false;
    lastMs = 0;
    redraw = true;
    stats.frames = 0;
    target = layout(opts.getState?.() ?? {});
    motion.sync(target);
    events(target, 0, true);
  }
  reset();
  // After a lost context comes back, three.js uploads the chart's geometry and textures and compiles its programs again
  // as it draws them. Only the shadow map, drawn once, must be drawn again, and a GPU timer query went with the context.
  const offRestore = stage.onRestore(() => {
    shadowDrawn = false;
    redraw = true;
    if (timer) Object.assign(timer, { q: null, open: false });
  });
  // Every program is compiled at once, in parallel where the browser can, before the first frame waits on them.
  stage.use(SETTINGS);
  await renderer.compileAsync(scene, camera);

  const chartView: StageView = {
    settings: SETTINGS,
    wants,
    draw: frame,
    enter() {
      canvas.addEventListener('pointermove', onMove);
      canvas.addEventListener('pointerdown', onDown);
      canvas.addEventListener('click', onClick);
      canvas.addEventListener('pointerleave', onLeave);
      // The observer reports the canvas's size at once, which sizes the drawing buffer and frames the chart.
      observer.observe(canvas);
      resize();
    },
    leave() {
      observer.disconnect();
      canvas.removeEventListener('pointermove', onMove);
      canvas.removeEventListener('pointerdown', onDown);
      canvas.removeEventListener('click', onClick);
      canvas.removeEventListener('pointerleave', onLeave);
      canvas.style.cursor = '';
      down = null;
      if (timer?.q) {
        if (timer.open) gl.endQuery(timer.ext.TIME_ELAPSED_EXT);
        gl.deleteQuery(timer.q);
        timer.q = null;
        timer.open = false;
      }
    },
  };

  return {
    stats,
    /** Client pixel position of a ship's or battle's label anchor, or null. */
    screenOf(kind, id) {
      const l = labelList.find((a) => a.kind === kind && a.id === id);
      return l ? { x: l.x, y: l.y } : null;
    },
    /** Label anchors of every ship, battle and island, in client pixels. */
    labels: () => labelList,
    /** Where a click picks a ship, battle or island, in client pixels, or null when it is not on screen. */
    pickPointOf(kind, id) {
      const a = anchors.find((x) => x.kind === kind && x.id === id && x.on);
      return a ? { x: a.px, y: a.py } : null;
    },
    /** Set the screen pixels the interface panels cover, as when they change size, and frame the chart in the rest. */
    setInset(next) {
      Object.assign(inset, { left: 0, right: 0, top: 0, bottom: 0, ...next });
      frameView(still);
      redraw = true;
    },
    /**
     * Whether show() can draw this state: the chart places its islands when it is made, so a state with an island it
     * does not have needs a new chart.
     */
    fits(st) {
      return (st?.islands ?? []).every((i) => islands.has(i.id));
    },
    /**
     * Show the chart in an element, framed inside the screen pixels `next` says the interface covers, and started over
     * from the state as if it were new. Everything it built stays as it was. Its frame count starts again from 0.
     */
    show(el, next) {
      Object.assign(inset, { left: 0, right: 0, top: 0, bottom: 0, ...next });
      reset();
      renderScale.restart();
      stage.show(chartView, el);
    },
    /** Take the chart off the page. It draws nothing until it is shown again. */
    hide() {
      stage.hide(chartView);
    },
    /** Free everything the chart built. The page's renderer stays. */
    dispose() {
      stage.hide(chartView);
      offRestore();
      scene.traverse((o) => {
        if (o instanceof THREE.InstancedMesh) o.dispose();
      });
      for (const g of owned) g.dispose();
      for (const m of Object.values(MAT)) m.dispose();
      for (const m of Object.values(INK)) m.dispose();
      for (const c of cards.values()) c.mesh.material.dispose();
      seaMat.dispose();
      for (const o of [flags, marks, effects, arrow]) o.material.dispose();
      for (const g of Object.values(G)) g.dispose();
      finish?.material.dispose();
      sun.shadow.dispose();
    },
  };
}
