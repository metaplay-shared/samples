// The board's kit: everything the board draws that is the same in every battle. It is made once a page, with its shader
// programs, and kept: a battle builds only its island and its pieces (scene.ts).
import * as THREE from 'three';
import { EffectComposer } from 'three/addons/postprocessing/EffectComposer.js';
import { RenderPass } from 'three/addons/postprocessing/RenderPass.js';
import { ShaderPass } from 'three/addons/postprocessing/ShaderPass.js';
import { GlowPass } from './glow.ts';
import { RenderScale } from './render-scale.ts';
import { SUN } from './style.ts';
import {
  NOISE,
  SUN_I,
  arrowTexture,
  gullWing,
  cloudMaterial,
  hash2 as hash,
  inkMaterial,
  paintMaterial,
  shaderOf,
  shared,
} from './paint.ts';
import { MODEL_PACKS } from './asset-list.ts';
import { loadModel } from './assets.ts';
import { getStage } from './stage.ts';
import type { StageSettings, StageView } from './stage.ts';
import { COLOR, MODE } from './protocol.ts';
import type { MarkMode } from './protocol.ts';
import {
  STANDEE,
  baseGeo,
  buildStandee,
  clipGeo,
  loadStandees,
  plasticMaterial,
  shadowPoolGeo,
  shadowPoolMat,
} from './standee.ts';
import type { LoadedStandee } from './standee.ts';

/** A color as red, green and blue from 0 to 1. */
export type Rgb = readonly [number, number, number];

// Pieces are miniature scale, though a figure's card is clearly taller than a hex is wide so it stays readable.
export const MINI = 0.72;
// The renderer settings the board draws with (stage.ts).
export const SETTINGS: StageSettings = {
  toneMapping: THREE.NeutralToneMapping,
  toneMappingExposure: 1.0,
  shadows: true,
  shadowType: THREE.PCFShadowMap,
  shadowAutoUpdate: true,
};
/** The color of a signal from a hero the board does not know. */
const SIGNAL_GOLD: Rgb = [1, 0.78, 0.24];
/** How far through its life a ping starts to fade. */
export const PING_FADE = 0.83;
// The ink of the marks' outlines, in linear light: a hex mark's, a ping's outline and its trail.
export const MARK_INK: Rgb = [0.012, 0.01, 0.045];
const MARK_INK_GLSL = `vec3(${MARK_INK.join(',')})`;
/** How far a ping's rings spread, in hex radii: past the hex, so they show around a figure standing on it. */
export const PING_REACH = 1.5;
/** A hero's color on the board, as the mark shader takes it, from its art key; gold for a hero the board does not know. */
const heroRgbs = new Map<string, Rgb>();
export function heroRgb(art: string): Rgb {
  let rgb = heroRgbs.get(art);
  if (!rgb) {
    const rim = STANDEE[art]?.rim;
    const n = rim ? parseInt(rim.slice(1), 16) : 0;
    rgb = rim ? [(n >> 16) / 255, ((n >> 8) & 255) / 255, (n & 255) / 255] : SIGNAL_GOLD;
    heroRgbs.set(art, rgb);
  }
  return rgb;
}
export const MAX_MARKS = 96;
// The sea's distance texture: its size in texels, the span of the board it covers, and the distance it counts to.
export const DN = 256,
  SPAN = 52,
  FAR = 8;
const dummy = new THREE.Object3D();
/**
 * An instanced geometry with a plain geometry's attributes. Its copy() takes the source's instance count, which a plain
 * geometry has not: the instanced mesh's count or the caller's sets how many are drawn.
 */
const instanced = (geo: THREE.BufferGeometry) =>
  new THREE.InstancedBufferGeometry().copy(geo as THREE.InstancedBufferGeometry);

/** A point on the board, in world units. */
interface Point3 {
  x: number;
  y: number;
  z: number;
}

/**
 * A mark on a hex at `c`. `rgb` is the hero's color for the partner's pointer and a ping, which have none of their own;
 * `age`, from 0 to 1, is how far through its life a ping is, and `size` is the mark's width in hexes.
 */
export type Mark = { c: Point3; lift?: number; age?: number; size?: number } & (
  | { mode: Exclude<MarkMode, 'partner' | 'ping'>; rgb?: undefined }
  | { mode: 'partner' | 'ping'; rgb: Rgb }
);

/** One of a list of scenery pieces: where it stands, its size, its turn and its tint. */
export interface Placed {
  x: number;
  y?: number;
  z: number;
  s?: number;
  ry?: number;
  color?: Rgb;
}

/** What place() draws scenery with: the models, the painted materials and the ink outlines. */
interface Palette {
  scene: THREE.Scene;
  G: Record<string, THREE.BufferGeometry>;
  MAT: Record<'paint' | 'tile' | 'tree' | 'grass' | 'cloud', THREE.Material>;
  INK: Record<'thick' | 'thin' | 'tree' | 'piece' | 'pieceThin', THREE.ShaderMaterial>;
}

/** How place() draws a list: the outline, if any, whether it casts shadows, its material and where it is added. */
export interface PlaceOptions {
  ink?: keyof Palette['INK'] | false;
  shadow?: boolean;
  mat?: keyof Palette['MAT'];
  to?: THREE.Object3D;
}

/** The finish pass, with the uniforms the board sets. */
type FinishPass = ShaderPass & {
  uniforms: { tGlow: THREE.IUniform<THREE.Texture>; uGlow: THREE.IUniform<number> };
};

/** The board's kit: what every battle draws with. */
export type Kit = Awaited<ReturnType<typeof buildKit>>;

let ready: Promise<Kit> | null = null;

/**
 * Makes the board's kit and compiles its shader programs without blocking the page, so that a battle opens without
 * waiting for them. Called on the home screen once the sea chart is drawn, and by createBoard. Returns a promise of
 * the kit, ready to draw.
 */
export function prepareBoard(): Promise<Kit> {
  if (!ready) {
    // After a lost context comes back, the kit's programs and render targets are gone: the next battle makes and warms a
    // new kit. The old one is dropped, not disposed, as what it had on the GPU went with the context. A kit that failed,
    // as when a model did not load, is dropped too, so the next battle tries again.
    const drop = () => {
      off();
      if (ready === kit) ready = null;
    };
    const off = getStage().onRestore(drop);
    const kit = (ready = buildKit().then(async (k) => {
      await warm(k);
      return k;
    }));
    kit.catch(drop);
  }
  return ready;
}

async function buildKit() {
  const { renderer } = getStage();
  const scene = new THREE.Scene();
  const camera = new THREE.PerspectiveCamera(28, 1.6, 1, 500);

  const sun = new THREE.DirectionalLight('#ffe9c4', SUN_I);
  sun.position.copy(SUN).multiplyScalar(40);
  sun.castShadow = true;
  sun.shadow.mapSize.set(2048, 2048);
  Object.assign(sun.shadow, { bias: -0.0004, normalBias: 0.03, radius: 2.5 });
  Object.assign(sun.shadow.camera, {
    left: -17,
    right: 17,
    top: 13,
    bottom: -13,
    near: 1,
    far: 90,
  });
  scene.add(sun, new THREE.HemisphereLight('#8ab8ff', '#ffbf94', 1.3));

  const sky = new THREE.Mesh(
    new THREE.SphereGeometry(300, 32, 16),
    new THREE.ShaderMaterial({
      side: THREE.BackSide,
      depthWrite: false,
      vertexShader:
        'varying vec3 vD; void main(){ vD=position; gl_Position=projectionMatrix*viewMatrix*vec4(position+cameraPosition,1.); }',
      fragmentShader:
        'varying vec3 vD; void main(){ float y=normalize(vD).y; vec3 c=mix(vec3(.50,.76,.93),vec3(.035,.13,.66),smoothstep(-.02,.5,y)); gl_FragColor=vec4(c,1.); }',
    }),
  );
  sky.renderOrder = -1;
  scene.add(sky);

  const names = MODEL_PACKS['board-models']!;
  const G: Record<string, THREE.BufferGeometry> = Object.fromEntries(
    await Promise.all(names.map(async (n) => [n, await loadModel(n)] as const)),
  );
  const MAT = {
    paint: paintMaterial({ peek: true }),
    tile: paintMaterial({ tile: true }),
    tree: paintMaterial({ wind: 0.85, peek: true }),
    grass: paintMaterial({ wind: 0 }),
    cloud: cloudMaterial(),
  };
  const INK = {
    thick: inkMaterial(2.6),
    thin: inkMaterial(1.5),
    tree: inkMaterial(2.6, 0.85),
    // Game pieces never open a window onto other pieces.
    piece: inkMaterial(2.6, null, false),
    pieceThin: inkMaterial(1.5, null, false),
  };
  // Outlines that are the same in every battle: the clouds' and the boat's. A battle's setOptions shows or hides them
  // with its own.
  const inked: THREE.Object3D[] = [];
  const palette: Palette = { scene, G, MAT, INK };

  // A ring of cloud banks standing on the horizon all around, where a low camera sees them. The ring turns
  // slowly.
  const clouds = new THREE.Group();
  const ring: Record<'cloudA' | 'cloudB', Placed[]> = { cloudA: [], cloudB: [] };
  for (let i = 0; i < 18; i++) {
    const a = ((i + hash(i, 1, 40) * 0.6) / 18) * Math.PI * 2,
      d = 150 + hash(i, 2, 40) * 50;
    ring[i % 2 ? 'cloudB' : 'cloudA'].push({
      x: Math.cos(a) * d,
      y: -1 + hash(i, 3, 40) * 5,
      z: Math.sin(a) * d,
      s: 6 + hash(i, 4, 40) * 5,
      ry: -a + Math.PI / 2 + (hash(i, 5, 40) - 0.5) * 0.6,
    });
  }
  for (const name of ['cloudA', 'cloudB'] as const) {
    const { hull } = place(palette, name, ring[name], {
      ink: 'thin',
      shadow: false,
      mat: 'cloud',
      to: clouds,
    });
    inked.push(hull!);
  }
  scene.add(clouds);
  const boat = new THREE.Mesh(G.boat, MAT.paint);
  const boatInk = new THREE.Mesh(G.boat, INK.thick);
  boat.add(boatInk);
  inked.push(boatInk);
  boat.position.set(-12.2, -0.95, -8.6);
  boat.rotation.y = 0.9;
  scene.add(boat);

  // ---- sea, and the shallow pools on water hexes. The distance texture is filled for each battle's island.
  const distData = new Uint8Array(DN * DN);
  const distTex = new THREE.DataTexture(distData, DN, DN, THREE.RedFormat);
  distTex.minFilter = distTex.magFilter = THREE.LinearFilter;
  distTex.needsUpdate = true;
  const waterMaterial = (pool: boolean) =>
    new THREE.ShaderMaterial({
      transparent: pool,
      uniforms: { uTime: shared.uTime, uDist: { value: distTex } },
      vertexShader:
        'varying vec3 vW; varying vec2 vL; void main(){ vL=position.xz; vec4 w=modelMatrix*vec4(position,1.); vW=w.xyz; gl_Position=projectionMatrix*viewMatrix*w; }',
      fragmentShader: /* glsl */ `uniform sampler2D uDist; uniform float uTime; varying vec3 vW; varying vec2 vL; ${NOISE}
        void main(){ vec2 q=vW.xz; float w=fbm(q*.5+vec2(uTime*.06,uTime*.04));
          float d0=${pool ? '.9' : `texture2D(uDist,q/${SPAN}.+.5).r*${FAR}.`}, d=d0+(w-.5)*1.1;
          vec3 c=mix(S(.16,.86,.84),S(.05,.62,.80),smoothstep(.1,2.6,d)); c=mix(c,S(.07,.33,.72),smoothstep(2.4,7.5,d));
          // light net on the shallows
          float net=vn(q*2.3+vec2(uTime*.2,0.))*vn(q*2.9-vec2(0.,uTime*.17)); c+=S(.55,1.,.9)*smoothstep(.28,.5,net)*.22*smoothstep(${pool ? '9.,8.' : '3.5,.4'},d);
          // foam: a crisp band on the rock, then two thin rings that travel outward and fade
          float dw=d0+(vn(q*2.2+vec2(uTime*.25,3.))-.5)*.35, foam=${pool ? '0.' : 'smoothstep(.2,.15,dw)'};
          for(int k=0;k<2;k++){ float ph=fract(uTime*.11+float(k)*.5), r=.25+ph*1.7;
            foam=max(foam,smoothstep(.075,.045,abs(dw-r))*(1.-ph)*smoothstep(.0,.15,ph)*step(.32,vn(q*1.3+float(k)*9.))${pool ? '*0.' : ''}); }
          float glint=smoothstep(.6,.64,vn(q*vec2(2.2,5.)+vec2(uTime*.25,0.))*vn(q*vec2(3.1,6.)-vec2(uTime*.2,1.)))*${pool ? '.8' : 'smoothstep(1.5,6.,d)'};
          c=mix(c,S(.80,.98,.96),glint*.5); c*=mix(.72,1.,smoothstep(.0,.9,d0)); c=mix(c,vec3(1.),foam*.92);${pool ? ' float rp=fract(uTime*.2+h21(floor(vW.xz*.4))); c=mix(c,S(.86,1.,.98),.55*smoothstep(.05,.02,abs(length(vL)-rp*.8))*(1.-rp)*smoothstep(0.,.1,rp));' : ''}
          c*=cloudShade(q,uTime); c=haze(c,vW,cameraPosition);
          gl_FragColor=vec4(c,${pool ? '.82' : '1.'}); }`,
    });
  const sea = new THREE.Mesh(
    new THREE.PlaneGeometry(900, 900).rotateX(-Math.PI / 2),
    waterMaterial(false),
  );
  sea.position.y = -0.9;
  scene.add(sea);
  const hexGeo = new THREE.CircleGeometry(1, 6, Math.PI / 6).rotateX(-Math.PI / 2);
  const poolMat = waterMaterial(true);

  // ---- game feedback: move range, hover, attack or heal target, selection. One instanced mesh, one shader.
  const markGeo = instanced(hexGeo);
  const markStyle = new THREE.InstancedBufferAttribute(new Float32Array(MAX_MARKS * 4), 4);
  markGeo.setAttribute('aStyle', markStyle);
  const markAge = new THREE.InstancedBufferAttribute(new Float32Array(MAX_MARKS), 1);
  markGeo.setAttribute('aAge', markAge);
  const marks = new THREE.InstancedMesh(
    markGeo,
    new THREE.ShaderMaterial({
      transparent: true,
      depthWrite: false,
      uniforms: { uTime: shared.uTime, uHoverAt: shared.uHoverAt },
      vertexShader: /* glsl */ `attribute vec4 aStyle; attribute float aAge; varying vec4 vS; varying float vK; varying vec2 vP; varying vec3 vW;
        void main(){ vS=aStyle; vK=aAge; vP=position.xz; vec4 w=modelMatrix*instanceMatrix*vec4(position,1.); vW=w.xyz; gl_Position=projectionMatrix*viewMatrix*w; }`,
      fragmentShader: /* glsl */ `uniform float uTime,uHoverAt; varying vec4 vS; varying float vK; varying vec2 vP; varying vec3 vW;
        float hexD(vec2 p){ p=abs(p); return max(p.x,p.x*.5+p.y*.8660254); }
        void main(){ float e=hexD(vP)/.866, r=length(vP), ang=atan(vP.y,vP.x), aa=fwidth(e)*1.2, ar=fwidth(r)*1.2; vec3 col=vS.rgb, ink=${MARK_INK_GLSL}; vec4 o=vec4(0.);
          #define BAND(x,a,b,w) (smoothstep(a-w,a+w,x)*(1.-smoothstep(b-w,b+w,x)))
          if(vS.a<1.5){ bool atk=vS.a>.5;                                   // move range, or attack target
            float pulse=.5+.5*sin(uTime*2.8-(vW.x+vW.z)*.55);
            vec2 g=mat2(.7071,-.7071,.7071,.7071)*vP*7.; float dots=1.-smoothstep(-.03,.03,length(fract(g)-.5)-(.02+.36*smoothstep(.25,.85,e)));
            o=vec4(col,(atk?.42:.14)+.5*dots*smoothstep(.2,.7,e));
            float dash=atk?step(.4,fract(ang/6.2832*12.+uTime*.3)):1.;
            o=mix(o,vec4(ink,1.),BAND(e,.71,.955,aa));
            o=mix(o,vec4(mix(col,vec3(1.),(atk?.0:.35)*pulse)*(atk?.85+.3*pulse:1.),1.),BAND(e,.755,.91,aa)*dash);
          } else if(vS.a<2.5){                                               // hover
            float age=uTime-uHoverAt; e/=1.+.16*exp(-age*9.)*cos(age*24.);      // pops when the pointer enters a hex
            o=vec4(1.,1.,1.,.2); o=mix(o,vec4(ink,1.),BAND(e,.60,.80,aa)); o=mix(o,vec4(1.),BAND(e,.64,.76,aa));
          o=mix(o,vec4(1.),BAND(e,.925,.985,aa));                           // outer line, visible around a figure's base
          } else if(vS.a<3.5){                                               // selected figure: lit floor, a ring that spreads out, and a broad turning ring
            float notch=step(.14,fract(ang/6.2832*6.-uTime*.18)), glow=.5+.5*sin(uTime*4.), wave=fract(uTime*.75);
            o=vec4(col,(.22+.12*glow)*(1.-smoothstep(.45,.66,r)));
            o=mix(o,vec4(mix(col,vec3(1.),.5),1.),BAND(r,.34+.5*wave,.40+.5*wave,ar)*(1.-wave)*.85);
            o=mix(o,vec4(ink,1.),BAND(r,.60,.866,ar)*notch); o=mix(o,vec4(mix(col,vec3(1.),.4*glow)*1.2,1.),BAND(r,.645,.83,ar)*notch);
          } else if(vS.a<4.5){                                               // the partner's pointer: a ring of dashes in the hero's color, turning
            float dash=step(.42,fract(ang/6.2832*9.-uTime*.35));
            o=vec4(col,.16);
            o=mix(o,vec4(ink,1.),BAND(e,.68,.94,aa)*dash); o=mix(o,vec4(mix(col,vec3(1.),.3),1.),BAND(e,.72,.90,aa)*dash);
          } else {                                                           // a ping, k through its life, on a mark ${PING_REACH} hexes wide: the whole hex glows, pulsing, inside a thick bright outline, and rings spread past it, then it fades
            float k=vK, fade=1.-smoothstep(${PING_FADE},1.,k), pulse=.5+.5*sin(uTime*7.), w=fract(k*4.), h=e*${PING_REACH}, ha=aa*${PING_REACH};
            vec3 hc=pow(col,vec3(2.2)), glow=hc*(1.6+1.4*pulse)+.08;          // the hero's color, linear, and brighter than the scene so it glows
            o=vec4(hc*(1.+.5*pulse),(.68+.2*pulse)*(1.-smoothstep(.985-ha,.985+ha,h)));
            o=mix(o,vec4(ink,1.),BAND(h,.70,1.06,ha)); o=mix(o,vec4(glow,1.),BAND(h,.76,1.,ha));
            float ring=.72+.28*w, a=(1.-w)*(1.-w); o=mix(o,vec4(ink,1.),BAND(r,ring-.06,ring+.06,ar)*a); o=mix(o,vec4(glow,1.),BAND(r,ring-.035,ring+.035,ar)*a);
            o.a*=fade;
          }
          if(o.a<.01) discard; gl_FragColor=o; }`,
    }),
    MAX_MARKS,
  );
  marks.frustumCulled = false;
  marks.renderOrder = 5;
  scene.add(marks);

  // ---- life: petals on the wind and gulls over the sea, both animated entirely in the vertex shader
  function drifters(
    count: number,
    geo: THREE.BufferGeometry,
    vertexShader: string,
    fragmentShader: string,
  ) {
    const g = instanced(geo);
    const seed = new Float32Array(count * 4);
    for (let i = 0; i < seed.length; i++) seed[i] = hash(i, 3, 21);
    g.setAttribute('aSeed', new THREE.InstancedBufferAttribute(seed, 4));
    g.instanceCount = count;
    const m = new THREE.Mesh(
      g,
      new THREE.ShaderMaterial({
        side: THREE.DoubleSide,
        uniforms: { uTime: shared.uTime },
        vertexShader,
        fragmentShader,
      }),
    );
    m.frustumCulled = false;
    scene.add(m);
  }
  drifters(
    40,
    new THREE.PlaneGeometry(0.13, 0.08),
    /* glsl */ `attribute vec4 aSeed; uniform float uTime; varying vec3 vC;
      void main(){ float t=uTime*(.9+aSeed.w*.8)+aSeed.x*40., u=fract(t/34.); vec3 c=vec3(u*34.-17., .7+aSeed.z*2.6+sin(t*1.1+aSeed.y*9.)*.35, aSeed.y*24.-12.+sin(t*.6+aSeed.z*6.)*1.4);
        float a=t*2.6+aSeed.z*6., b=t*1.7; vec3 p=position; p.xy=mat2(cos(a),-sin(a),sin(a),cos(a))*p.xy; p.yz=mat2(cos(b),-sin(b),sin(b),cos(b))*p.yz;
        p*=smoothstep(0.,.08,u)*smoothstep(1.,.92,u); vC=aSeed.w>.35?vec3(1.,.2,.55):vec3(1.,.9,.8);
        gl_Position=projectionMatrix*viewMatrix*vec4(c+p,1.); }`,
    'varying vec3 vC; void main(){ gl_FragColor=vec4(vC,1.); }',
  );
  const wing = gullWing();
  drifters(
    5,
    wing,
    /* glsl */ `attribute vec4 aSeed; uniform float uTime; varying float vT;
      void main(){ float side=aSeed.x>.5?1.:-1.; vec2 home=vec2(side*(15.+aSeed.y*5.),aSeed.z*22.-13.); float R=2.5+aSeed.w*2.5, a=uTime*(.35+aSeed.y*.2)*side+aSeed.z*6.;
        vec3 p=position; vT=abs(p.x); p.y+=vT*sin(uTime*7.+aSeed.w*6.)*.45; float h=a+1.5708*side+1.5708; p.xz=mat2(cos(h),sin(h),-sin(h),cos(h))*p.xz;
        gl_Position=projectionMatrix*viewMatrix*vec4(vec3(home.x+cos(a)*R,2.2+aSeed.w*1.5,home.y+sin(a)*R)+p,1.); }`,
    'varying float vT; void main(){ gl_FragColor=vec4(mix(vec3(1.),vec3(.05,.05,.12),step(.6,vT)),1.); }',
  );

  // The Four Winds: two pale arcs that circle Evadne.
  const wisps = new THREE.Group();
  for (let i = 0; i < 2; i++) {
    const arc = new THREE.Mesh(
      new THREE.TorusGeometry(0.8 + i * 0.1, 0.018, 5, 20, 1.5 - i * 0.3).rotateX(Math.PI / 2),
      new THREE.MeshBasicMaterial({
        color: new THREE.Color(1.6, 2.2, 2.3),
        transparent: true,
        opacity: 0.6,
      }),
    );
    arc.position.y = 0.7 + i * 0.9;
    wisps.add(arc);
  }
  wisps.scale.setScalar(MINI + 0.06);
  scene.add(wisps);

  // ---- post: soft glow, then a light print finish. The finish adds the glow, maps the picture's tones and puts it in the
  // display's color space as it draws it to the canvas, so only the scene and the finish cover every pixel.
  const composer = new EffectComposer(
    renderer,
    new THREE.WebGLRenderTarget(1, 1, {
      type: THREE.HalfFloatType,
      // Each battle sets the sample count for its display (createBoard).
      samples: 2,
    }),
  );
  const bloom = new GlowPass(new THREE.Vector2(1, 1), 0.12, 0.5, 1.1);
  const finish = new ShaderPass({
    uniforms: { tDiffuse: { value: null }, tGlow: { value: null }, uGlow: { value: 1 } },
    vertexShader: 'varying vec2 vUv; void main(){ vUv=uv; gl_Position=vec4(position.xy,0.,1.); }',
    // The renderer defines toneMapping() and linearToOutputTexel() for a material drawn to the canvas, from its tone
    // mapping and output color space.
    fragmentShader: /* glsl */ `uniform sampler2D tDiffuse, tGlow; uniform float uGlow; varying vec2 vUv;
      // The glow is far wider than the blur, so it is read once, at the pixel itself.
      vec3 glow;
      vec3 shown(vec2 uv){ return linearToOutputTexel(vec4(toneMapping(texture2D(tDiffuse,uv).rgb+glow),1.)).rgb; }
      void main(){ glow=uGlow*texture2D(tGlow,vUv).rgb; vec3 c=shown(vUv);
        // Shallow focus, as in a photo of a miniature: the far and near edges of the picture go soft.
        vec2 res=vec2(textureSize(tDiffuse,0));
        float blur=(smoothstep(.74,1.,vUv.y)+smoothstep(.2,0.,vUv.y))*res.y*.0032;
        if(blur>.3){ vec3 s=c; for(int i=0;i<12;i++){ float a=float(i)*2.4, r=sqrt(float(i)+.5)*.29*blur; s+=shown(vUv+vec2(cos(a),sin(a))*r/res); } c=s/13.; }
        float l=dot(c,vec3(.3,.59,.11)); c=mix(vec3(l),c,1.14);
        vec2 d=vUv-.5; c*=1.-.2*smoothstep(.45,.95,length(d));
        c+=(fract(sin(dot(gl_FragCoord.xy,vec2(12.9,78.2)))*43758.5)-.5)*.016;
        gl_FragColor=vec4(c,1.); }`,
  }) as FinishPass;
  // Set after the pass is made: it copies its uniforms, and a render target's texture cannot be copied.
  finish.uniforms.tGlow.value = bloom.glow;
  composer.addPass(new RenderPass(scene, camera));
  composer.addPass(bloom);
  composer.addPass(finish);

  const arrowTex = arrowTexture('#ffffff');
  // Base materials by owner color, shared by all pieces of that color.
  const baseMats = new Map<string, THREE.ShaderMaterial>();

  // Comic impact star, drawn once.
  const burstTex = (() => {
    const cv = Object.assign(document.createElement('canvas'), { width: 256, height: 256 });
    const g = cv.getContext('2d')!;
    const star = (r0: number, r1: number, fill: string) => {
      g.beginPath();
      for (let i = 0; i < 24; i++) {
        const a = (i / 24) * Math.PI * 2,
          r = i % 2 ? r0 : r1 * (0.82 + 0.18 * hash(i, 2, 31));
        g.lineTo(128 + Math.cos(a) * r, 128 + Math.sin(a) * r);
      }
      g.closePath();
      g.fillStyle = fill;
      g.fill();
    };
    star(66, 126, '#17162f');
    star(58, 112, '#ffc83d');
    star(36, 78, '#fff0c9');
    const tex = new THREE.CanvasTexture(cv);
    tex.colorSpace = THREE.SRGBColorSpace;
    return tex;
  })();
  // A ping's outline: the pinged hex's edge as a thick band in the hero's color inside a band of ink, drawn over the
  // terrain and the figure's base, so the hex shows whole whatever stands on it. Each ping draws copies with its own
  // color and fade.
  const pingRing = (inner: number, outer: number) =>
    new THREE.RingGeometry(inner, outer, 6, 1, Math.PI / 6).rotateX(-Math.PI / 2);
  const pingInkGeo = pingRing(0.74, 1.04);
  const pingBandGeo = pingRing(0.8, 0.98);
  const pingRingMat = new THREE.MeshBasicMaterial({
    transparent: true,
    depthTest: false,
    depthWrite: false,
  });
  // A ping's trail: marching dashes on the ground in the hero's color, from the hero who pinged to the pinged hex.
  // The quad is one unit long along x; each ping's copy is stretched between the two hexes.
  const pingTrailGeo = new THREE.PlaneGeometry(1, 1).rotateX(-Math.PI / 2);
  const pingTrailMat = shaderOf({
    transparent: true,
    depthWrite: false,
    uniforms: {
      uTime: shared.uTime,
      uColor: { value: new THREE.Color() },
      uFade: { value: 1 },
      uLen: { value: 1 },
    },
    vertexShader:
      'varying vec2 vU; void main(){ vU=uv; gl_Position=projectionMatrix*modelViewMatrix*vec4(position,1.); }',
    fragmentShader: /* glsl */ `uniform float uTime,uFade,uLen; uniform vec3 uColor; varying vec2 vU;
      void main(){ float d=vU.x*uLen, dash=step(.42,fract(d/.55-uTime*1.8)), across=abs(vU.y-.5)*2.;
        vec3 ink=${MARK_INK_GLSL}, c=across>.55?ink:uColor*1.8;
        float ends=smoothstep(0.,.25,d)*smoothstep(0.,.25,uLen-d);
        if(dash*ends<.5) discard; gl_FragColor=vec4(c,uFade); }`,
  });
  const ballGeo = new THREE.SphereGeometry(0.11, 12, 8);
  const ballMat = new THREE.MeshBasicMaterial({ color: new THREE.Color(3, 2, 0.5) });
  return {
    ...palette,
    camera,
    inked,
    clouds,
    boat,
    distTex,
    distData,
    hexGeo,
    poolMat,
    marks,
    markStyle,
    markAge,
    wisps,
    composer,
    bloom,
    finish,
    // How much of the display's resolution battles draw (createBoard).
    renderScale: new RenderScale(),
    arrowTex,
    baseMats,
    burstTex,
    ballGeo,
    ballMat,
    pingInkGeo,
    pingBandGeo,
    pingRingMat,
    pingTrailGeo,
    pingTrailMat,
    // The battle's view that shows the kit now, if any (createBoard).
    shownBoard: null as StageView | null,
  };
}

/**
 * Adds one instanced mesh for a list of scenery pieces and, if asked, its ink outline. Returns both, the outline null
 * without ink, and both null for an empty list.
 */
export function place(
  k: Palette,
  name: string,
  list: readonly Placed[],
  { ink = 'thick', shadow = true, mat = 'paint', to = k.scene }: PlaceOptions = {},
): { mesh: THREE.InstancedMesh | null; hull: THREE.InstancedMesh | null } {
  if (!list.length) return { mesh: null, hull: null };
  const mesh = new THREE.InstancedMesh(k.G[name], k.MAT[mat], list.length);
  const col = new THREE.Color();
  list.forEach((p, i) => {
    dummy.position.set(p.x, p.y ?? 0, p.z);
    dummy.rotation.set(0, p.ry ?? 0, 0);
    dummy.scale.setScalar(p.s ?? 1);
    dummy.updateMatrix();
    mesh.setMatrixAt(i, dummy.matrix);
    mesh.setColorAt(i, col.setRGB(...(p.color ?? ([1, 1, 1] as const))));
  });
  mesh.castShadow = shadow;
  mesh.receiveShadow = true;
  mesh.frustumCulled = false;
  to.add(mesh);
  let hull = null;
  if (ink) {
    hull = new THREE.InstancedMesh(k.G[name], k.INK[ink], list.length);
    hull.instanceMatrix = mesh.instanceMatrix;
    hull.frustumCulled = false;
    to.add(hull);
  }
  return { mesh, hull };
}

/** Sets the marks on hexes, up to MAX_MARKS of them. */
export function drawMarks(k: Kit, list: readonly Mark[]): void {
  const { marks, markStyle, markAge } = k;
  marks.count = Math.min(list.length, MAX_MARKS);
  for (let i = 0; i < marks.count; i++) {
    const m = list[i]!;
    const { c, lift = 0, age = 0, size = 1 } = m;
    dummy.position.set(c.x, c.y + 0.03 + lift, c.z);
    dummy.rotation.set(0, 0, 0);
    dummy.scale.setScalar(0.976 * size);
    dummy.updateMatrix();
    marks.setMatrixAt(i, dummy.matrix);
    const [r, g, b] = m.rgb === undefined ? COLOR[m.mode] : m.rgb;
    markStyle.setXYZW(i, r, g, b, MODE[m.mode]);
    markAge.setX(i, age);
  }
  marks.instanceMatrix.needsUpdate = markStyle.needsUpdate = markAge.needsUpdate = true;
}

/**
 * Compiles every shader program the board draws with, in parallel where the browser can and a few programs at a time,
 * so the page keeps drawing meanwhile: the scenery and the pieces for the render target the scene is drawn into, the
 * post-processing passes for the targets they draw into, and the shadows' depth programs. A sample of each kind of
 * thing a battle adds is made for this. Its materials are never disposed, so its programs stay alive between battles,
 * when nothing uses them.
 */
async function warm(k: Kit): Promise<void> {
  const stage = getStage();
  const { renderer } = stage;
  const sample = (name: string, opts: PlaceOptions) => {
    const { mesh, hull } = place(k, name, [{ x: 0, z: 0 }], { ...opts, to: new THREE.Group() });
    return [mesh, hull].filter((m): m is THREE.InstancedMesh => m !== null);
  };
  await loadStandees();
  const d = STANDEE.guard as LoadedStandee;
  const { mesh: piece } = buildStandee(d, plasticMaterial(d.rim, true));
  piece.add(new THREE.Mesh(baseGeo, k.INK.piece), new THREE.Mesh(clipGeo, k.INK.pieceThin));
  const ball = new THREE.Mesh(k.ballGeo, k.ballMat);
  ball.add(new THREE.Mesh(k.ballGeo, k.INK.thick));
  // The shadows' depth programs. The renderer draws each caster with a depth material: the card's die-cut one, or its
  // own plain one, of which the instanced scenery and the bases each need a program.
  const depth = new THREE.MeshDepthMaterial({ side: THREE.BackSide });
  const caster = new THREE.InstancedMesh(k.G.ruinA, depth, 1);
  caster.setColorAt(0, new THREE.Color());
  // The passes draw full-screen quads into render targets, and the finish to the canvas.
  // The composer's quads have no normals, which counts in a program's key.
  const quad = new THREE.PlaneGeometry(2, 2).deleteAttribute('normal');
  const passes = [
    k.bloom.materialHighPassFilter,
    ...k.bloom.separableBlurMaterials,
    k.bloom.compositeMaterial,
  ].map((m) => new THREE.Mesh(quad, m));
  // What each group compiles, with the lights it draws with, and the target it draws into: scenery and pieces with the
  // scene's lights into the composer's target, and the passes alone.
  const read = k.composer.readBuffer;
  const lit = (objs: THREE.Object3D[]) => ({
    chunk: new THREE.Scene().add(...objs),
    lights: k.scene,
    target: read,
  });
  const pass = (objs: THREE.Object3D[], target: THREE.WebGLRenderTarget | null) => ({
    chunk: new THREE.Scene().add(...objs),
    lights: null,
    target,
  });
  const groups = [
    { chunk: k.scene, lights: k.scene, target: read },
    lit(sample('tileA', { ink: false, mat: 'tile', shadow: false })),
    lit([...sample('olive', { ink: 'tree', mat: 'tree' }), ...sample('ruinA', {})]),
    lit([
      ...sample('tuft', { ink: false, mat: 'grass', shadow: false }),
      ...sample('searock', { ink: 'thin' }),
      new THREE.Mesh(k.hexGeo, k.poolMat),
    ]),
    lit([piece, new THREE.Mesh(shadowPoolGeo, shadowPoolMat)]),
    lit([
      new THREE.Sprite(new THREE.SpriteMaterial({ map: k.arrowTex })),
      new THREE.Sprite(
        new THREE.SpriteMaterial({ map: k.burstTex, depthTest: false, transparent: true }),
      ),
      ball,
    ]),
    lit([
      new THREE.Mesh(k.pingInkGeo, k.pingRingMat),
      new THREE.Mesh(k.pingTrailGeo, k.pingTrailMat),
    ]),
    lit([new THREE.Mesh(d.geo, d.depth), new THREE.Mesh(baseGeo, depth), caster]),
    pass(passes.slice(0, 4), read),
    pass(passes.slice(4), read),
    pass([new THREE.Mesh(quad, k.finish.material)], null),
  ];
  const nextTask = () => new Promise((res) => setTimeout(res, 0));
  for (const { chunk, lights, target } of groups) {
    // Each group is prepared in a task of its own, so no one task prepares many programs. A view's frame sets the
    // render target back before it draws (stage.use).
    await nextTask();
    stage.use(SETTINGS);
    renderer.setRenderTarget(target);
    await renderer.compileAsync(chunk, k.camera, lights);
    // A program's first use waits for the browser to finish linking it and reads its uniforms: done here, one program
    // to a task, instead of in the battle's first frame.
    const programs = new Set<THREE.WebGLProgram>();
    chunk.traverse((o) => {
      const material = (o as Partial<THREE.Mesh>).material;
      if (!material) return;
      const props = renderer.properties.get(material) as {
        programs?: Map<string, THREE.WebGLProgram>;
      };
      for (const program of props.programs?.values() ?? []) programs.add(program);
    });
    for (const program of programs) {
      await nextTask();
      program.getUniforms();
      program.getAttributes();
    }
  }
}
