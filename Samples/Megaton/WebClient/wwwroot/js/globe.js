// The globe renderer of the WebClient: bloc fills, coastlines, frontiers, missile arcs and detonations.
//
// The renderer knows nothing about the game. The Blazor host (GlobeView.razor) hands it the baked world with
// setWorld(), mounts it with init(), and drives it through the control surface that init() returns. The geometry is
// baked offline (tools/GlobeBake).
//
// Motion: setScene() takes the missiles in flight, each with its launchTick and impactTick, and the scene's
// currentTickFractional. The tick rate comes with init(). The host calls setScene() when the scene changes, not
// every frame. Between scenes the render loop estimates the current tick from the clock and moves each missile along
// its arc. A missile detonates when its estimated progress reaches its impact.
//
// Blazor calls every export through async JS interop, so arguments and return values must be JSON-serializable. The
// exceptions are the byte buffers of setWorld() and the .NET reference in init()'s options.
//
// Time: the renderer animates by the page's clock. For a video capture of a recorded match it animates by a clock
// that the capture sets one frame at a time (useManualTime, setTime, renderFrame), so every frame of the video shows
// its own moment however long it takes to draw.
//
// three.js is served with the client from lib/three/. The import map in index.html maps the bare 'three' and
// 'three/addons/' specifiers, which the addons import too, so the page has a single THREE instance.

import * as THREE from 'three';
import { OrbitControls } from 'three/addons/controls/OrbitControls.js';
import { Line2 } from 'three/addons/lines/Line2.js';
import { LineGeometry } from 'three/addons/lines/LineGeometry.js';
import { LineMaterial } from 'three/addons/lines/LineMaterial.js';

// The globe radius, the same as the bake's (tools/GlobeBake).
const R = 100;
const PATH_PTS = 72;
const FRONTIER_COL = 0xe6f7ff;
const COL = {
  ocean:    0x05101a,
  grid:     0x0d4a55,
  atm:      0x1f7fff,
  detonate: 0xffe9a0,
};

// The baked world, which the Blazor host hands over once per page (setWorld). The menu globe and the match globe draw
// the same geometry.
let world = null;

/** Whether the host has handed over the baked world. The host asks, so that it loads and converts the world once. */
export function hasWorld() {
  return world !== null;
}

/**
 * Takes the baked world from the host. Its shape is documented where the host builds it
 * (WebClient/Globe/GlobeWorld.cs). The position and colour buffers arrive as bytes, which Blazor passes without
 * turning them into JSON, and are read here as 32-bit floats.
 */
export function setWorld(data) {
  if (world !== null) return;
  const floats = (bytes) => {
    if (!(bytes instanceof Uint8Array)) throw new Error('The baked world\'s buffers must arrive as bytes');
    // A copy, because a Float32Array view needs a byte offset that is a multiple of four.
    return new Float32Array(bytes.buffer.slice(bytes.byteOffset, bytes.byteOffset + bytes.byteLength));
  };
  world = {
    blocColorsHex: data.blocColorsHex,
    cities: data.cities,
    fills: { positions: floats(data.fillPositions), groups: data.fillGroups },
    frontiers: { positions: floats(data.frontierPositions) },
    coastlines: { positions: floats(data.coastlinePositions), colors: floats(data.coastlineColors) },
    grid: { positions: floats(data.gridPositions) },
  };
}

// The clock every renderer animates by, in milliseconds: the page's, or under useManualTime the one setTime sets.
let manualTimeMs = null;
const nowMs = () => (manualTimeMs !== null ? manualTimeMs : performance.now());

// The random numbers that place the stars and the detonation sparks. Under useManualTime they come from a fixed seed,
// so that two captures of the same recording draw the same frames.
let random = Math.random;

// The renderers that show in a host, which renderFrame draws.
const shownGlobes = new Set();

/**
 * Animates every renderer by a clock that setTime sets, instead of the page's, and draws a frame only when renderFrame
 * asks. A video capture calls it before the first init.
 */
export function useManualTime() {
  if (manualTimeMs !== null) return;
  manualTimeMs = 0;
  let seed = 1;
  // mulberry32
  random = () => {
    seed = (seed + 0x6D2B79F5) | 0;
    let t = Math.imul(seed ^ (seed >>> 15), 1 | seed);
    t = (t + Math.imul(t ^ (t >>> 7), 61 | t)) ^ t;
    return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
  };
}

/**
 * Under useManualTime, sets the clock to timeMs. A capture sets it before the host shows the frame's scene, as a
 * scene's tick is read against the clock when it arrives.
 */
export function setTime(timeMs) {
  if (manualTimeMs === null) throw new Error('setTime needs useManualTime');
  manualTimeMs = timeMs;
}

/** Under useManualTime, draws every renderer that shows in a host, at the clock's time. */
export function renderFrame() {
  if (manualTimeMs === null) throw new Error('renderFrame needs useManualTime');
  for (const globe of shownGlobes) globe.drawFrame();
}

/** Whether a renderer shows in a host and has had a scene from it, so that renderFrame draws what the host shows. */
export function isShowingScene() {
  for (const globe of shownGlobes) if (globe.hasScene()) return true;
  return false;
}

// The page's globe, kept for the next init() while no host shows it. The menu and the match each mount a globe, one
// after the other. Reusing the renderer avoids building the WebGL context, the world geometry, the labels and the
// shaders again on every screen switch.
let parkedGlobe = null;

// ----------------------------------------------------------------------------
// init: builds the scene, starts the render loop and returns the control surface.
// ----------------------------------------------------------------------------
export async function init(host, opts) {
  opts = opts || {};
  if (parkedGlobe) {
    const globe = parkedGlobe;
    parkedGlobe = null;
    globe.attach(host, opts);
    return globe.surface;
  }
  // The renderer owns its canvas, so the canvas, and the WebGL context, can move to the next host.
  const canvas = document.createElement('canvas');
  canvas.style.cssText = 'display:block; width:100%; height:100%;';
  host.appendChild(canvas);
  if (world === null) throw new Error('The host must hand over the baked world (setWorld) before init');

  // The page background and the armed warhead's colour come from the client's theme (Program.cs), which the page
  // publishes as CSS variables. The target reticles are drawn in the armed warhead's colour.
  const rootStyle = getComputedStyle(document.documentElement);
  const clearColor = new THREE.Color(rootStyle.getPropertyValue('--bg-primary').trim());
  const targetColor = new THREE.Color(rootStyle.getPropertyValue('--accent-amber').trim());

  // --- renderer / scene / camera -------------------------------------------
  const renderer = new THREE.WebGLRenderer({ canvas, antialias: true });
  renderer.setClearColor(clearColor, 1);

  const scene = new THREE.Scene();
  scene.fog = new THREE.FogExp2(clearColor, 0.0009);

  // FOV_V is the vertical field of view across the canvas's height. applyFraming widens the camera's own fov when it
  // shifts the projection.
  const FOV_V = 50;
  const camera = new THREE.PerspectiveCamera(FOV_V, 1, 1, 6000);
  camera.position.set(0, 90, 340);

  const controls = new OrbitControls(camera, renderer.domElement);
  controls.enableDamping = true;
  controls.dampingFactor = 0.06;
  controls.rotateSpeed = 0.5;
  // No panning: a two-finger drag or a right-drag would move the globe off-centre. A pinch still zooms.
  controls.enablePan = false;
  controls.minDistance = 150;
  controls.maxDistance = 900;
  controls.minPolarAngle = 0.15;
  controls.maxPolarAngle = Math.PI - 0.15;
  // The player asked the system for less motion: no auto-rotate, and static target reticles.
  const reducedMotion = window.matchMedia('(prefers-reduced-motion: reduce)').matches;
  controls.autoRotateSpeed = 0.35;

  scene.add(new THREE.AmbientLight(0x335577, 1.2));
  const key = new THREE.DirectionalLight(0x88bbff, 1.0);
  key.position.set(-1, 0.6, 1);
  scene.add(key);

  const resolution = new THREE.Vector2(1, 1);
  const lineMaterials = []; // LineMaterials needing resolution updates on resize

  // --- shared math ----------------------------------------------------------
  function slerp(a, b, t, out) {
    const dot = THREE.MathUtils.clamp(a.dot(b), -1, 1);
    const omega = Math.acos(dot);
    const so = Math.sin(omega);
    if (so < 1e-5) { out.copy(a); return out; }
    const f1 = Math.sin((1 - t) * omega) / so;
    const f2 = Math.sin(t * omega) / so;
    out.set(a.x * f1 + b.x * f2, a.y * f1 + b.y * f2, a.z * f1 + b.z * f2);
    return out;
  }

  const softTex = (() => {
    const c = document.createElement('canvas'); c.width = c.height = 64;
    const ctx = c.getContext('2d');
    const g = ctx.createRadialGradient(32, 32, 0, 32, 32, 32);
    g.addColorStop(0, 'rgba(255,255,255,1)');
    g.addColorStop(0.35, 'rgba(255,255,255,0.55)');
    g.addColorStop(1, 'rgba(255,255,255,0)');
    ctx.fillStyle = g; ctx.fillRect(0, 0, 64, 64);
    const t = new THREE.CanvasTexture(c); t.colorSpace = THREE.SRGBColorSpace; return t;
  })();

  // --- stars ----------------------------------------------------------------
  (function addStars() {
    const N = 2500;
    const pos = new Float32Array(N * 3);
    for (let i = 0; i < N; i++) {
      // A uniformly random direction, from the renderer's random numbers.
      const z = random() * 2 - 1, a = random() * Math.PI * 2, r = Math.sqrt(1 - z * z);
      const v = new THREE.Vector3(r * Math.cos(a), r * Math.sin(a), z).multiplyScalar(2200 + random() * 1500);
      pos.set([v.x, v.y, v.z], i * 3);
    }
    const g = new THREE.BufferGeometry();
    g.setAttribute('position', new THREE.BufferAttribute(pos, 3));
    scene.add(new THREE.Points(g, new THREE.PointsMaterial(
      { color: 0x6f8fb0, size: 2.2, sizeAttenuation: false, transparent: true, opacity: 0.8, fog: false })));
  })();

  // Detonation sparks: soft-glow point sprites with a world-space size, fog and additive blending, and a per-point
  // size and fade.
  const sparkMaterial = new THREE.ShaderMaterial({
    uniforms: THREE.UniformsUtils.merge([THREE.UniformsLib.fog, {
      map: { value: null }, color: { value: new THREE.Color(COL.detonate) }, halfHeight: { value: 1 } }]),
    vertexShader: `attribute float size; attribute float alpha; varying float vAlpha; uniform float halfHeight;
      #include <fog_pars_vertex>
      void main() {
        vAlpha = alpha;
        vec4 mvPosition = modelViewMatrix * vec4(position, 1.0);
        gl_Position = projectionMatrix * mvPosition;
        gl_PointSize = size * projectionMatrix[1][1] * halfHeight / -mvPosition.z;
        #include <fog_vertex>
      }`,
    fragmentShader: `uniform vec3 color; uniform sampler2D map; varying float vAlpha;
      #include <fog_pars_fragment>
      void main() {
        vec4 texel = texture2D(map, gl_PointCoord);
        gl_FragColor = vec4(color * texel.rgb, vAlpha * texel.a);
        #include <tonemapping_fragment>
        #include <colorspace_fragment>
        #include <fog_fragment>
      }`,
    transparent: true, blending: THREE.AdditiveBlending, depthWrite: false, fog: true,
  });
  sparkMaterial.uniforms.map.value = softTex;

  // --- globe body + baked world --------------------------------------------
  const globe = new THREE.Group();
  scene.add(globe);

  const fx = new THREE.Group();   // missiles + detonation effects
  scene.add(fx);

  const cities = new Map();       // id -> { pos:Vector3, normal:Vector3, color:Color, bloc:int, shown, alive, ... }
  const cityPickables = [];       // invisible hit spheres (userData.cityId) for click hit-testing
  const cityMeshes = {};          // the instanced pip, ring, home ring and reticle meshes, one slot per city
  const targetable = new Set();   // ids of cities currently showing a launch-target reticle (animated)

  function buildGlobeBody(gridPositions) {
    globe.add(new THREE.Mesh(
      new THREE.SphereGeometry(R * 0.992, 64, 64),
      new THREE.MeshPhongMaterial({ color: COL.ocean, emissive: 0x030b14, shininess: 10, specular: 0x0a2a3a })));

    const gridMat = new THREE.LineBasicMaterial({ color: COL.grid, transparent: true, opacity: 0.26 });
    globe.add(new THREE.LineSegments(createPositionGeometry(gridPositions), gridMat));

    // The glow is written to the canvas as is, without three.js's colour space conversion (no colorspace_fragment):
    // the linear value of COL.atm shows as a deep blue, which is the intended look and the one the engine clients
    // reproduce.
    const atmMat = new THREE.ShaderMaterial({
      transparent: true, blending: THREE.AdditiveBlending, side: THREE.BackSide, depthWrite: false,
      uniforms: { glow: { value: new THREE.Color(COL.atm) } },
      vertexShader: `varying vec3 vN; void main(){ vN = normalize(normalMatrix * normal);
        gl_Position = projectionMatrix * modelViewMatrix * vec4(position,1.0); }`,
      fragmentShader: `varying vec3 vN; uniform vec3 glow; void main(){
        float i = pow(0.72 - dot(vN, vec3(0.0,0.0,1.0)), 3.0);
        gl_FragColor = vec4(glow,1.0) * clamp(i,0.0,1.0); }`,
    });
    globe.add(new THREE.Mesh(new THREE.SphereGeometry(R * 1.18, 48, 48), atmMat));
  }

  function makeLabel(text, colorHex) {
    // The texture is supersampled, so that the text stays sharp when the camera is close to the sprite.
    const SS = Math.min(Math.ceil(devicePixelRatio || 1), 2) * 3;
    const pad = 8, fs = 30, h = fs + pad * 2;
    const font = `700 ${fs}px ui-monospace, Consolas, monospace`;
    const c = document.createElement('canvas');
    let ctx = c.getContext('2d');
    ctx.font = font;
    const w = Math.ceil(ctx.measureText(text).width) + pad * 2;
    c.width = w * SS; c.height = h * SS;
    ctx = c.getContext('2d');
    ctx.scale(SS, SS);              // drawing uses logical pixels, on a backing store SS times denser
    ctx.font = font;
    ctx.textBaseline = 'middle';
    ctx.fillStyle = colorHex;
    ctx.shadowColor = colorHex; ctx.shadowBlur = 4;   // a tight glow, for legibility
    ctx.fillText(text, pad, h / 2);
    const tex = new THREE.CanvasTexture(c); tex.colorSpace = THREE.SRGBColorSpace;
    tex.minFilter = THREE.LinearFilter; tex.generateMipmaps = false; // no mipmaps, which would blur the text
    const spr = new THREE.Sprite(new THREE.SpriteMaterial(
      { map: tex, transparent: true, depthTest: false, depthWrite: false, opacity: 0.9 }));
    spr.center.set(0.5, 0);
    spr.scale.set(w / fs * 8.5, 8.5, 1);
    spr.renderOrder = 10;
    return spr;
  }

  // A geometry of baked positions, three numbers per vertex. The renderers share the world's buffers and never write
  // to them.
  function createPositionGeometry(positions) {
    const geo = new THREE.BufferGeometry();
    geo.setAttribute('position', new THREE.BufferAttribute(positions, 3));
    return geo;
  }

  async function loadWorld() {
    buildGlobeBody(world.grid.positions);

    // One position buffer, split into draw groups. The groups of a bloc share one material in the bloc's colour, so
    // the baked geometry carries no per-vertex colours.
    // Every transparent double-sided material in this file is a flat single-layer surface, so it sets
    // forceSinglePass. Without it three.js draws the mesh twice per frame, back faces and then front faces.
    const fillGeometry = createPositionGeometry(world.fills.positions);
    const blocMatIndex = new Map();
    const fillMats = [];
    for (const grp of world.fills.groups) {
      if (!blocMatIndex.has(grp.blocId)) {
        blocMatIndex.set(grp.blocId, fillMats.length);
        fillMats.push(new THREE.MeshBasicMaterial(
          { color: new THREE.Color(world.blocColorsHex[grp.blocId]),
            transparent: true, opacity: 0.30, side: THREE.DoubleSide, forceSinglePass: true, depthWrite: false }));
      }
      fillGeometry.addGroup(grp.start, grp.count, blocMatIndex.get(grp.blocId));
    }
    const fillMesh = new THREE.Mesh(fillGeometry, fillMats);
    fillMesh.renderOrder = 1;
    globe.add(fillMesh);

    const coastGeometry = createPositionGeometry(world.coastlines.positions);
    coastGeometry.setAttribute('color', new THREE.BufferAttribute(world.coastlines.colors, 3));
    const coast = new THREE.LineSegments(coastGeometry, new THREE.LineBasicMaterial(
      { vertexColors: true, transparent: true, opacity: 0.85 }));
    coast.renderOrder = 2;
    globe.add(coast);

    const front = new THREE.LineSegments(createPositionGeometry(world.frontiers.positions), new THREE.LineBasicMaterial(
      { color: FRONTIER_COL, transparent: true, opacity: 0.95, blending: THREE.AdditiveBlending, depthWrite: false }));
    front.renderOrder = 3;
    globe.add(front);

    // The city pips, rings and launch-target reticles are instanced: each kind is one draw call for all cities. Each
    // city owns one instance slot in each mesh, and a hidden instance is scaled to zero.
    const cityList = world.cities;
    const n = cityList.length;
    const instanced = (geometry, material, renderOrder) => {
      const mesh = new THREE.InstancedMesh(geometry, material, n);
      mesh.renderOrder = renderOrder;
      mesh.frustumCulled = false;   // the instances span the whole globe
      globe.add(mesh);
      return mesh;
    };
    const ringMaterial = (opacity) => new THREE.MeshBasicMaterial(
      { transparent: true, opacity, side: THREE.DoubleSide, forceSinglePass: true, depthWrite: false });
    const reticleMaterial = (opacity) => new THREE.MeshBasicMaterial(
      { color: targetColor, transparent: true, opacity, side: THREE.DoubleSide, forceSinglePass: true, blending: THREE.AdditiveBlending, depthWrite: false });
    const ringGeometry = new THREE.RingGeometry(2.2, 2.7, 24);
    cityMeshes.pip = instanced(new THREE.SphereGeometry(1.3, 12, 12), new THREE.MeshBasicMaterial(), 4);
    // The player's own cities have a brighter ring: a second instanced mesh, as opacity is per material.
    cityMeshes.ring = instanced(ringGeometry, ringMaterial(0.55), 4);
    cityMeshes.homeRing = instanced(ringGeometry, ringMaterial(0.95), 4);
    cityMeshes.outer = instanced(new THREE.RingGeometry(3.6, 4.4, 40), reticleMaterial(0.85), 5);
    cityMeshes.inner = instanced(new THREE.RingGeometry(2.7, 3.0, 40), reticleMaterial(0.6), 5);

    const hitGeometry = new THREE.SphereGeometry(11, 10, 10);
    const hitMaterial = new THREE.MeshBasicMaterial({ visible: false });
    const zAxis = new THREE.Vector3(0, 0, 1);

    cityList.forEach((city, slot) => {
      const colorHex = world.blocColorsHex[city.blocId];
      const color = new THREE.Color(colorHex);
      const normal = new THREE.Vector3().fromArray(city.position).normalize();
      const pos = normal.clone().multiplyScalar(R * 1.012);
      const quat = new THREE.Quaternion().setFromUnitVectors(zAxis, normal);

      cityMeshes.pip.setColorAt(slot, color);
      cityMeshes.ring.setColorAt(slot, color);
      cityMeshes.homeRing.setColorAt(slot, color);

      // The click target: a sphere that is not drawn (material.visible = false) but still raycasts. It is much larger
      // than the pip and the ring, so that it is easy to tap on a phone. It contains both, so it is the only pickable.
      const hit = new THREE.Mesh(hitGeometry, hitMaterial);
      hit.position.copy(pos); hit.userData.cityId = city.id; globe.add(hit);
      cityPickables.push(hit);

      const label = makeLabel(city.name, colorHex);
      label.position.copy(normal.clone().multiplyScalar(R * 1.02));
      globe.add(label);

      // setCityLabel() uses name, colorHex and labelText to change the label and to restore the name.
      const c = { pos, normal, quat, slot, color, bloc: city.blocId, label, nameLabel: label, shown: true, alive: true,
        name: city.name, colorHex, labelText: city.name };
      cities.set(city.id, c);
      syncCityInstances(c);
    });
  }

  const instMatrix = new THREE.Matrix4();
  const instScale = new THREE.Vector3();
  const noRotation = new THREE.Quaternion();
  function setInstance(mesh, slot, position, quaternion, scale) {
    instMatrix.compose(position, quaternion, instScale.setScalar(scale));
    mesh.setMatrixAt(slot, instMatrix);
    mesh.instanceMatrix.needsUpdate = true;
  }
  // Writes a city's instance transforms from its state: its pip and ring when shown and alive (larger when it is the
  // player's own), and its reticle at the current pulse scale while targetable.
  function syncCityInstances(c) {
    const drawn = c.shown && c.alive;
    setInstance(cityMeshes.pip, c.slot, c.pos, noRotation, drawn ? (c.home ? 1.7 : 1.0) : 0);
    setInstance(cityMeshes.ring, c.slot, c.pos, c.quat, drawn && !c.home ? 1.0 : 0);
    setInstance(cityMeshes.homeRing, c.slot, c.pos, c.quat, drawn && c.home ? 1.4 : 0);
    syncReticle(c);
  }
  // The reticle rings sit a little above the surface. Every targetable city draws them at the same pulse scale.
  let reticleOuterScale = 1, reticleInnerScale = 1;
  function syncReticle(c) {
    if (!c.reticlePos) c.reticlePos = c.normal.clone().multiplyScalar(R * 1.013);
    setInstance(cityMeshes.outer, c.slot, c.reticlePos, c.quat, c.targetOn ? reticleOuterScale : 0);
    setInstance(cityMeshes.inner, c.slot, c.reticlePos, c.quat, c.targetOn ? reticleInnerScale : 0);
  }

  // Missile heads and expanding rings look the same apart from their scale, so they share their geometries.
  const fxParts = {
    headGeometry: new THREE.SphereGeometry(1.5, 12, 12),
    ringGeometry: new THREE.RingGeometry(0.6, 1.0, 48),
  };

  // The crater a destroyed city leaves: a charred disc with a glowing rim, flat on the surface at the city's position.
  // Every crater looks the same, so they share their geometries and materials.
  const craterParts = {
    discGeometry: new THREE.CircleGeometry(3.4, 28),
    discMaterial: new THREE.MeshBasicMaterial({ color: 0x140a06, transparent: true, opacity: 0.9, side: THREE.DoubleSide, forceSinglePass: true, depthWrite: false }),
    rimGeometry: new THREE.RingGeometry(3.1, 4.3, 28),
    rimMaterial: new THREE.MeshBasicMaterial({ color: 0xff5a1e, transparent: true, opacity: 0.45, side: THREE.DoubleSide, forceSinglePass: true, blending: THREE.AdditiveBlending, depthWrite: false }),
  };
  function makeCrater(normal) {
    const group = new THREE.Group();
    const quat = new THREE.Quaternion().setFromUnitVectors(new THREE.Vector3(0, 0, 1), normal);

    const disc = new THREE.Mesh(craterParts.discGeometry, craterParts.discMaterial);
    disc.position.copy(normal.clone().multiplyScalar(R * 1.004));
    disc.quaternion.copy(quat); disc.renderOrder = 4;

    const rim = new THREE.Mesh(craterParts.rimGeometry, craterParts.rimMaterial);
    rim.position.copy(normal.clone().multiplyScalar(R * 1.0045));
    rim.quaternion.copy(quat); rim.renderOrder = 4;

    group.add(disc, rim);
    globe.add(group);
    return group;
  }

  function disposeCrater(group) {
    globe.remove(group);
  }

  // Applies whether a city shows (a match uses only some of the baked cities, and its scene lists those) and whether
  // it is alive (CityView.Alive in the scene). A city that shows and is alive has its pip and ring. One that shows
  // and is destroyed leaves a crater. Any other city has no label and no reticle. Does nothing when the state is
  // unchanged, so setScene calls it for every city.
  function setCityState(cityId, shown, alive) {
    const c = cities.get(cityId);
    if (!c || (c.shown === shown && c.alive === alive)) return;
    c.shown = shown;
    c.alive = alive;
    needsRender = true;
    syncCityInstances(c);
    const hasCrater = shown && !alive;
    if (hasCrater && !c.crater) c.crater = makeCrater(c.normal);
    if (!hasCrater && c.crater) { disposeCrater(c.crater); c.crater = null; }
    if (!(shown && alive)) {
      c.label.visible = false;
      setCityTargetable(cityId, false);
    }
  }

  // Changes a city's label text, for example to its remaining population, by building a new sprite. Does nothing when
  // the text is unchanged.
  function setCityLabel(cityId, text) {
    const c = cities.get(cityId);
    if (!c || c.labelText === text) return;
    c.labelText = text;
    needsRender = true;
    // A city's name label is kept while it shows another text, for when it shows its name again.
    const sprite = (text === c.name) ? c.nameLabel : makeLabel(text, c.colorHex);
    sprite.position.copy(c.normal.clone().multiplyScalar(R * 1.02));
    sprite.visible = c.label.visible; // cullLabels sets it again on every drawn frame
    globe.remove(c.label);
    if (c.label !== c.nameLabel) {
      if (c.label.material.map) c.label.material.map.dispose();
      c.label.material.dispose();
    }
    c.label = sprite;
    globe.add(sprite);
  }

  // Marks a city as the local player's own ("home"): a larger pip and a larger, brighter ring, without animation. Does
  // nothing when the state is unchanged.
  function setCityHome(cityId, home) {
    const c = cities.get(cityId);
    if (!c || c.home === home) return;
    c.home = home;
    needsRender = true;
    syncCityInstances(c);
  }

  // Shows or hides a city's launch-target reticle, and keeps `targetable` in step for the pulse animation. Does
  // nothing when the state is unchanged.
  function setCityTargetable(cityId, on) {
    const c = cities.get(cityId);
    if (!c || !!c.targetOn === !!on) return;
    c.targetOn = on;
    needsRender = true;
    if (on) targetable.add(cityId);
    else targetable.delete(cityId);
    syncReticle(c);
  }

  // --- missiles -------------------------------------------------------------
  const missiles = new Map(); // id -> missile record
  const effects = [];         // transient detonation effects + missile fades
  let homeFocused = false;     // whether the camera has turned to the player's region, which it does once
  // A direction ([x, y, z]) the host asks the camera to face in a match instead of the player's region, for showcase
  // captures (the page's ?megaton-camera=<lat>,<lon>). Set by attach().
  let cameraDirection = null;
  // Ids of missiles that this renderer has faded out and removed. A scene may still list such an id for a while, and
  // setScene must not create that missile again. setScene forgets an id once the host stops listing it.
  const retired = new Set();

  // The size multiplier of a missile's head and detonation, from its warhead's yield in megatons: 0.88 at 10, and 1.6
  // at 100 or more. A missing yield counts as 20.
  function yieldScale(megatons) {
    const mt = (megatons && megatons > 0) ? megatons : 20;
    return 0.8 + (Math.min(mt, 100) / 100) * 0.8;
  }

  function makeMissile(id, startVec, endVec, color, launchTick, impactTick, scale) {
    const start = startVec.clone().normalize();
    const end = endVec.clone().normalize();
    const angle = Math.acos(THREE.MathUtils.clamp(start.dot(end), -1, 1));
    const apex = R * (0.05 + angle * 0.12);

    const base = color.clone();
    const positions = new Array((PATH_PTS + 1) * 3);
    const colors = new Array((PATH_PTS + 1) * 3);
    const path = new Array(PATH_PTS + 1);
    const tmp = new THREE.Vector3();
    for (let i = 0; i <= PATH_PTS; i++) {
      const t = i / PATH_PTS;
      slerp(start, end, t, tmp);
      const v = tmp.clone().setLength(R + apex * Math.sin(t * Math.PI));
      path[i] = v;
      positions[i * 3] = v.x; positions[i * 3 + 1] = v.y; positions[i * 3 + 2] = v.z;
      const c = base.clone().multiplyScalar(0.55 + 0.9 * t).lerp(new THREE.Color(0xffffff), t * t * 0.3);
      colors[i * 3] = c.r; colors[i * 3 + 1] = c.g; colors[i * 3 + 2] = c.b;
    }

    const geo = new LineGeometry();
    geo.setPositions(positions);
    geo.setColors(colors);
    geo.instanceCount = 0;
    const mat = new LineMaterial({ linewidth: 2.8, vertexColors: true, transparent: true, depthTest: true });
    mat.resolution.copy(resolution);
    lineMaterials.push(mat);
    const line = new Line2(geo, mat);
    line.renderOrder = 5;
    fx.add(line);

    const glowMat = new LineMaterial({ linewidth: 6.5, vertexColors: true, transparent: true, opacity: 0.16, blending: THREE.AdditiveBlending, depthWrite: false });
    glowMat.resolution.copy(resolution);
    lineMaterials.push(glowMat);
    const glow = new Line2(geo, glowMat);   // the glow draws the same line, wider
    glow.renderOrder = 4;
    fx.add(glow);

    const s = scale || 1;
    const head = new THREE.Mesh(fxParts.headGeometry, new THREE.MeshBasicMaterial({ color: 0xffffff, transparent: true }));
    head.scale.setScalar(s); head.position.copy(path[0]); fx.add(head);
    const halo = new THREE.Sprite(new THREE.SpriteMaterial({ map: softTex, color: color.getHex(), transparent: true, blending: THREE.AdditiveBlending, depthWrite: false }));
    halo.scale.setScalar(5.5 * s); halo.position.copy(path[0]); fx.add(halo);

    missiles.set(id, {
      id, path, line, mat, glow, glowMat, head, halo,
      end: endVec.clone(), color, launchTick, impactTick, dead: false, scale: s,
    });

  }

  function disposeLineMat(mat) {
    const i = lineMaterials.indexOf(mat);
    if (i >= 0) lineMaterials.splice(i, 1);
    mat.dispose();
  }

  function removeMissile(m) {
    fx.remove(m.line); m.line.geometry.dispose(); disposeLineMat(m.mat);   // the glow shares the geometry
    fx.remove(m.glow); disposeLineMat(m.glowMat);
    fx.remove(m.head); m.head.material.dispose();
    fx.remove(m.halo); m.halo.material.dispose();
    missiles.delete(m.id);
    retired.add(m.id);   // a scene that still lists the missile must not create it again
  }

  function updateMissiles(estTick) {
    const pulse = reducedMotion ? 0 : Math.sin(nowMs() * 0.012);
    for (const m of missiles.values()) {
      if (m.dead) continue;
      const span = Math.max(1, m.impactTick - m.launchTick);
      const t = THREE.MathUtils.clamp((estTick - m.launchTick) / span, 0, 1);

      if (t >= 1) {
        detonateMissile(m);
        continue;
      }
      const f = t * PATH_PTS;
      const idx = Math.floor(f);
      const frac = f - idx;
      const drawn = Math.max(1, idx);
      m.line.geometry.instanceCount = drawn;
      // The head is interpolated between the arc's points, so that it does not jump from one point to the next.
      const a = m.path[Math.min(idx, PATH_PTS)];
      const b = m.path[Math.min(idx + 1, PATH_PTS)];
      m.head.position.copy(a).lerp(b, frac);
      m.halo.position.copy(m.head.position);
      m.halo.scale.setScalar((5.5 + pulse * 1.6) * m.scale);
      m.head.scale.setScalar((1 + pulse * 0.18) * m.scale);
    }
  }

  // A missile that reached its target: draw its whole arc, blow it up, and fade the arc out.
  function detonateMissile(m) {
    m.line.geometry.instanceCount = PATH_PTS;
    detonate(m.end, m.color, m.scale);
    m.dead = true;
    effects.push({ type: 'fade', m, t: 0, life: 0.8 });
  }

  // --- detonations ----------------------------------------------------------
  function spawnRing(posOnSurface, colorHex, maxR, life) {
    const ring = new THREE.Mesh(fxParts.ringGeometry,
      new THREE.MeshBasicMaterial({ color: colorHex, transparent: true, opacity: 0.9, side: THREE.DoubleSide, forceSinglePass: true, blending: THREE.AdditiveBlending, depthWrite: false }));
    const normal = posOnSurface.clone().normalize();
    ring.position.copy(normal.clone().multiplyScalar(R * 1.005));
    ring.quaternion.setFromUnitVectors(new THREE.Vector3(0, 0, 1), normal);
    ring.renderOrder = 6;
    fx.add(ring);
    effects.push({ type: 'ring', mesh: ring, t: 0, life, maxR });
  }

  function spawnFlash(posOnSurface, colorHex, size, life) {
    const flash = new THREE.Sprite(new THREE.SpriteMaterial({ map: softTex, color: colorHex, transparent: true, blending: THREE.AdditiveBlending, depthWrite: false }));
    flash.position.copy(posOnSurface).setLength(R * 1.01);
    flash.scale.setScalar(size); flash.renderOrder = 7; fx.add(flash);
    effects.push({ type: 'flash', mesh: flash, t: 0, life, base: size });
  }

  function detonate(posOnSurface, color, scale) {
    const s = scale || 1;
    const normal = posOnSurface.clone().normalize();
    spawnRing(posOnSurface, COL.detonate, 32 * s, 1.4);
    spawnRing(posOnSurface, color.getHex(), 20 * s, 1.0);
    spawnFlash(posOnSurface, COL.detonate, 38 * s, 0.8);

    const tangent = new THREE.Vector3(0, 1, 0).cross(normal).normalize();
    if (tangent.lengthSq() < 1e-4) tangent.set(1, 0, 0);
    const bitangent = normal.clone().cross(tangent).normalize();
    // The sparks of one detonation are one point cloud (one draw call), each point fading on its own life.
    const sparkCount = Math.round(12 * s);
    const positions = new Float32Array(sparkCount * 3);
    const sizes = new Float32Array(sparkCount);
    const alphas = new Float32Array(sparkCount).fill(1);
    const vels = new Float32Array(sparkCount * 3);
    const lives = new Float32Array(sparkCount);
    const origin = normal.clone().multiplyScalar(R * 1.01);
    for (let i = 0; i < sparkCount; i++) {
      const ang = random() * Math.PI * 2;
      const spread = 6 + random() * 9;
      const vel = tangent.clone().multiplyScalar(Math.cos(ang) * spread)
        .add(bitangent.clone().multiplyScalar(Math.sin(ang) * spread))
        .add(normal.clone().multiplyScalar(7 + random() * 9));
      origin.toArray(positions, i * 3);
      vel.toArray(vels, i * 3);
      sizes[i] = 2.5 + random() * 2.5;
      lives[i] = 1.0 + random() * 0.5;
    }
    const geo = new THREE.BufferGeometry();
    geo.setAttribute('position', new THREE.BufferAttribute(positions, 3));
    geo.setAttribute('size', new THREE.BufferAttribute(sizes, 1));
    geo.setAttribute('alpha', new THREE.BufferAttribute(alphas, 1));
    const sparks = new THREE.Points(geo, sparkMaterial);
    sparks.frustumCulled = false;   // the points move away from where the bounding sphere would be computed
    fx.add(sparks);
    effects.push({ type: 'sparks', mesh: sparks, vels, lives, t: 0, life: Math.max(...lives), normal });
  }

  // The flash at a launch site: a bright pulse and an expanding ring in the owner's colour. showLaunch draws it before
  // the arc, which arrives with the next scene.
  function launchFlash(posOnSurface, color) {
    spawnRing(posOnSurface, color.getHex(), 15, 0.7);
    spawnFlash(posOnSurface, color.getHex(), 18, 0.5);
  }

  // The ping on the target city: two expanding rings.
  function targetPulse(posOnSurface, color) {
    spawnRing(posOnSurface, color.getHex(), 28, 0.9);
    spawnRing(posOnSurface, COL.detonate, 17, 0.6);
  }

  function updateEffects(dt) {
    for (let i = effects.length - 1; i >= 0; i--) {
      const e = effects[i];
      e.t += dt;
      const k = e.t / e.life;

      if (e.type === 'ring') {
        const s = THREE.MathUtils.lerp(1, e.maxR, k);
        e.mesh.scale.set(s, s, s);
        e.mesh.material.opacity = Math.max(0, 0.9 * (1 - k));
      } else if (e.type === 'flash') {
        e.mesh.scale.setScalar(e.base * (1 + k * 0.6));
        e.mesh.material.opacity = Math.max(0, 1 - k);
      } else if (e.type === 'sparks') {
        const geo = e.mesh.geometry;
        const p = geo.attributes.position.array, a = geo.attributes.alpha.array, v = e.vels, nrm = e.normal;
        for (let j = 0; j < e.lives.length; j++) {
          const o = j * 3;
          p[o] += v[o] * dt; p[o + 1] += v[o + 1] * dt; p[o + 2] += v[o + 2] * dt;
          v[o] -= nrm.x * 20 * dt; v[o + 1] -= nrm.y * 20 * dt; v[o + 2] -= nrm.z * 20 * dt;
          a[j] = Math.max(0, 1 - e.t / e.lives[j]);
        }
        geo.attributes.position.needsUpdate = true;
        geo.attributes.alpha.needsUpdate = true;
      } else if (e.type === 'fade') {
        const o = Math.max(0, 1 - k);
        e.m.mat.opacity = o;
        e.m.glowMat.opacity = 0.16 * o;
        e.m.head.material.opacity = o;
        e.m.halo.material.opacity = o;
      }

      if (e.t >= e.life) {
        if (e.type === 'fade') {
          removeMissile(e.m);
        } else {
          disposeEffectMesh(e.mesh);
        }
        effects.splice(i, 1);
      }
    }
  }

  // Removes a ring, flash or spark effect and disposes what only it owns. The shared ring geometry, the geometry
  // three.js shares between all sprites and the shared spark material stay.
  function disposeEffectMesh(mesh) {
    fx.remove(mesh);
    if (!mesh.isSprite && mesh.geometry && mesh.geometry !== fxParts.ringGeometry) mesh.geometry.dispose();
    if (mesh.material !== sparkMaterial) mesh.material.dispose();
  }

  // --- local tick estimation ------------------------------------------------
  // setScene sets the baseline from the scene's currentTickFractional. Between scenes estTick() advances the tick from
  // the clock at the tick rate the host passed to init() (opts.ticksPerSecond).
  const tps = opts.ticksPerSecond;
  let tickBaseValue = 0;
  let tickBaseMs = nowMs();
  const estTick = () => tickBaseValue + (nowMs() - tickBaseMs) / 1000 * tps;

  // --- click-to-target ------------------------------------------------------
  // When the host (GlobeView) passes a .NET reference, a click on a city reports the city's id to Blazor. A drag,
  // which OrbitControls handles, is not a click. Without a reference a click does nothing, as on the menu globe. Set by
  // attach().
  let dotNetRef = null;
  const raycaster = new THREE.Raycaster();
  const ndc = new THREE.Vector2();
  const pickDir = new THREE.Vector3();
  let downX = 0, downY = 0, downId = -1;

  function onPointerDown(e) {
    if (!dotNetRef || e.button !== 0) return;
    downId = e.pointerId; downX = e.clientX; downY = e.clientY;
  }

  function onPointerUp(e) {
    if (!dotNetRef || e.pointerId !== downId) return;
    downId = -1;
    // A click only if the pointer moved at most 6 pixels. A larger movement was a drag of the globe (OrbitControls).
    if (Math.abs(e.clientX - downX) > 6 || Math.abs(e.clientY - downY) > 6) return;

    const rect = canvas.getBoundingClientRect();
    ndc.x = ((e.clientX - rect.left) / rect.width) * 2 - 1;
    ndc.y = -((e.clientY - rect.top) / rect.height) * 2 + 1;
    raycaster.setFromCamera(ndc, camera);
    pickDir.copy(camera.position).normalize(); // globe centred at origin

    // The hits come nearest first. The click goes to the first city that is shown, alive and on the near side.
    for (const h of raycaster.intersectObjects(cityPickables, false)) {
      const c = cities.get(h.object.userData.cityId);
      if (c && c.shown && c.alive && c.normal.dot(pickDir) > 0) {
        dotNetRef.invokeMethodAsync('CityClicked', h.object.userData.cityId);
        return;
      }
    }
  }

  canvas.addEventListener('pointerdown', onPointerDown);
  canvas.addEventListener('pointerup', onPointerUp);

  // --- render loop ----------------------------------------------------------
  const camDir = new THREE.Vector3();
  let rafId = 0;
  let disposed = false;
  let needsRender = true;   // see animate()
  let hasScene = false;     // whether the host has given a scene since the renderer was attached to it
  let lastDrawMs = nowMs();

  function cullLabels() {
    camDir.copy(camera.position).normalize(); // globe centred at origin, untransformed
    for (const c of cities.values())
      c.label.visible = c.alive && c.shown && c.normal.dot(camDir) > 0.28;
  }

  // Pulses the launch-target reticles: the two rings change opacity and scale on offset phases. With reduced motion
  // the reticles keep the static look they are built with.
  function updateTargets() {
    if (targetable.size === 0 || reducedMotion) return;
    // Every reticle pulses in phase, so the opacity is the shared materials' and the scale is the same for each.
    const t = nowMs() * 0.005;
    const a = 0.5 + 0.5 * Math.sin(t);                       // 0..1
    const b = 0.5 + 0.5 * Math.sin(t + Math.PI * 0.66);      // offset phase
    cityMeshes.outer.material.opacity = 0.35 + 0.55 * a;
    cityMeshes.inner.material.opacity = 0.30 + 0.50 * b;
    reticleOuterScale = 1.0 + 0.20 * a;
    reticleInnerScale = 1.0 + 0.12 * (1 - a);
    for (const id of targetable) syncReticle(cities.get(id));
  }

  // The globe is framed in an area of the canvas. When the host names an element with a CSS selector
  // (opts.frameSelector, setFrameSelector), the area spans the canvas's full width at that element's top and height.
  // In the round the element reaches from the top to the player's controls. Without a selector the area is the whole
  // canvas. The globe's centre projects to the area's centre, and at the default zoom its atmosphere spans 95% of the
  // area's narrower side. The engine clients frame their globes by the same rule (ClientCore's GlobeFraming). The
  // player's zoom is kept as a ratio to the default distance, so it survives a change of the area.
  let frameSelector = null;
  let frameElement = null;
  let defaultDistance = camera.position.length();
  let zoomRatio = 1;
  controls.addEventListener('change', () => { zoomRatio = camera.position.length() / defaultDistance; });

  function findFrame() {
    if (!frameSelector) return null;
    if (!frameElement || !frameElement.isConnected) {
      frameElement = document.querySelector(frameSelector);
      if (frameElement) ro.observe(frameElement);
    }
    return frameElement;
  }

  // Shifts the projection so that the globe's centre lands on the area's centre, keeping FOV_V across the canvas's
  // height. It uses three.js's view offset: the canvas shows a window of a larger view that is centred on the globe.
  // Also sets the default distance that gives the globe its size in the area.
  function applyFraming(w, h) {
    let ay = 0, ah = h;
    const frame = findFrame();
    if (frame) {
      const canvasRect = canvas.getBoundingClientRect();
      const frameRect = frame.getBoundingClientRect();
      if (frameRect.height >= 1) {
        ay = frameRect.top - canvasRect.top;
        ah = frameRect.height;
      }
    }
    const aw = w, cx = w / 2, cy = ay + ah / 2;
    const fullW = 2 * Math.max(cx, w - cx), fullH = 2 * Math.max(cy, h - cy);
    const tanHalfFov = Math.tan(THREE.MathUtils.degToRad(FOV_V / 2));
    camera.fov = THREE.MathUtils.radToDeg(2 * Math.atan(tanHalfFov * fullH / h));
    camera.aspect = fullW / fullH;
    camera.setViewOffset(fullW, fullH, fullW / 2 - cx, fullH / 2 - cy, w, h);

    const tanAngle = 0.95 * Math.min(aw, ah) / h * tanHalfFov;
    defaultDistance = R * 1.18 * Math.sqrt(1 + 1 / (tanAngle * tanAngle));
    camera.position.setLength(defaultDistance * zoomRatio);
  }

  function resize() {
    const w = canvas.clientWidth || 1;
    const h = canvas.clientHeight || 1;
    applyFraming(w, h);
    renderer.setPixelRatio(Math.min(devicePixelRatio, 2));
    renderer.setSize(w, h, false);  // false: don't touch canvas CSS size
    resolution.set(w, h);
    for (const m of lineMaterials) m.resolution.copy(resolution);
    needsRender = true;
    sparkMaterial.uniforms.halfHeight.value = h * renderer.getPixelRatio() / 2;
  }
  const ro = new ResizeObserver(resize);

  // Under browser automation (navigator.webdriver, which Playwright sets) the loop draws at most 2 frames a second.
  // Headless browsers render WebGL in software, where every frame is expensive whatever the scene holds, so parallel
  // browser tests would otherwise starve each other. A player's browser does not set navigator.webdriver.
  const minFrameMs = navigator.webdriver ? 1000 / 2 : 0;
  let lastFrameMs = -Infinity;

  // The loop draws a frame only when something on it can have changed: the camera moved (dragging, damping or
  // auto-rotation), something animates (a missile, an effect, a target reticle), or the host changed the scene or the
  // canvas size.
  //
  // Under useManualTime there is no loop. renderFrame draws each frame, whatever changed.
  function animate() {
    if (disposed || manualTimeMs !== null) return;
    rafId = requestAnimationFrame(animate);
    const frameMs = performance.now();
    if (frameMs - lastFrameMs < minFrameMs) return;
    lastFrameMs = frameMs;
    drawFrame(false);
  }

  function drawFrame(always = true) {
    const timeMs = nowMs();
    const dt = Math.min((timeMs - lastDrawMs) / 1000, 0.05);
    lastDrawMs = timeMs;
    updateMissiles(estTick());
    updateEffects(dt);
    const moved = controls.update();
    if (!(always || needsRender || moved || missiles.size > 0 || effects.length > 0 || targetable.size > 0)) return;
    needsRender = false;
    cullLabels();
    updateTargets();
    renderer.render(scene, camera);
  }

  try {
    await loadWorld();
    // Compile the world's shaders without blocking the page, where the browser can (KHR_parallel_shader_compile),
    // rather than on the first frame.
    await renderer.compileAsync(scene, camera);
  } catch (err) {
    // No control surface exists yet for the host to dispose, so release the WebGL context and the observer here.
    ro.disconnect();
    controls.dispose();
    renderer.dispose();
    renderer.forceContextLoss();
    canvas.remove();
    throw err;
  }

  // Clear what the last host showed, so the next one starts from the state a new renderer has: no missiles or
  // effects, every city alive with its name, no home or targets, the camera where init() puts it.
  function resetScene() {
    for (const m of [...missiles.values()]) removeMissile(m);
    for (const e of effects) {
      if (e.type === 'fade') continue;   // its missile is removed above
      disposeEffectMesh(e.mesh);
    }
    effects.length = 0;
    retired.clear();
    for (const [id, c] of cities) {
      setCityLabel(id, c.name);
      if (c.crater) { disposeCrater(c.crater); c.crater = null; }
      c.targetOn = false;
      c.home = false;
      c.alive = true;
      c.shown = true;
      syncCityInstances(c);
    }
    targetable.clear();
    homeFocused = false;
    tickBaseValue = 0; tickBaseMs = nowMs();
    controls.reset();   // the camera and target init() set
    zoomRatio = 1;
  }

  // Release every GPU resource and the WebGL context.
  function destroy() {
    canvas.removeEventListener('pointerdown', onPointerDown);
    canvas.removeEventListener('pointerup', onPointerUp);
    controls.dispose();
    const disposeMat = (x) => {
      // softTex is shared by every halo, flash and spark, and is disposed once, below.
      if (x.map && x.map !== softTex) x.map.dispose();
      x.dispose();
    };
    scene.traverse(obj => {
      if (obj.geometry) obj.geometry.dispose();
      const m = obj.material;
      if (Array.isArray(m)) m.forEach(disposeMat);
      else if (m) disposeMat(m);
    });
    for (const c of cities.values()) {
      if (c.label === c.nameLabel) continue;   // disposed with the scene above
      c.nameLabel.material.map.dispose();
      c.nameLabel.material.dispose();
    }
    softTex.dispose();
    sparkMaterial.dispose();
    fxParts.headGeometry.dispose();
    fxParts.ringGeometry.dispose();
    // The scene traversal above reaches the crater parts only while a crater is on the globe.
    craterParts.discGeometry.dispose();
    craterParts.discMaterial.dispose();
    craterParts.rimGeometry.dispose();
    craterParts.rimMaterial.dispose();
    renderer.dispose();
    renderer.forceContextLoss();
    canvas.remove();
  }

  // --- control surface (the contract the Blazor host calls) -----------------
  // The surface is also set on the canvas as `globe`, where the browser tests reach focusCity() and
  // screenPositionOf().
  const surface = {
    // Takes the scene the globe must show (ClientCore's SceneState) and changes what is drawn to match it.
    setScene(scene) {
      if (!scene) return;
      // Resync the local tick estimate with the scene's tick. Jumping to the scene's tick on every scene would make
      // the missiles stutter. So a drift of at most 3 ticks is corrected by a fifth per scene, and only a larger
      // drift is corrected at once.
      const authoritative = scene.currentTickFractional || 0;
      const current = estTick();
      const drift = authoritative - current;
      tickBaseValue = (Math.abs(drift) > 3) ? authoritative : current + drift * 0.2;
      tickBaseMs = nowMs();
      hasScene = true;

      // A match gives each city's remaining population, which becomes the city's label. The menu gives none (-1), and
      // the city keeps its name. Cities the scene does not list are hidden.
      const listed = new Set();
      for (const cv of scene.cities || []) {
        listed.add(cv.id);
        setCityState(cv.id, true, cv.alive);
        const c = cities.get(cv.id);
        if (c) setCityLabel(cv.id, (cv.population != null && cv.population >= 0) ? String(cv.population) : c.name);
        // The host marks cities as targetable while a warhead is armed.
        setCityTargetable(cv.id, cv.targetable && cv.alive);
      }

      for (const [id, c] of cities) if (!listed.has(id)) setCityState(id, false, c.alive);

      // Mark the local player's cities as home. On the first scene that names the player's bloc, turn the camera to
      // the mean direction of the player's cities in this match, or to the host's cameraDirection, keeping its
      // distance. The engine clients turn by the same rule.
      const selfBloc = (scene.selfBlocId != null) ? scene.selfBlocId : -1;
      for (const [id, c] of cities) setCityHome(id, selfBloc >= 0 && c.bloc === selfBloc);
      if (!homeFocused && selfBloc >= 0) {
        const dir = new THREE.Vector3();
        if (cameraDirection) {
          dir.fromArray(cameraDirection);
        } else {
          for (const c of cities.values()) {
            if (c.bloc === selfBloc && c.shown) dir.add(c.normal);
          }
        }
        if (dir.lengthSq() > 1e-8) {
          camera.position.copy(dir.normalize().multiplyScalar(camera.position.length()));
          controls.update();
          homeFocused = true;
          needsRender = true;
        }
      }

      const seen = new Set();
      for (const mv of scene.missiles || []) {
        seen.add(mv.id);
        if (missiles.has(mv.id) || retired.has(mv.id)) continue;  // already drawn, or finished its life
        const from = cities.get(mv.fromCityId);
        const to = cities.get(mv.toCityId);
        if (!from || !to) continue;
        makeMissile(mv.id, from.pos, to.pos, from.color, mv.launchTick, mv.impactTick, yieldScale(mv.megatons));
      }
      // A missile the scene stops listing has landed, or the host removed it in flight. The host drops a missile at
      // its impact tick, which the local tick estimate may not have reached when the scene arrives. So a missile
      // within 2 ticks of its impact detonates here, and any other fades out without a blast.
      const nowTick = estTick();
      for (const m of missiles.values()) {
        if (seen.has(m.id) || m.dead) continue;
        if (nowTick >= m.impactTick - 2) {   // landed
          detonateMissile(m);
        } else {                             // removed in flight
          m.dead = true;
          effects.push({ type: 'fade', m, t: 0, life: 0.5 });
        }
      }
      // Forget retired ids the host no longer lists, so the set stays bounded.
      for (const id of retired) if (!seen.has(id)) retired.delete(id);
    },

    // The player's own launch, shown before the server confirms it: a flash at the launch site and, except with
    // reduced motion, a ping on the struck city.
    showLaunch(fromCityId, toCityId) {
      const from = cities.get(fromCityId);
      const to = cities.get(toCityId);
      if (from) launchFlash(from.pos, from.color);
      if (to && !reducedMotion) targetPulse(to.pos, to.color);
    },

    // Frame the globe in the element the selector names, or in the whole canvas for null (see applyFraming).
    setFrameSelector(selector) {
      frameSelector = selector || null;
      frameElement = null;
      resize();
    },

    // Turn the camera to face a city, keeping its distance. The browser tests use this to bring a target to the
    // front before clicking it.
    focusCity(cityId) {
      const c = cities.get(cityId);
      if (!c) return false;
      camera.position.copy(c.normal).multiplyScalar(camera.position.length());
      controls.update();
      camera.updateMatrixWorld();
      needsRender = true;
      return true;
    },

    // A city's position on the page in CSS pixels, or null when it is hidden or on the far side of the globe. The
    // browser tests click there, so the click goes through the same hit test as a player's tap.
    screenPositionOf(cityId) {
      const c = cities.get(cityId);
      if (!c || !c.shown) return null;
      camera.updateMatrixWorld();
      if (c.normal.dot(camDir.copy(camera.position).normalize()) <= 0) return null;
      const p = c.pos.clone().project(camera);
      const rect = canvas.getBoundingClientRect();
      return { x: rect.left + (p.x + 1) / 2 * rect.width, y: rect.top + (1 - p.y) / 2 * rect.height };
    },

    // Stop drawing and give up the host. The first globe disposed is kept for the next init(); any other is torn
    // down, releasing its WebGL context.
    dispose() {
      if (disposed) return;
      disposed = true;
      shownGlobes.delete(shownGlobe);
      delete canvas.globe;
      cancelAnimationFrame(rafId);
      ro.disconnect();
      if (parkedGlobe === null) {
        canvas.remove();
        resetScene();
        parkedGlobe = { surface, attach };
      } else {
        destroy();
      }
    },
  };

  // Show the globe in a host with the host's options: a new globe from init(), or the kept one for the next host.
  function attach(newHost, newOpts) {
    newHost.appendChild(canvas);
    dotNetRef = newOpts.dotNetRef || null;
    // The globe rotates on its own unless the host passes autoRotate: false. A globe the player aims on must hold still.
    controls.autoRotate = newOpts.autoRotate !== false && !reducedMotion;
    cameraDirection = newOpts.cameraDirection || null;
    frameSelector = newOpts.frameSelector || null;
    frameElement = null;
    disposed = false;
    hasScene = false;
    canvas.globe = surface;
    shownGlobes.add(shownGlobe);
    needsRender = true;
    ro.observe(canvas);
    resize();
    lastDrawMs = nowMs();
    animate();
  }

  // What renderFrame and isShowingScene reach of this renderer.
  const shownGlobe = { drawFrame, hasScene: () => hasScene };
  attach(host, opts);
  return surface;
}

