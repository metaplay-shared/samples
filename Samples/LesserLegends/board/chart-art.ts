// The sea chart's own look: the sea's material, the light it is drawn in, and the finish laid over the picture. Kept
// apart from chart.ts, which places things, so the look can change without touching the layout.
import * as THREE from 'three';
import { NOISE, SUN_I, TILE_TOP, shaderOf } from './paint.ts';
import type { SceneUniforms } from './paint.ts';
import { INK_RGB } from './style.ts';

// The chart's sun: low in the west and a little toward the viewer, late in the afternoon, so the cliffs that face the
// camera are lit and shadows fall long to the east across the water.
export const CHART_SUN = new THREE.Vector3(-0.66, 0.6, 0.36).normalize();
export const SUN_COLOR = '#ffd49c';
// The sky's light and the warm light bounced off the sand.
export const SKY = { sky: '#86a9ff', ground: '#ffc79a', intensity: 1.25 };

/**
 * The sea: clear turquoise over the sand at every shore, deepening through teal to ultramarine, with a foam line at the
 * shore and the swell rolling in to it, painted ripples, sun glitter, the shadows of the land, and the chart's printed
 * compass rose. A Lambert material, so the islands' shadows fall on it; the colour is the shader's own.
 * dist: over the rectangle `sea`, in units of sea.far: red the distance to any land, green how deep the water is.
 * bake: the colour and depth that chart-ground.ts bakes over the same rectangle. Only what moves is worked out each
 * frame, and only where it shows.
 */
export function seaMaterial({
  u,
  dist,
  bake,
  sea,
  rose,
  haze,
}: {
  u: SceneUniforms;
  dist: THREE.Texture;
  bake: THREE.Texture;
  sea: { x0: number; x1: number; z0: number; z1: number; res: number; far: number };
  rose: readonly [number, number];
  haze: number;
}): THREE.MeshLambertMaterial {
  const m = new THREE.MeshLambertMaterial({ color: 0xffffff });
  const sunColor = new THREE.Color(SUN_COLOR);
  // Direct light on a flat white surface in full sun, so the shader can tell how much of the sun reaches the water.
  const litK = Math.PI / (SUN_I * sunColor.g * CHART_SUN.y);
  m.onBeforeCompile = (s) => {
    s.uniforms.uTime = u.uTime;
    s.uniforms.uDist = { value: dist };
    s.uniforms.uBake = { value: bake };
    s.vertexShader = s.vertexShader
      .replace('#include <common>', '#include <common>\nvarying vec3 vSeaW;')
      .replace(
        '#include <project_vertex>',
        '#include <project_vertex>\nvSeaW=(modelMatrix*vec4(transformed,1.)).xyz;',
      );
    s.fragmentShader = s.fragmentShader
      .replace(
        '#include <common>',
        /* glsl */ `#include <common>
        varying vec3 vSeaW; uniform sampler2D uDist,uBake; uniform float uTime;
        #define HAZE_NEAR ${haze.toFixed(1)}
        ${NOISE}${TILE_TOP}
        float sline(float d, float w){ return 1.-smoothstep(w*.5,w*.5+fwidth(d)*1.2,abs(d)); }
        // Short painted strokes on the open water, one to a cell, each fading in and out on its own beat.
        float strokes(vec2 q, float t, float scale){
          vec2 p=q*vec2(.3,.62)*scale; p.x+=floor(p.y)*.37; vec2 i=floor(p), f=fract(p)-.5; float h=h21(i);
          vec2 g=f-(vec2(h21(i+3.1),h21(i+7.7))-.5)*.5; float L=.16+.2*h21(i+9.4);
          float y=g.y-.9*g.x*g.x+.04, w=.05*(1.-smoothstep(0.,L,abs(g.x)));
          float aa=fwidth(y)*1.2; float s=smoothstep(w+aa,w-aa*.5,abs(y))*step(abs(g.x),L);
          return s*smoothstep(.2,.9,sin(t*.45+h*31.))*step(.62,h); }
        vec3 seaColor(vec2 q, float lit){
          float t=uTime;
          vec2 uv=(q-vec2(${sea.x0.toFixed(1)},${sea.z0.toFixed(1)}))/vec2(${(sea.x1 - sea.x0).toFixed(1)},${(sea.z1 - sea.z0).toFixed(1)});
          vec4 bk=texture2D(uBake,uv);
          vec3 c=bk.rgb*bk.rgb;
          float d=bk.a*${sea.far.toFixed(1)}, d0=texture2D(uDist,uv).r*${sea.far.toFixed(1)};
          // Light dancing on the sand under the shallows.
          if(d<1.6){ vec3 v=vor(q*1.25+vec2(t*.12,t*.07)+vec2(vn(q*.7+t*.1))*.6);
            c+=S(.85,1.,.93)*smoothstep(.07,.0,v.y-v.x)*.08*(1.-smoothstep(.2,1.6,d)); }
          // A long, slow swell over the deep water, and painted ripples, lighter than the water, never white.
          if(d>1.4){
            c*=1.+.05*sin(dot(q,vec2(.24,.15))-t*.6+vn(q*.3)*5.)*smoothstep(1.5,4.,d);
            c=mix(c,mix(c,S(.70,.88,.98),.5),strokes(q,t,1.)*smoothstep(1.4,3.5,d)*.6);
          }
          // The sky's reflection at a glancing view, and the sun's glitter where the ripples face it.
          vec3 V=normalize(cameraPosition-vec3(q.x,0.,q.y));
          c=mix(c,S(.70,.84,.96),pow(1.-clamp(V.y,0.,1.),3.)*.3);
          float sp=0.;
          if(lit>.01&&d>1.){
            vec2 gq=q*1.7+vec2(t*.35,t*.18);
            vec3 n=normalize(vec3((vn(gq)-.5)*.5+(vn(gq*2.3+5.)-.5)*.3,1.,(vn(gq+9.)-.5)*.5+(vn(gq*2.1+2.)-.5)*.3));
            sp=pow(max(dot(n,normalize(V+vec3(${CHART_SUN.toArray()
              .map((x) => x.toFixed(4))
              .join(',')}))),0.),260.); }
          // The shadows of the land: cool and deep, not grey.
          c*=mix(vec3(.50,.58,.86),vec3(1.),lit);
          c*=cloudShade(q,t);
          c+=vec3(1.,.93,.78)*smoothstep(.25,.6,sp)*lit*.55*smoothstep(1.,3.,d);
          // The chart printed on the water: the compass rose and its rhumb lines, in faded ink.
          vec2 r=q-vec2(${rose[0].toFixed(1)},${rose[1].toFixed(1)}); float rr=length(r);
          if(rr<4.){ float ang=atan(r.y,r.x);
            float star=mix(.6,2.5,pow(abs(cos(ang*4.)),10.)), s2=mix(.5,1.6,pow(abs(sin(ang*4.)),12.));
            float inRose=max(step(rr,star),step(rr,s2));
            vec3 ink=vec3(${INK_RGB});
            c=mix(c,mix(S(.98,.94,.82),S(.86,.42,.28),step(0.,sin(ang*8.))),inRose*.32);
            c=mix(c,ink,(sline(rr-star,.06)*step(s2,rr)+sline(rr-s2,.06)*step(star,rr)+sline(rr-2.6,.05)+sline(rr-2.9,.03))*.32);
            c=mix(c,ink,sline(sin(ang*8.)*rr,.04)*smoothstep(2.8,3.6,rr)*smoothstep(1.5,4.,d)*.08); }
          // Foam: a soft line along every shore, and the swell rolling in to it in broken bands.
          if(d0<1.7){
            float dw=d0+(vn(q*2.4+vec2(t*.22,3.))-.5)*.3;
            float foam=smoothstep(.2,.1,dw)*(.8+.2*vn(q*6.+t));
            for(int k=0;k<2;k++){ float ph=fract(t*.09+float(k)*.5), rad=.2+(1.-ph)*1.3;
              float band=smoothstep(.06,.015,abs(dw-rad))*smoothstep(0.,.3,ph)*smoothstep(1.,.75,ph);
              foam=max(foam,band*smoothstep(.4,.65,vn(q*1.1+float(k)*7.+vec2(0.,t*.05)))*.55); }
            c=mix(c,mix(S(.80,.88,.98),vec3(1.,.99,.95),lit),foam*.85); }
          return haze(c,vec3(q.x,0.,q.y),cameraPosition); }`,
      )
      .replace(
        '#include <opaque_fragment>',
        `float seaLit=clamp(reflectedLight.directDiffuse.g*${litK.toFixed(4)},0.,1.);
        gl_FragColor=vec4(seaColor(vSeaW.xz,seaLit),1.);`,
      );
  };
  m.customProgramCacheKey = () => 'chartSea';
  return m;
}

/**
 * The finish laid over the picture as one quad blended onto it, with no copy of the picture: the far water hazed as in
 * a photo of a model, the afternoon sun's warmth from the upper left, a soft vignette, and banks of cumulus in the far
 * corners with their shadows on the sea. Its colour is premultiplied: the picture is kept in proportion 1 - alpha.
 * uClouds: how much of the clouds to show; uAspect: the picture's width over its height.
 */
export function finishMaterial() {
  return shaderOf({
    uniforms: { uClouds: { value: 1 }, uTime: { value: 0 }, uAspect: { value: 1.6 } },
    vertexShader: 'varying vec2 vUv; void main(){ vUv=uv; gl_Position=vec4(position.xy,0.,1.); }',
    fragmentShader: /* glsl */ `uniform float uClouds, uTime, uAspect; varying vec2 vUv;
    ${NOISE}
    float smin(float a, float b, float k){ float h=clamp(.5+.5*(b-a)/k,0.,1.); return mix(b,a,h)-k*h*(1.-h); }
    // A bank of cumulus over the picture, in units of its height: round puffs heaped highest in the middle on a flat
    // base. Returns the distance to its edge; n is the face of the puff in front at p, as if each were a ball.
    float bank(vec2 p, vec2 o, float w, float seed, inout vec4 n){
      // Far from the bank, its distance is near enough the distance to its bounds, without the puffs.
      vec2 b=abs(p-o-vec2(0.,w*.4))-vec2(w*1.1,w*.55);
      if(max(b.x,b.y)>.08) return max(b.x,b.y);
      float d=1e3;
      for(int i=0;i<10;i++){ float f=(float(i)+.5)/10., j=h21(vec2(f,seed));
        float r=w*(.14+.24*sin(3.1416*f))*(.75+.5*j);
        vec2 c=o+vec2((f*2.-1.)*w*.92,r*.45+w*.16*sin(3.1416*f)*fract(j*7.3));
        vec2 q=(p-c)/r; float k=1.-dot(q,q);
        // Each puff's face weighs in by how far it bulges toward the viewer here, so the puffs blend at soft creases.
        if(k>0.){ float wt=exp(sqrt(k)*r/(w*.03)); n+=vec4(q,sqrt(k),1.)*wt; }
        d=smin(d,length(p-c)-r,w*.03); }
      return max(d,o.y-p.y)+(vn(p*90.+seed)-.5)*.0015; }
    float cloudsAt(vec2 p, float ar, out vec3 nrm){
      vec4 n=vec4(0.);
      float d=min(min(bank(p,vec2(.12,.86),.17,1.,n),bank(p,vec2(.42,.955),.075,2.,n)),
        min(bank(p,vec2(ar-.13,.82),.19,3.,n),bank(p,vec2(ar-.42,.94),.085,4.,n)));
      nrm=n.w>0.?normalize(n.xyz):vec3(0.,0.,1.);
      return d; }
    void main(){
      float ar=uAspect;
      vec2 a=vec2(ar,1.);
      // How much of the picture shows through, and what is laid over it.
      float keep=1.; vec3 over=vec3(0.);
      // The far water lifts into a pale aqua haze, warm cream at the very top.
      float far=smoothstep(.45,1.,vUv.y), h1=far*.42, h2=smoothstep(.8,1.,vUv.y)*.45;
      over=vec3(.66,.86,.90)*h1*(1.-h2)+vec3(1.,.94,.82)*h2; keep=(1.-h1)*(1.-h2);
      // A soft vignette, lighter toward the hazy top.
      vec2 d=(vUv-.5)*vec2(1.,.9);
      float vig=1.-smoothstep(.45,.95,length(d))*.32*(1.-far*.8);
      over*=vig; keep*=vig;
      // Clouds, only near the top corners. The sun from the upper left lights each puff's upper left and leaves its
      // underside in lilac shade; each casts a soft shadow down and to the right on the sea.
      vec2 p=vUv*a+vec2(sin(uTime*.03)*.01,0.);
      if(uClouds>0.&&vUv.y>.55&&(p.x<.62||p.x>ar-.68)){
        vec3 n;
        float sh=1.-smoothstep(.03,-.05,cloudsAt(p+vec2(-.03,.06),ar,n))*.2*uClouds;
        over*=sh; keep*=sh;
        float cd=cloudsAt(p,ar,n);
        if(cd<.02){
          float lit=clamp(dot(n,normalize(vec3(-.55,.7,.55))),0.,1.);
          vec3 cc=mix(vec3(.80,.78,.92),vec3(1.,.97,.89),smoothstep(.05,.6,lit));
          // Warm light on the sunward rims, and the flat base in shade.
          cc=mix(cc,vec3(1.,.88,.70),smoothstep(.75,.98,lit)*.35);
          cc*=1.-.12*smoothstep(.12,.0,n.z)*(1.-lit);
          float aa=fwidth(cd);
          cc=mix(cc,vec3(.36,.30,.42),smoothstep(aa*2.,0.,abs(cd+aa*1.5))*.5);
          float body=smoothstep(aa,-aa,cd)*uClouds;
          over=over*(1.-body)+cc*body; keep*=1.-body;
        }
      }
      // The sun's warmth from beyond the upper left corner.
      over+=vec3(1.,.76,.46)*exp(-length((vUv-vec2(-.06,1.1))*a)*1.6)*.3;
      gl_FragColor=vec4(over,1.-keep); }`,
    transparent: true,
    depthTest: false,
    depthWrite: false,
    blending: THREE.CustomBlending,
    blendSrc: THREE.OneFactor,
    blendDst: THREE.OneMinusSrcAlphaFactor,
  });
}
