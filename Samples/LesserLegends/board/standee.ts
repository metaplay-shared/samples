// Game pieces in Lesser Legends' character style: die-cut cardboard standees clipped into glossy plastic bases.
// The board stands them on the island, and the home screen's hero showcase turns one on a stand.
import * as THREE from 'three';
import { loadPicture } from './assets.ts';
import { shaderOf } from './paint.ts';
import { INK_RGB, SUN_GLSL } from './style.ts';

// Pieces are keyed by the figure's art key: board/standees/<art>.webp, from tools/standees.py. Its alpha has three levels: the printed art, a band
// printed in the owner's color, and an outer ink line. The picture's bottom edge is the card's foot, and the
// clip covers the cardboard tab above it. h is the picture's height in base units. tools/standees.py stands the figure's
// feet over the middle of the base, so the rest of a figure in motion leans off it. head is where the figure's head
// is across the picture, as a share of its width, for the arrow over the piece. rim is the hero's color: its base, its
// marks on the board, and its sails, card and flags on the Sea Chart. chart, where given, is the hero's color on the
// Sea Chart instead: Evadne's is a darker, bluer magenta than her rim, picked by eye for the chart's sunlit paint.
/**
 * A standee picture's entry: its height in base units, where its head is across it, and the hero's colors. loadStandee
 * adds the picture (map), its width (w), the card's shape (geo) and its die-cut shadow (depth).
 */
export interface Standee {
  h: number;
  head: number;
  rim: string;
  chart?: string;
  map?: THREE.Texture;
  w?: number;
  geo?: THREE.BufferGeometry;
  depth?: THREE.ShaderMaterial;
}
/** A standee once loadStandee has loaded it. */
export type LoadedStandee = Standee & Required<Pick<Standee, 'map' | 'w' | 'geo' | 'depth'>>;

export const STANDEE: Record<string, Standee> = {
  thessa: { h: 3.19, head: 0.55, rim: '#3156c8' },
  evadne: { h: 3.55, head: 0.72, rim: '#d23fc8', chart: '#c43bc4' },
  guard: { h: 3.4, head: 0.45, rim: '#e0601f' },
  slinger: { h: 3.09, head: 0.44, rim: '#e0601f' },
};
const CARD_VERTEX = `varying vec2 vUv; void main(){ vUv=uv; gl_Position=projectionMatrix*modelViewMatrix*vec4(position,1.); }`;
// Alpha thresholds between the levels: outside, outer ink line, color band, art.
export const CUT = '.16',
  BAND = '.47',
  ART = '.82';
const loading = new Map<string, Promise<LoadedStandee>>();
/**
 * Loads one standee's picture once per page, and builds what every piece with that picture shares: the card's
 * shape and its die-cut shadow. The textures stay loaded for the life of the page.
 */
export function loadStandee(art: string): Promise<LoadedStandee> {
  if (!loading.has(art))
    loading.set(
      art,
      (async () => {
        const d = STANDEE[art]!;
        const picture = await loadPicture(new URL(`./standees/${art}.webp`, import.meta.url).href);
        const map = new THREE.Texture(picture);
        map.colorSpace = THREE.SRGBColorSpace;
        map.anisotropy = 8;
        map.needsUpdate = true;
        const w = (d.h * picture.width) / picture.height;
        d.map = map;
        d.w = w;
        d.geo = new THREE.PlaneGeometry(w, d.h).translate(0, d.h / 2, 0);
        d.depth = new THREE.ShaderMaterial({
          uniforms: { map: { value: map } },
          side: THREE.DoubleSide,
          vertexShader: CARD_VERTEX,
          fragmentShader: `uniform sampler2D map; varying vec2 vUv; void main(){ if(texture2D(map,vUv).a<${CUT}) discard; gl_FragColor=vec4(1.); }`,
        });
        return d as LoadedStandee;
      })(),
    );
  // A load that fails is tried again the next time.
  const load = loading.get(art)!;
  load.catch(() => loading.delete(art));
  return load;
}

/** Loads the standees' pictures: the given art keys', or every one for the board, which can show any of them. */
export function loadStandees(
  arts: readonly string[] = Object.keys(STANDEE),
): Promise<LoadedStandee[]> {
  return Promise.all(arts.map(loadStandee));
}
// Cardboard #c9b594, in linear color like everything these shaders write.
export const CARD_RGB = '.584,.462,.296';
export const WHITE = new THREE.Color(1, 1, 1);
// A piece that covers the piece in focus turns into a printed dot screen you can see through.
const FADE = /* glsl */ `vec2 g=fract(gl_FragCoord.xy*mat2(.7071,-.7071,.7071,.7071)/7.)-.5;
  if(uFade>.01&&length(g)<uFade*.44&&vUv.y>.12) discard;`;
// The printed card: art, then the band in the owner's color, then the ink line. Its back is plain cardboard.
export const cardMaterial = (d: LoadedStandee) =>
  shaderOf({
    uniforms: {
      map: { value: d.map },
      uBand: { value: new THREE.Color() },
      uFlash: { value: 0 },
      uFade: { value: 0 },
      uShine: { value: -1 },
    },
    side: THREE.DoubleSide,
    vertexShader: CARD_VERTEX,
    fragmentShader: `uniform sampler2D map; uniform vec3 uBand; uniform float uFlash,uFade,uShine; varying vec2 vUv;
      void main(){
        vec4 t=texture2D(map,vUv); if(t.a<${CUT}) discard;
        ${FADE}
        vec3 c=vec3(${CARD_RGB});
        if(gl_FrontFacing){
          // The art is printed a little richer than the board so the piece is the most saturated thing on it.
          vec3 art=t.rgb*(.96+.1*vUv.y); float l=dot(art,vec3(.3,.59,.11)); art=max(mix(vec3(l),art,1.2),0.);
          c=t.a>${ART}?art:t.a>${BAND}?uBand:vec3(${INK_RGB});
          // Laminated card: a band of light sweeps across now and then.
          float d=vUv.x*.55+vUv.y-uShine; c+=vec3(1.,.96,.85)*(smoothstep(.07,0.,abs(d))*.5+smoothstep(.16,0.,abs(d+.12))*.12);
        }
        gl_FragColor=vec4(mix(c,vec3(1.),uFlash),1.);
        #include <tonemapping_fragment>
        #include <colorspace_fragment>
      }`,
  });
// The cardboard layers behind the art, in the die-cut shape.
export const edgeMaterial = (d: LoadedStandee) =>
  shaderOf({
    uniforms: { map: { value: d.map }, uFade: { value: 0 } },
    side: THREE.DoubleSide,
    vertexShader: CARD_VERTEX,
    fragmentShader: `uniform sampler2D map; uniform float uFade; varying vec2 vUv;
      void main(){ if(texture2D(map,vUv).a<${CUT}) discard; ${FADE}
        gl_FragColor=vec4(${CARD_RGB},1.);
        #include <tonemapping_fragment>
        #include <colorspace_fragment>
      }`,
  });
// Glossy plastic in two light bands, with a crisp highlight and a bright rim facing the camera.
// `inlay` adds a gold ring around the top face, as on a collector's base.
export const plasticMaterial = (color: THREE.ColorRepresentation, inlay = false) =>
  new THREE.ShaderMaterial({
    uniforms: { uColor: { value: new THREE.Color(color) } },
    vertexShader: /* glsl */ `varying vec3 vN,vW,vL; void main(){ vL=position; vN=normalize(mat3(modelMatrix)*normal); vec4 w=modelMatrix*vec4(position,1.); vW=w.xyz; gl_Position=projectionMatrix*viewMatrix*w; }`,
    fragmentShader: /* glsl */ `uniform vec3 uColor; varying vec3 vN,vW,vL;
      void main(){ vec3 n=normalize(vN), v=normalize(cameraPosition-vW), s=${SUN_GLSL}; vec3 base=uColor;
        ${inlay ? 'float rr=length(vL.xz), aa=fwidth(rr); if(vL.y>.2) base=mix(base,vec3(1.,.66,.16),smoothstep(.035+aa,.035-aa,abs(rr-.62)));' : ''}
        float l=dot(n,s); vec3 c=mix(base*vec3(.38,.42,.85),base*1.08,smoothstep(.1,.2,l));
        c=mix(c,uColor*1.35+.08,smoothstep(.55,.75,1.-dot(n,v))*.55);
        float sp=dot(n,normalize(s+v)); c=mix(c,vec3(1.,.97,.9),smoothstep(.965,.975,sp)*.9);
        gl_FragColor=vec4(c,1.);
        #include <tonemapping_fragment>
        #include <colorspace_fragment>
      }`,
  });
// A chunky bevelled base, the clip on top that holds the card, and a soft shadow pool on the ground
// that lifts the piece off the paving.
export const baseGeo = new THREE.LatheGeometry(
  [
    [0, 0],
    [0.8, 0],
    [0.84, 0.03],
    [0.84, 0.13],
    [0.8, 0.19],
    [0.74, 0.215],
    [0.5, 0.22],
    [0, 0.22],
  ].map(([x, y]) => new THREE.Vector2(x, y)),
  48,
);
export const clipGeo = new THREE.CapsuleGeometry(0.21, 0.78, 6, 20)
  .rotateZ(Math.PI / 2)
  .scale(1, 1, 0.7)
  .translate(0, 0.19, 0);
export const clipMat = plasticMaterial('#2a2650');
export const shadowPoolGeo = new THREE.CircleGeometry(1, 40).rotateX(-Math.PI / 2);
export const shadowPoolMat = new THREE.ShaderMaterial({
  transparent: true,
  depthWrite: false,
  vertexShader:
    'varying vec2 vP; void main(){ vP=position.xz; gl_Position=projectionMatrix*modelViewMatrix*vec4(position,1.); }',
  fragmentShader:
    'varying vec2 vP; void main(){ float r=length(vP); gl_FragColor=vec4(.04,.03,.2,.62*pow(1.-smoothstep(.45,1.,r),.7)); }',
});
// Height of the hinge, where the clip sits on the base.
export const CLIP_Y = 0.2;

/**
 * Builds one game piece: a base in `baseMat`, a clip, and the card with its cardboard layers. Returns the parts the
 * caller moves: `mesh` (the whole piece), `hinge` (leans the card and clip back), `flipper` (turns or drops the card),
 * `card` (the card's mesh) and `edge` (the cardboard layers' material). The card's and the edge's materials belong to
 * this piece; the caller disposes them.
 */
export function buildStandee(d: LoadedStandee, baseMat: THREE.Material) {
  const mesh = new THREE.Group();
  mesh.rotation.order = 'YXZ';
  const base = new THREE.Mesh(baseGeo, baseMat);
  base.castShadow = true;
  mesh.add(base);
  const card = new THREE.Mesh(d.geo, cardMaterial(d));
  card.castShadow = true;
  // The shadow has the die-cut shape, not the shape of the whole card.
  card.customDepthMaterial = d.depth;
  // Layers behind the art give the card the thickness of real cardboard.
  const edge = edgeMaterial(d);
  const flipper = new THREE.Group();
  flipper.add(card);
  for (let i = 1; i <= 4; i++) {
    const layer = new THREE.Mesh(d.geo, edge);
    layer.position.z = -0.025 * i;
    flipper.add(layer);
  }
  const hinge = new THREE.Group();
  hinge.position.y = CLIP_Y;
  hinge.add(flipper, new THREE.Mesh(clipGeo, clipMat));
  mesh.add(hinge);
  return { mesh, hinge, flipper, card, edge };
}
