// The Sea Chart's own shaders (chart.ts): the hero cards on deck, the flags, the marks on the water, the effects and
// the gulls. Each draws many instances in one draw, with what changes per instance in attributes.
import * as THREE from 'three';
import { ART, BAND, CARD_RGB, CUT } from './standee.ts';
import { INK_RGB } from './style.ts';
import { CLASH_SHOWN } from './battle-life.ts';
import type { SceneUniforms } from './paint.ts';

/**
 * A hero's card on deck: the board's die-cut standee picture `map`, printed with the band in the instance's color,
 * with a glint that crosses it now and then. Its back is cardboard.
 */
export function cardMaterial(map: THREE.Texture, u: SceneUniforms): THREE.ShaderMaterial {
  return new THREE.ShaderMaterial({
    uniforms: { map: { value: map }, uTime: u.uTime },
    side: THREE.DoubleSide,
    vertexShader: /* glsl */ `varying vec2 vUv; varying vec3 vBand; varying float vSeed;
      void main(){ vUv=uv; vBand=instanceColor; vSeed=fract(sin(dot(instanceMatrix[3].xz,vec2(12.9898,78.233)))*43758.5);
        gl_Position=projectionMatrix*viewMatrix*modelMatrix*instanceMatrix*vec4(position,1.); }`,
    fragmentShader: /* glsl */ `uniform sampler2D map; uniform float uTime; varying vec2 vUv; varying vec3 vBand; varying float vSeed;
      void main(){ vec4 t=texture2D(map,vUv); if(t.a<${CUT}) discard; vec3 c=vec3(${CARD_RGB});
        if(gl_FrontFacing){ vec3 art=t.rgb*(.96+.1*vUv.y); float l=dot(art,vec3(.3,.59,.11)); art=max(mix(vec3(l),art,1.2),0.);
          c=t.a>${ART}?art:t.a>${BAND}?vBand:vec3(${INK_RGB});
          float sh=fract((uTime+vSeed*9.)/6.)*6.-.3, d=vUv.x*.55+vUv.y-sh; c+=vec3(1.,.96,.85)*smoothstep(.07,0.,abs(d))*.5; }
        gl_FragColor=vec4(c,1.);
        #include <tonemapping_fragment>
        #include <colorspace_fragment>
      }`,
  });
}

/**
 * The flags: battle banners, the flags at the mastheads, the pennants and the court's standards, the cloth waving in
 * the vertex shader. aFlag: color and shape (0 banner, 1 pennant, 2 flag; FLUTTER more is a banner that whips in the
 * wind, as a running battle's does).
 */
export function flagMaterial(u: SceneUniforms): THREE.ShaderMaterial {
  return new THREE.ShaderMaterial({
    side: THREE.DoubleSide,
    uniforms: { uTime: u.uTime },
    vertexShader: /* glsl */ `attribute vec4 aFlag; uniform float uTime; varying vec2 vUv; varying vec4 vF; varying float vShade;
      void main(){ vUv=uv; vF=aFlag; vec3 p=position; float ph=instanceMatrix[3].x*1.3+instanceMatrix[3].z*.7;
        float fl=step(.1,aFlag.a)*step(aFlag.a,.5), f=5.+4.*fl, a=.1+.07*fl;
        float wv=sin(uTime*f-p.x*5.+ph)*a*p.x, dw=cos(uTime*f-p.x*5.+ph)*p.x; p.z+=wv; p.y-=p.x*p.x*.06;
        vShade=.82+.18*dw;
        gl_Position=projectionMatrix*viewMatrix*modelMatrix*instanceMatrix*vec4(p,1.); }`,
    fragmentShader: /* glsl */ `varying vec2 vUv; varying vec4 vF; varying float vShade;
      void main(){ vec2 u=vUv; float shape=vF.a; vec3 ink=vec3(${INK_RGB});
        // Distance inside the cloth's edge, in cloth units.
        float e=min(min(u.x,1.-u.x),min(u.y,1.-u.y)*.6);
        if(shape>.5&&shape<1.5){ float hw=.5*(1.-u.x*.9); float dy=abs(u.y-.5); if(dy>hw) discard;
          if(u.x>.7&&dy<(u.x-.7)*1.2) discard; e=min(u.x*.5,(hw-dy)*.5); }
        vec3 c=vF.rgb;
        if(shape<.5){ float band=step(e,.12)*step(.05,e); c=mix(c,vec3(1.,.95,.82),band*.85); }
        c=mix(ink,c*vShade,smoothstep(.025,.045,e));
        gl_FragColor=vec4(c,1.);
        #include <tonemapping_fragment>
        #include <colorspace_fragment>
      }`,
  });
}
// The flags shaders pick this out of the shape channel with fixed bounds: above .1 and below .5.
export const FLUTTER = 0.25;

/**
 * The marks on the water: a wake and a soft shadow under every ship (mode 0), the gold ring of the player's own ship
 * (1), the countdown ring of a ship waiting for a partner (2), the hover ring (3), and the shock rings of a battle
 * breaking out (4). aMark: color, mode; aArg: mode values.
 */
export function markMaterial(u: SceneUniforms): THREE.ShaderMaterial {
  return new THREE.ShaderMaterial({
    transparent: true,
    depthWrite: false,
    uniforms: { uTime: u.uTime },
    vertexShader: /* glsl */ `attribute vec4 aMark,aArg; varying vec4 vM,vA; varying vec2 vP;
      void main(){ vM=aMark; vA=aArg; vP=position.xz; gl_Position=projectionMatrix*viewMatrix*modelMatrix*instanceMatrix*vec4(position,1.); }`,
    fragmentShader: /* glsl */ `uniform float uTime; varying vec4 vM,vA; varying vec2 vP;
      #define BAND(x,a,b,w) (smoothstep(a-w,a+w,x)*(1.-smoothstep(b-w,b+w,x)))
      void main(){ float r=length(vP), ang=atan(-vP.x,vP.y), ar=fwidth(r)*1.2; vec3 ink=vec3(.012,.01,.045); vec4 o=vec4(0.);
        float mode=vM.a;
        if(mode<.5){                                  // wake and shadow: an ellipse along the hull, a trail behind when sailing
          vec2 p=vP; float sp=vA.x; float e=length(vec2(p.x/(1.+sp*.6*step(0.,p.x)),p.y*1.9));
          o=vec4(.03,.06,.25,.32*(1.-smoothstep(.45,.75,e)));
          float foam=BAND(e,.62,.78,fwidth(e))*(.5+.5*sp)+sp*BAND(abs(p.y)*2.2,.0,.35,.05)*smoothstep(.2,1.,p.x)*(1.-smoothstep(.6,1.,p.x));
          o=mix(o,vec4(1.,1.,1.,.75),clamp(foam,0.,1.)*.8);
        } else if(mode<1.5){                          // the player's ship: a gold ring with notches that turns
          float notch=step(.14,fract(ang/6.2832*8.-uTime*.15)), glow=.5+.5*sin(uTime*3.);
          o=mix(o,vec4(ink,1.),BAND(r,.72,.98,ar)*notch); o=mix(o,vec4(mix(vM.rgb,vec3(1.),.35*glow),1.),BAND(r,.76,.94,ar)*notch);
          float wave=fract(uTime*.6); o=mix(o,vec4(vM.rgb,1.),BAND(r,.4+.55*wave,.46+.55*wave,ar)*(1.-wave)*.7);
        } else if(mode<2.5){                          // countdown: a ring that drains as the wait runs out, with a tick per 4 seconds
          float left=vA.x, f=fract(ang/6.2832+.5);
          float on=step(f,left), tick=step(.9,fract(f*5.));
          o=mix(o,vec4(ink,.9),BAND(r,.8,.98,ar));
          o=mix(o,vec4(mix(vec3(.3,.3,.5),vM.rgb,on)*(1.-.3*tick*on),1.),BAND(r,.83,.95,ar));
        } else if(mode<3.5){                          // hover
          o=mix(o,vec4(ink,1.),BAND(r,.78,.98,ar)); o=mix(o,vec4(1.),BAND(r,.82,.94,ar));
        } else {                                      // shock: two inked rings running out across the water from a battle
          for(int i=0;i<2;i++){ float w=vA.x-float(i)*.22; if(w<=0.) continue;
            float R=.12+.88*(1.-(1.-w)*(1.-w)), th=.055*(1.-w)+.012, fade=1.-smoothstep(.55,1.,w);
            o=mix(o,vec4(ink,1.),BAND(r,R-th-.025,R+th+.025,ar)*fade); o=mix(o,vec4(vM.rgb,1.),BAND(r,R-th,R+th,ar)*fade); }
        }
        if(o.a<.01) discard; gl_FragColor=o; }`,
  });
}

/** The kinds of effect, as the effects shader takes them in aQ.z. */
export const FX = {
  smoke: 0,
  burst: 1,
  glow: 2,
  dust: 3,
  clash: 4,
  impact: 5,
  confetti: 6,
  lost: 7,
} as const;

/**
 * The effects: billboards in one mesh. aP: position and size, a negative size being a share of the view's height, so a
 * battle's beats read at any zoom; aQ: birth, life, kind (FX), seed; aC: color. A clash loops on its own: its aQ holds
 * its phase and period instead of a birth and a life (battle-life.ts).
 */
export function effectsMaterial(u: SceneUniforms): THREE.ShaderMaterial {
  return new THREE.ShaderMaterial({
    transparent: true,
    depthWrite: false,
    blending: THREE.CustomBlending,
    blendSrc: THREE.OneFactor,
    blendDst: THREE.OneMinusSrcAlphaFactor,
    uniforms: { uTime: u.uTime },
    vertexShader: /* glsl */ `attribute vec4 aP,aQ; attribute vec3 aC; uniform float uTime; varying vec2 vUv; varying vec4 vQ; varying vec3 vC; varying float vAge;
      void main(){ float age=aQ.y>0.?clamp((uTime-aQ.x)/aQ.y,0.,1.):0.; vAge=age; vQ=aQ; vC=aC; vUv=position.xy;
        vec3 right=vec3(viewMatrix[0][0],viewMatrix[1][0],viewMatrix[2][0]), up=vec3(viewMatrix[0][1],viewMatrix[1][1],viewMatrix[2][1]);
        float s=aP.w; vec3 c=aP.xyz; int kind=int(aQ.z+.5);
        if(s<0.) s*=-length(cameraPosition-c)/projectionMatrix[1][1];
        if(kind==${FX.burst}||kind==${FX.impact}||kind==${FX.lost}){
          // A comic pop: in fast, past its size and back on a spring, then shrinking away at the end of its life.
          float sec=uTime-aQ.x; s*=(sec<.12?mix(.2,1.3,sec/.12):1.+.3*exp(-(sec-.12)*7.)*cos((sec-.12)*16.))*(1.-.5*smoothstep(.8,1.,age));
          if(kind==${FX.lost}) c.y+=age*s*.8; }
        else if(kind==${FX.smoke}){ s*=.5+.9*sqrt(age); c.y+=age*(aP.w<0.?max(2.2,s*3.):2.2); c.x+=age*.8; }
        else if(kind==${FX.glow}){ s*=1.+.12*sin(uTime*6.+aQ.w*9.); }
        else if(kind==${FX.dust}){ s*=.6+.9*(1.-pow(1.-age,2.)); }
        else if(kind==${FX.clash}){                       // clash: one pop a period, each in a place of its own
          float cyc=(uTime+aQ.x)/aQ.y, n=mod(floor(cyc),289.), f=fract(cyc)/${CLASH_SHOWN.toFixed(3)};
          float h1=fract(sin(n*12.9898+aQ.w*78.233)*43758.5453), h2=fract(sin(n*39.3468+aQ.w*11.135)*43758.5453);
          c+=right*(h1-.5)*1.7+up*(h2*.8-.2); vAge=f; vQ.w=h1;
          s*=step(f,1.)*mix(.4,1.25,smoothstep(0.,.18,f))*mix(1.,.85,smoothstep(.18,.6,f)); }
        gl_Position=projectionMatrix*viewMatrix*vec4(c+(right*position.x+up*position.y)*s,1.); }`,
    fragmentShader: /* glsl */ `varying vec2 vUv; varying vec4 vQ; varying vec3 vC; varying float vAge;
      const vec3 INK=vec3(${INK_RGB}), GOLD=vec3(1.,.78,.24), CLAY=vec3(.91,.36,.23), SEA=vec3(.13,.75,.78);
      // Lays a shape of signed distance d over o (premultiplied): filled with c inside an ink line w wide, its edges
      // smoothed over aa.
      vec4 inked(vec4 o, float d, vec3 c, float w, float aa){
        aa=max(aa,1e-4); return mix(o,vec4(mix(c,INK,smoothstep(-w-aa,-w+aa,d)),1.),1.-smoothstep(-aa,aa,d)); }
      vec4 inked(vec4 o, float d, vec3 c, float w){ return inked(o,d,c,w,fwidth(d)); }
      float h1(float n){ return fract(sin(n*12.9898)*43758.5453); }
      // The radius at angle a of a star of n points, with a point at angle 0: r0 between the points, r1 at them, and its
      // edges curved in more the larger k is.
      float starR(float a, float n, float r0, float r1, float k){ return mix(r0,r1,pow(abs(fract(a/6.2832*n)-.5)*2.,k)); }
      // Halftone dots over the lower right of a shape, the comic print's shade.
      float dots(vec2 p){ vec2 g=fract(p*7.)-.5; return step(length(g),.3*smoothstep(-.2,.6,p.x-p.y)); }
      void main(){ vec2 p=vUv; float r=length(p), a=atan(p.y,p.x); vec3 ink=INK; vec4 o=vec4(0.); int kind=int(vQ.z+.5);
        if(kind==${FX.smoke}){                                    // smoke puff: three round lobes, lit on top, with an ink edge
          float s=vQ.w*6.28; float d=min(min(length(p-vec2(-.32,-.12)),length(p-vec2(.3,-.1)))-.42,length(p-vec2(.0,.22))-.5);
          d=min(d,length(p-vec2(.1*sin(s),-.25))-.45);
          float fade=1.-smoothstep(.55,1.,vAge);
          vec3 c=mix(vec3(.55,.52,.75),vec3(1.,.97,.9),smoothstep(-.3,.4,p.y+p.x*.3))*vC;
          float aa=fwidth(d); vec3 col=mix(ink,c,smoothstep(-.09-aa,-.09+aa,-d)); float al=smoothstep(aa,-aa,d)*fade;
          o=vec4(col*al,al);
        } else if(kind==${FX.burst}){                            // a battle won: rays of gold behind a star in the tier's color
          float rays=starR(a+.2,16.,.3,mix(.78,1.,step(.5,fract(a/6.2832*8.+.1))),3.);
          o=inked(o,r-rays,GOLD,.045);
          float star=starR(a-1.5708,5.,.32,.7,1.2);
          o=inked(o,r-star,mix(vC,vC*.62,dots(p)),.06);
          o=inked(o,r-star*.42,mix(vC,vec3(1.,.95,.75),.45),.035);
          o*=1.-smoothstep(.7,1.,vAge);
        } else if(kind==${FX.glow}){                            // lantern glow: light added on top
          float g=exp(-r*r*5.)*.9; o=vec4(vC*g,0.);
        } else if(kind==${FX.dust}){                            // dust: a ring of puffs rolling out from the banner's foot
          float d=9.; for(int i=0;i<7;i++){ float b=float(i)*.8976+vQ.w*6.; vec2 q=vec2(cos(b),sin(b)*.55)*(.2+.5*vAge);
            d=min(d,length(p-q)-.22*(1.-.55*vAge)); }
          float aa=fwidth(d), fade=1.-smoothstep(.45,1.,vAge);
          vec3 col=mix(ink,mix(vC,vec3(1.,.97,.9),smoothstep(-.1,.2,p.y)),smoothstep(-.06-aa,-.06+aa,-d)); float al=smoothstep(aa,-aa,d)*fade;
          o=vec4(col*al,al);
        } else if(kind==${FX.lost}){                            // a battle lost: a dark cloud of smoke that billows up and thins away
          float d=length(p-vec2(0.,vAge*.25))-.42*(1.-.4*vAge);
          for(int i=0;i<6;i++){ float f=float(i), b=f*1.0472+vQ.w*6.;
            vec2 q=vec2(cos(b)*.46,sin(b)*.3)*(.7+.5*vAge)+vec2(0.,vAge*.4*(1.+h1(f)));
            d=min(d,length(p-q)-(.26+.08*h1(f+2.))*(1.-.5*vAge)); }
          vec3 c=mix(vC*.72,min(vC*1.45,1.),smoothstep(-.3,.5,p.y+p.x*.3));
          o=inked(o,d,mix(c,vC*.55,dots(p)*.7),.05);
          o*=1.-smoothstep(.6,1.,vAge);
        } else if(kind==${FX.confetti}){                            // confetti: flakes thrown up from the banner and fluttering down
          float aa=length(fwidth(p));
          for(int i=0;i<18;i++){ float f=float(i), x=h1(f+vQ.w*7.), y=h1(f*1.7+3.1), z=h1(f*2.3+5.7), t=vAge*2.4;
            vec2 at=vec2((x-.5)*.3+(x-.5)*1.5*t+sin(t*5.+f)*.06, .05+(.9+y*.7)*t-1.15*t*t);
            if(dot(p-at,p-at)>.012) continue;
            float an=t*(5.+z*7.)+f, cs=cos(an), sn=sin(an); vec2 q=mat2(cs,-sn,sn,cs)*(p-at);
            q.x/=max(abs(cos(t*(7.+y*5.)+f)),.2); vec2 b=abs(q)-vec2(.065,.038);
            float d=length(max(b,0.))+min(max(b.x,b.y),0.);
            int j=i-(i/4)*4; vec3 c=j==0?vC:j==1?GOLD:j==2?CLAY:SEA;
            o=inked(o,d,c,.018,aa); }
          o*=1.-smoothstep(.75,1.,vAge);
        } else if(kind==${FX.impact}){                            // a battle breaks out: a jagged red impact, gold inside, with strokes of action
          float n=floor(a/6.2832*12.+.5), star=starR(a,12.,.42,.7+.3*h1(n+vQ.w*31.),1.6);
          float b=(floor((a-vQ.w*3.)/.6283)+.5)*.6283+vQ.w*3.; vec2 dir=vec2(cos(b),sin(b));
          float u=dot(p,dir), v=abs(p.x*dir.y-p.y*dir.x);
          o=inked(o,max(v-.028*(1.-u),max(.8-u,u-.99)),ink,0.,length(fwidth(p)));
          o=inked(o,r-star,mix(CLAY,CLAY*.68,dots(p)),.06);
          o=inked(o,r-star*.55,GOLD,.045);
          o*=1.-smoothstep(.75,1.,vAge);
        } else {                                        // clash: a jagged comic star and a few strokes of action round it
          float k=.6+.4*step(.5,fract(a/6.2832*9.+vQ.w*3.)); float star=mix(.42,.72,pow(abs(cos(a*4.5+vQ.w*6.)),2.))*k;
          float aa=fwidth(r-star), fade=1.-smoothstep(.7,1.,vAge);
          vec3 c=mix(vC,vec3(1.,.98,.9),smoothstep(star*.6,star*.25,r));
          c=mix(ink,c,smoothstep(-.09-aa,-.09+aa,star-r)); float al=smoothstep(-aa,aa,star-r);
          float ang=fract(a/6.2832*4.+vQ.w+.125)-.5, line=smoothstep(.06,.02,abs(ang)*r)*step(.8,r)*step(r,.98);
          c=mix(c,ink,line*(1.-al)); al=max(al,line);
          al*=fade; o=vec4(c*al,al);
        }
        if(o.a<.003&&max(o.r,max(o.g,o.b))<.003) discard; gl_FragColor=o; }`,
  });
}

/** Gulls circling the port and the islands, animated in the vertex shader. aSeed: the middle of the circle, and two seeds. */
export function gullMaterial(u: SceneUniforms): THREE.ShaderMaterial {
  return new THREE.ShaderMaterial({
    side: THREE.DoubleSide,
    uniforms: { uTime: u.uTime },
    vertexShader: /* glsl */ `attribute vec4 aSeed; uniform float uTime; varying float vT;
      void main(){ float side=aSeed.z>.5?1.:-1.; float R=3.+aSeed.w*3., a=uTime*(.3+aSeed.w*.15)*side+aSeed.z*6.;
        vec3 p=position*.8; vT=abs(p.x); p.y+=vT*sin(uTime*7.+aSeed.w*6.)*.45; float h=a+1.5708*side+1.5708; p.xz=mat2(cos(h),sin(h),-sin(h),cos(h))*p.xz;
        gl_Position=projectionMatrix*viewMatrix*vec4(vec3(aSeed.x+cos(a)*R,4.+aSeed.w*2.,aSeed.y+sin(a)*R)+p,1.); }`,
    fragmentShader:
      'varying float vT; void main(){ gl_FragColor=vec4(mix(vec3(1.),vec3(.05,.05,.12),step(.5,vT)),1.); }',
  });
}
