// The painted look the board and the sea chart share: the painted material with comic light,
// the ink outline, the clouds, and the shader pieces they are built from.
import * as THREE from 'three';
import { INK_RGB, SUN_GLSL } from './style.ts';

export const SUN_I = 3.0;

/** A shader material whose uniforms are known by name. */
export type ShaderOf<U> = THREE.ShaderMaterial & { uniforms: U };
/** A shader material, typed by the uniforms it is made with. */
export const shaderOf = <U extends Record<string, THREE.IUniform>>(
  params: THREE.ShaderMaterialParameters & { uniforms: U },
): ShaderOf<U> => new THREE.ShaderMaterial(params) as ShaderOf<U>;
/** Uniforms every material of one scene shares. */
export interface SceneUniforms {
  uTime: { value: number };
  uTone: { value: number };
  uRes: { value: number };
  uHoverAt: { value: number };
  uPieces: { value: THREE.Vector4[] };
}
// Uniforms every material of one scene shares, at the given tone. The board uses `shared`; the sea chart makes its own,
// so the two can be alive at once without moving each other's clocks.
export const sceneUniforms = (tone = 1): SceneUniforms => ({
  uTime: { value: 0 },
  uTone: { value: tone },
  uRes: { value: 900 },
  uHoverAt: { value: -9 },
  // Middle of each living game piece (w = 1), so scenery in front of a piece can open a window to it.
  uPieces: { value: Array.from({ length: 8 }, () => new THREE.Vector4()) },
});
export const shared = sceneUniforms();
/** A texture of an arrow that points down, in `fill` with an ink outline: the mark over a player's own piece or ship. */
export function arrowTexture(fill: string): THREE.CanvasTexture {
  const cv = Object.assign(document.createElement('canvas'), { width: 96, height: 96 });
  const g = cv.getContext('2d')!;
  g.beginPath();
  for (const [x, y] of [
    [14, 20],
    [82, 20],
    [48, 80],
  ] as const)
    g.lineTo(x, y);
  g.closePath();
  g.lineJoin = 'round';
  g.lineWidth = 16;
  g.strokeStyle = '#17162f';
  g.stroke();
  g.fillStyle = fill;
  g.fill();
  const tex = new THREE.CanvasTexture(cv);
  tex.colorSpace = THREE.SRGBColorSpace;
  return tex;
}

/** A gull as two triangles, one for each wing, which the gulls' shaders flap. */
export function gullWing(): THREE.BufferGeometry {
  const wing = new THREE.BufferGeometry();
  wing.setAttribute(
    'position',
    new THREE.Float32BufferAttribute(
      [0, 0, 0.14, 0, 0, -0.2, -0.75, 0, -0.05, 0, 0, 0.14, 0.75, 0, -0.05, 0, 0, -0.2],
      3,
    ),
  );
  return wing;
}

/**
 * How far a card standing at `target` hinges back to face the camera, so its art is not foreshortened: a lot when the
 * camera is high, hardly at all when it is low. In radians, negative.
 */
export function cardLean(camera: THREE.Camera, target: THREE.Vector3): number {
  const rise = Math.asin(
    THREE.MathUtils.clamp(
      (camera.position.y - target.y) / camera.position.distanceTo(target),
      0,
      1,
    ),
  );
  return -THREE.MathUtils.clamp(rise * 0.85, 0, 0.75);
}

// A pair of numbers' hash in [0, 1), for scattering scenery. s picks an independent sequence.
export const hash2 = (a: number, b: number, s = 0): number => {
  const v = Math.sin(a * 127.1 + b * 311.7 + s * 74.7) * 43758.5453;
  return v - Math.floor(v);
};
// Scenery between the camera and a game piece turns into a printed dot screen around the piece.
const PEEK = /* glsl */ `uniform vec4 uPieces[8];
  bool peek(vec3 w,vec3 cam){
    for(int i=0;i<8;i++){ vec4 p=uPieces[i]; if(p.w<.5) continue;
      vec3 d=p.xyz-cam; float L=length(d); d/=L; vec3 v=w-cam; float al=dot(v,d); if(al>L-.6) continue;
      float r=length(v-d*al)*L/al; if(r>1.15) continue;
      vec2 g=fract(gl_FragCoord.xy*mat2(.7071,-.7071,.7071,.7071)/7.)-.5;
      if(length(g)<.47*smoothstep(1.15,.8,r)) return true; }
    return false; }`;

// ---- shared shader pieces
export const NOISE = /* glsl */ `
float h21(vec2 p){ p=fract(p*vec2(123.34,456.21)); p+=dot(p,p+45.32); return fract(p.x*p.y); }
float vn(vec2 p){ vec2 i=floor(p), f=fract(p); f=f*f*(3.-2.*f);
  return mix(mix(h21(i),h21(i+vec2(1,0)),f.x),mix(h21(i+vec2(0,1)),h21(i+vec2(1,1)),f.x),f.y); }
float fbm(vec2 p){ return vn(p)*.5+vn(p*2.1+7.)*.3+vn(p*4.3+3.)*.2; }
float hexD(vec2 p){ p=abs(p); return max(p.x,p.x*.5+p.y*.8660254); }
vec3 S(float r,float g,float b){ return pow(vec3(r,g,b),vec3(2.2)); }
float cloudShade(vec2 p, float t){ return mix(.74,1.,smoothstep(.36,.56,vn(p*.06+vec2(t*.03,t*.012))*.65+vn(p*.14+vec2(t*.04,3.))*.35)); }
#ifndef HAZE_NEAR
#define HAZE_NEAR 55.
#endif
vec3 haze(vec3 c, vec3 w, vec3 cam){ float d=length(w-cam); return mix(c,vec3(.50,.76,.93),(1.-exp(-max(d-HAZE_NEAR,0.)*.014))*.85); }
// Printed dots. tone 0 is full shadow, 1 is full light; in between the shadow breaks up into dots.
float halftone(float tone, vec2 px){ vec2 g=mat2(.7071,-.7071,.7071,.7071)*px/6.5; float d=length(fract(g)-.5)*1.414;
  float r=(1.-tone)*1.25-.12; return smoothstep(r-.07,r+.07,d); }`;
// Wind sway for anything above height h0 in its own space. Used by the painted material and by its ink outline.
const WIND = /* glsl */ `
vec3 sway(vec3 wp, float h, float t){ float s=h*h; wp.x+=(sin(t*1.5+wp.x*.6+wp.z*.45)+.4*sin(t*3.7+wp.z*2.))*s; wp.z+=cos(t*1.2+wp.x*.5)*s*.6; return wp; }`;
// Top surface of a board hex. kind 0: limestone paving, 1: overgrown (blocked hexes), 2: pool bed (shallow water).
export const TILE_TOP = /* glsl */ `
vec3 vor(vec2 p){ vec2 i=floor(p), f=fract(p); float d1=9., d2=9., id=0.;
  for(int a=-1;a<=1;a++) for(int b=-1;b<=1;b++){ vec2 g=vec2(float(a),float(b)); vec2 o=vec2(h21(i+g),h21(i+g+17.3))*.8+.1; float d=length(g+o-f);
    if(d<d1){ d2=d1; d1=d; id=o.x; } else if(d<d2) d2=d; }
  return vec3(d1,d2,id); }
vec3 tileTop(vec2 q, vec2 l, float kind, float var){
  float e=hexD(l), aa=fwidth(e); vec3 c;
  if(kind<.5){ vec3 v=vor(q*1.15); float mort=smoothstep(.02,.07,v.y-v.x);
    c=mix(S(1.,.86,.60),S(1.,.94,.74),v.z)*(.94+.06*var); c=mix(c,S(.93,.60,.40),step(.9,v.z)*.55);
    c=mix(c*vec3(.89,.80,.70),c,mort); c*=.95+.1*vn(q*9.);
    c=mix(c,S(.90,.45,.28),.5*smoothstep(.022+aa,.022-aa,abs(e-.70)));                                    // faint terracotta guide line
    c=mix(c,vec3(1.,.97,.84),.3*smoothstep(.012+aa,.012-aa,abs(e-.775)));                              // worn bright edge
  } else if(kind<1.5){ float n=fbm(q*1.1+4.); c=mix(S(.30,.56,.22),S(.56,.78,.28),smoothstep(.3,.7,n));
    c=mix(c,S(.72,.88,.38),smoothstep(.62,.66,vn(q*5.))*.7); vec2 g=q*4.2, gi=floor(g); float fl=h21(gi);
    c=mix(c,fl>.955?S(1.,.48,.78):S(1.,.96,.82),step(.91,fl)*smoothstep(.2,.14,length(fract(g)-.5)));
  } else { c=mix(S(.80,.74,.50),S(.93,.87,.62),vn(q*2.))*vec3(.62,.95,.9); }
  // The hex edge is a thin warm groove, not an ink line: highlights show the grid when it matters.
  return mix(c,c*vec3(.50,.36,.34),smoothstep(.80-aa,.815+aa,e)*(kind<1.5?.85:.5)); }`;

// Ground of the sea chart's islands. The mesh's fx.z says what the ground is: 0 sand or rock, .5 grass, 1 paving.
// Cliffs are pale limestone drawn from their place in the world, whatever the triangles' size: soft beds of stone in
// big faces that stand a little forward or back of each other, a few long cracks between faces, warm light bounced up
// from the sand at their foot, and the cool of the sea at the waterline. along is the distance along the coast, so the
// faces keep their place however the triangles turn; rock (0 to 1) is how much of the ground is cliff.
const TERRAIN_TOP = /* glsl */ `
vec3 terrainTop(vec3 c, vec3 w, float kind, float along, float rock){
  vec2 q=w.xz;
  float pave=smoothstep(.7,.92,kind), grass=smoothstep(.2,.45,kind)*(1.-pave);
  float cliff=smoothstep(.3,.55,rock);
  // Each layer is worked out only where it shows.
  vec3 top=c;
  if(cliff<.999){
    top*=.93+.14*vn(q*5.);
    if(grass>.001){
      vec3 g=c*mix(.82,1.1,smoothstep(.3,.7,fbm(q*.8))); vec2 cell=q*4.5; float fl=h21(floor(cell));
      g=mix(g,fl>.955?S(1.,.48,.78):fl>.94?S(.55,.62,1.):S(1.,.96,.82),step(.925,fl)*smoothstep(.2,.12,length(fract(cell)-.5))*step(.8,grass));
      top=mix(top,g,grass);
    }
    if(pave>.001){
      vec3 v=vor(q*2.4); float mort=smoothstep(.03,.09,v.y-v.x);
      vec3 p=mix(S(1.,.89,.66),S(1.,.96,.80),v.z); p=mix(p*vec3(.84,.74,.64),p,mort)*(.95+.1*vn(q*9.));
      top=mix(top,p,pave);
    }
  }
  if(cliff>.001){
    float pa=along*.5+(vn(vec2(w.y*.9,along*.2))-.5)*.5;
    float pid=floor(pa), pf=fract(pa);
    float yy=w.y*1.5+(vn(vec2(along*.3,pid))-.5)*.7+h21(vec2(pid,2.))*.6;
    float id=floor(yy), f=fract(yy);
    vec3 r=mix(S(.88,.84,.76),S(.98,.95,.88),h21(vec2(id,pid*.1+1.)));
    r*=mix(.93,1.04,h21(vec2(pid,5.)));
    r*=mix(.9,1.,smoothstep(0.,.16,f))*mix(1.,.95,smoothstep(.75,1.,f));
    r*=.96+.08*vn(q*2.3+w.y);
    float edge=min(pf,1.-pf)/.5;
    r*=1.-.2*(1.-smoothstep(0.,.1,edge))*step(.3,h21(vec2(floor(pa+.5),6.)));
    float crack=(1.-smoothstep(.0,.02+fwidth(edge)*1.2,edge))*step(.5,h21(vec2(floor(pa+.5),7.)))*step(.25,h21(vec2(floor(pa+.5),floor(yy*.5))));
    r=mix(r,S(.45,.40,.52),crack*.8);
    r=mix(r,r*vec3(1.08,.94,.80),smoothstep(.9,.1,w.y)*.55);
    r*=mix(vec3(.72,.76,.9),vec3(1.),smoothstep(-.15,.35,w.y));
    top=mix(top,r,cliff);
  }
  return top; }`;

// Painted material: color, corner shading, glow and gloss come from the mesh. Light is banded like comic ink when uTone is on.
// tile: the top face is drawn by TILE_TOP and instanceColor carries (kind, variation). wind: sway above this local height.
// sail: instanceColor repaints the mesh's cobalt (a boat's sail stripes) instead of tinting the whole mesh.
// terrain: the ground is drawn by TERRAIN_TOP, with an ink line where a cliff meets the sea at height 0; sand meets it
// through the sea's foam alone. Needs the along attribute.
// haze: distance from the camera where the air starts to haze. u: the scene's uniforms (shared, or the chart's own).
export function paintMaterial({
  tile = false,
  wind = null,
  peek = false,
  sail = false,
  terrain = false,
  haze = 55,
  u = shared,
}: {
  tile?: boolean;
  wind?: number | null;
  peek?: boolean;
  sail?: boolean;
  terrain?: boolean;
  haze?: number;
  u?: SceneUniforms;
} = {}): THREE.MeshLambertMaterial {
  const m = new THREE.MeshLambertMaterial();
  m.onBeforeCompile = (s) => {
    s.uniforms.uTime = u.uTime;
    s.uniforms.uTone = u.uTone;
    s.uniforms.uPieces = u.uPieces;
    s.vertexShader = s.vertexShader
      .replace(
        '#include <common>',
        `#include <common>\nattribute vec4 paint,fx; varying vec3 vW,vPaint,vL,vTile; varying float vAO,vKind; varying vec2 vFx; uniform float uTime;\n${terrain ? 'attribute float along; varying float vAlong,vRock;' : ''}${WIND}`,
      )
      .replace(
        '#include <begin_vertex>',
        `#include <begin_vertex>
        vPaint=pow(paint.rgb,vec3(2.2)); vAO=paint.a; vFx=fx.xy; vKind=fx.z; vL=position; vTile=vec3(0.);${terrain ? ' vAlong=along; vRock=fx.w;' : ''}
        #ifdef USE_INSTANCING_COLOR
          ${tile ? 'vTile=instanceColor;' : sail ? 'if(paint.b>paint.r*1.5&&paint.b>paint.g*1.25) vPaint=instanceColor*min(vPaint.b/.58,1.4);' : 'vPaint*=instanceColor;'}
        #endif`,
      )
      .replace(
        '#include <project_vertex>',
        `vec4 wp=vec4(transformed,1.);
        #ifdef USE_INSTANCING
          wp=instanceMatrix*wp;
        #endif
        wp=modelMatrix*wp; ${wind === null ? '' : `wp.xyz=sway(wp.xyz,max(position.y-${wind.toFixed(2)},0.)*.19,uTime);`}
        vW=wp.xyz; vec4 mvPosition=viewMatrix*wp; gl_Position=projectionMatrix*mvPosition;`,
      );
    s.fragmentShader = s.fragmentShader
      .replace(
        '#include <common>',
        `#include <common>\nvarying vec3 vW,vPaint,vL,vTile; varying float vAO,vKind; varying vec2 vFx; uniform float uTime,uTone;\n${terrain ? 'varying float vAlong,vRock;\n' : ''}#define HAZE_NEAR ${haze.toFixed(1)}\n${NOISE}${tile || terrain ? TILE_TOP : ''}${terrain ? TERRAIN_TOP : ''}${PEEK}`,
      )
      // Creases shade toward ultramarine, never toward gray.
      .replace(
        '#include <color_fragment>',
        `${peek ? 'if(peek(vW,cameraPosition)) discard;' : ''}
        vec3 base=clamp(vPaint,0.,1.); ${tile ? 'if(vL.y>-.075) base=tileTop(vW.xz,vL.xz,vTile.r,vTile.g);' : ''}${terrain ? 'base=terrainTop(base,vW,vKind,vAlong,vRock);' : ''}
        diffuseColor.rgb=base*mix(vec3(.42,.46,.86),vec3(1.),smoothstep(0.,.75,vAO));`,
      )
      .replace(
        '#include <lights_fragment_end>',
        `#include <lights_fragment_end>
        vec3 dd=reflectedLight.directDiffuse; float md=max(diffuseColor.r,max(diffuseColor.g,diffuseColor.b));
        float lit=clamp(max(dd.r,max(dd.g,dd.b))*PI/(md*${SUN_I.toFixed(2)}+1e-4),0.,1.);
        if(uTone>.5){ float f=halftone(smoothstep(.06,.5,lit),gl_FragCoord.xy);
          reflectedLight.directDiffuse=diffuseColor.rgb*vec3(1.,.9,.72)*${(SUN_I / Math.PI).toFixed(3)}*f*.86; lit=f; }
        reflectedLight.directDiffuse*=cloudShade(vW.xz,uTime);`,
      )
      .replace('#include <aomap_fragment>', 'reflectedLight.indirectDiffuse*=mix(.55,1.,vAO);')
      .replace(
        '#include <emissivemap_fragment>',
        'float fl=.9+.1*sin(uTime*5.+vW.x*7.+vW.z*3.); totalEmissiveRadiance+=clamp(vPaint,0.,1.)*clamp(vFx.x,0.,1.)*2.2*fl;',
      )
      .replace(
        '#include <opaque_fragment>',
        `vec3 wn=inverseTransformDirection(normal,viewMatrix); float nv=1.-saturate(dot(normalize(vViewPosition),normal));
        outgoingLight+=(diffuseColor.rgb*.7+.05)*pow(nv,2.8)*mix(vec3(.35,.55,1.)*.5,vec3(1.,.9,.7)*.9,lit)*saturate(wn.y*.6+.6)*vAO;
        float gloss=saturate((.7-vFx.y)*1.6); vec3 hv=normalize(${SUN_GLSL}+normalize(cameraPosition-vW));
        float sp=pow(saturate(dot(wn,hv)),40.); if(uTone>.5) sp=smoothstep(.45,.55,sp);
        outgoingLight+=vec3(1.,.93,.75)*gloss*lit*sp*.7;
        #include <opaque_fragment>
        ${terrain ? `float shore=abs(vW.y-.03)/max(fwidth(vW.y),1e-4); gl_FragColor.rgb=mix(gl_FragColor.rgb,vec3(${INK_RGB}),(1.-smoothstep(.9,1.9,shore))*(1.-smoothstep(.35,.6,wn.y)));` : ''}
        gl_FragColor.rgb=haze(gl_FragColor.rgb,vW,cameraPosition);`,
      );
  };
  m.customProgramCacheKey = () => `paint${tile}${wind}${peek}${sail}${terrain}${haze}`;
  return m;
}

// Ink outline: the mesh drawn again inside out, pushed outward by a fixed number of screen pixels.
// peek: the outline opens the same dot-screen window as scenery in front of a game piece. u: the scene's uniforms.
export const inkMaterial = (
  px: number,
  wind: number | null = null,
  peek = true,
  u: SceneUniforms = shared,
): THREE.ShaderMaterial =>
  new THREE.ShaderMaterial({
    side: THREE.BackSide,
    uniforms: {
      uPx: { value: px },
      uRes: u.uRes,
      uTime: u.uTime,
      uPieces: u.uPieces,
    },
    vertexShader: /* glsl */ `uniform float uPx,uRes,uTime; varying vec3 vW; ${WIND}
      void main(){
        #ifdef USE_INSTANCING
          mat4 m=modelMatrix*instanceMatrix;
        #else
          mat4 m=modelMatrix;
        #endif
        vec4 wp=m*vec4(position,1.); vec3 wn=normalize(mat3(m)*normal); ${wind === null ? '' : `wp.xyz=sway(wp.xyz,max(position.y-${wind.toFixed(2)},0.)*.19,uTime);`}
        vW=wp.xyz; vec4 cp=projectionMatrix*viewMatrix*wp;
        wp.xyz+=wn*uPx*cp.w/(projectionMatrix[1][1]*uRes*.5); gl_Position=projectionMatrix*viewMatrix*wp; }`,
    fragmentShader: `varying vec3 vW; ${PEEK}
      void main(){ ${peek ? 'if(peek(vW,cameraPosition)) discard;' : ''} gl_FragColor=vec4(${INK_RGB},1.); }`,
  });

// Comic cloud: a bright lit top, a lavender underside, and a crisp halftone border between them. It sits
// in the sky's haze toward its base, so the ring of clouds melts into the horizon.
export const cloudMaterial = (): THREE.ShaderMaterial =>
  new THREE.ShaderMaterial({
    uniforms: { uTone: shared.uTone },
    vertexShader: /* glsl */ `varying vec3 vN,vW; varying float vH;
      void main(){
        #ifdef USE_INSTANCING
          mat4 m=modelMatrix*instanceMatrix;
        #else
          mat4 m=modelMatrix;
        #endif
        vec4 w=m*vec4(position,1.); vW=w.xyz; vN=normalize(mat3(m)*normal.xyz); vH=position.y;
        gl_Position=projectionMatrix*viewMatrix*w; }`,
    fragmentShader: /* glsl */ `uniform float uTone; varying vec3 vN,vW; varying float vH; ${NOISE}
      void main(){ vec3 n=normalize(vN), v=normalize(cameraPosition-vW);
        float l=dot(n,normalize(${SUN_GLSL}+vec3(0.,.6,0.)))*.5+.5;
        float lit=uTone>.5?halftone(smoothstep(.42,.6,l),gl_FragCoord.xy):smoothstep(.3,.7,l);
        vec3 c=mix(vec3(.66,.68,.97),vec3(1.,.99,.95),lit);
        c=mix(c,vec3(1.,.93,.8),pow(1.-clamp(dot(n,v),0.,1.),3.)*lit*.6);   // warm sunlit rim
        c=mix(c,vec3(.50,.76,.93),smoothstep(.6,-.4,vH)*.55);              // base fades into the horizon haze
        gl_FragColor=vec4(c,1.);
        #include <tonemapping_fragment>
        #include <colorspace_fragment>
      }`,
  });
