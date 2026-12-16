// The one WebGL canvas and renderer of the page. The sea chart, the battle board and the hero showcases all draw with it,
// and it lives as long as the page: a WebGL context is slow to make, every shader program compiled in it is lost with it,
// and browsers allow only a few at once. Programs, textures and buffers made once therefore stay ready for every later
// view of the chart or the board.
//
// One main view draws at a time, the chart or the board: show() moves the canvas into the view's element, and only that
// view's frames are drawn. A view that is not shown costs nothing per frame. The hero showcases draw into 2D canvases of
// their own: each is drawn with this renderer in a corner of the drawing buffer and copied out, before the main view
// draws over the whole buffer in the same frame.
//
// Each view names every renderer setting it depends on (settings()), and they are all set before each of its frames,
// so no view's look depends on what was drawn before it.
import * as THREE from 'three';
import { renderConfig, rendererPreset } from './render-config.ts';
import type { RenderConfig } from './render-config.ts';

/** The renderer settings a view draws with, over DEFAULTS. */
export interface StageSettings {
  toneMapping?: THREE.ToneMapping;
  toneMappingExposure?: number;
  outputColorSpace?: THREE.ColorSpace;
  clearColor?: THREE.ColorRepresentation;
  clearAlpha?: number;
  autoClear?: boolean;
  sortObjects?: boolean;
  localClippingEnabled?: boolean;
  shadows?: boolean;
  shadowType?: THREE.ShadowMapType;
  shadowAutoUpdate?: boolean;
}

/**
 * A main view of the stage: the chart or the board. gapMs is the time since its last frame when it drew back to back,
 * else 0. enter() is called once the canvas is in place, and leave() when another view takes the canvas or this one is
 * hidden: it undoes what the view set on the canvas.
 */
export interface StageView {
  settings: StageSettings;
  wants(ms: number): boolean;
  draw(ms: number, gapMs: number): void;
  enter(): void;
  leave(): void;
}

/**
 * A hero showcase. due() says whether it draws in this frame, where restFrame says whether one at rest may; draw()
 * draws it with drawCut().
 */
export interface Showcase {
  due(ms: number, restFrame: boolean): boolean;
  draw(ms: number): void;
}

/** The page's one canvas and WebGL renderer, which the chart, the board and the hero showcases share. */
export type Stage = ReturnType<typeof makeStage>;

/**
 * The renderer settings a view draws with. Every key is set before every frame a view draws, from the view's own
 * settings over these.
 */
const DEFAULTS: Required<StageSettings> = {
  toneMapping: THREE.NoToneMapping,
  toneMappingExposure: 1,
  outputColorSpace: THREE.SRGBColorSpace,
  clearColor: 0x000000,
  clearAlpha: 1,
  autoClear: true,
  sortObjects: true,
  localClippingEnabled: false,
  shadows: false,
  shadowType: THREE.PCFShadowMap,
  shadowAutoUpdate: true,
};

/**
 * The frame interval of the page at rest, in milliseconds: a main view with nothing moving draws 30 frames a second, and
 * a hero showcase at rest draws no more often than that.
 */
export const REST_MS = 1000 / 30 - 2;

let stage: Stage | null = null;

/** The page's stage, made on the first call. */
export function getStage(): Stage {
  stage ??= makeStage();
  return stage;
}

// Software renderers: Chromium's SwiftShader, Mesa's llvmpipe, softpipe and lavapipe, and Windows' WARP, which WSL2
// falls back to without a GPU driver ("Microsoft Basic Render Driver").
const SOFTWARE_RENDERER =
  /swiftshader|llvmpipe|softpipe|lavapipe|software|basic render driver|warp/i;

/** The WebGL renderer's name, as the browser reports it for the page's WebGL context, or '' without WebGL. */
export function webglRenderer(): string {
  let gl: WebGLRenderingContext;
  try {
    gl = getStage().renderer.getContext();
  } catch {
    return '';
  }
  const info = gl.getExtension('WEBGL_debug_renderer_info');
  return gl.getParameter(info ? info.UNMASKED_RENDERER_WEBGL : gl.RENDERER) as string;
}

/**
 * Whether the page's WebGL draws in software. A renderer that cannot be named, as without WebGL or with the context
 * lost, counts as software, because a view may still get a software context.
 */
function drawsInSoftware() {
  const renderer = webglRenderer();
  return typeof renderer !== 'string' || renderer === '' || SOFTWARE_RENDERER.test(renderer);
}

let pageConfig: RenderConfig | null = null;

/**
 * The features the page's views draw (render-config.ts), from the preset `?renderer=` asks for, worked out on the
 * first call. Only the lite preset asks WebGL whether it draws in software.
 */
export function pageRenderConfig(): RenderConfig {
  if (pageConfig === null) {
    const preset = rendererPreset(location.search);
    pageConfig = renderConfig(preset, preset === 'lite' && drawsInSoftware());
  }
  return pageConfig;
}

function makeStage() {
  const canvas = document.createElement('canvas');
  // The canvas fills the element it is shown in.
  canvas.style.display = 'block';
  canvas.style.width = '100%';
  canvas.style.height = '100%';
  // Software WebGL draws a multisampled canvas slowly (render-config.ts). The board multisamples in its own render
  // target either way.
  const { antialias } = renderConfig(rendererPreset(location.search)).canvas;
  const renderer = new THREE.WebGLRenderer({
    canvas,
    antialias,
    // The hero showcases are drawn on a clear background, which the canvas must keep to copy it out.
    alpha: true,
    powerPreference: 'high-performance',
  });
  renderer.info.autoReset = false;

  let main: StageView | null = null;
  const showcases = new Set<Showcase>();
  const restoreHooks = new Set<() => void>();
  let looping = false;
  // When the main view last drew a frame, which view that was, and when the last frame came.
  let drawnAt = 0,
    drawnBy: StageView | null = null,
    lastTick = 0;

  /** Sets every renderer setting for a frame of a view. */
  function use(settings: StageSettings): void {
    const s = { ...DEFAULTS, ...settings };
    renderer.toneMapping = s.toneMapping;
    renderer.toneMappingExposure = s.toneMappingExposure;
    renderer.outputColorSpace = s.outputColorSpace;
    renderer.setClearColor(s.clearColor, s.clearAlpha);
    renderer.autoClear = s.autoClear;
    renderer.sortObjects = s.sortObjects;
    renderer.localClippingEnabled = s.localClippingEnabled;
    renderer.shadowMap.enabled = s.shadows;
    renderer.shadowMap.type = s.shadowType;
    renderer.shadowMap.autoUpdate = s.shadowAutoUpdate;
    renderer.setRenderTarget(null);
  }

  function tick(ms: number) {
    const view = main;
    const mainDraws = !!view && view.wants(ms);
    // Whether a showcase at rest may draw in this frame: one that draws makes the main view draw a frame too, so at rest
    // the showcases draw on the main view's own frames, or at the rest rate while it draws none.
    const restFrame = !view || mainDraws || ms - drawnAt >= REST_MS;
    let cut = false;
    for (const s of showcases) {
      if (!s.due(ms, restFrame)) continue;
      s.draw(ms);
      cut = true;
    }
    // A showcase drawn into the drawing buffer is covered by a whole frame of the main view before the page shows it.
    if (view && (mainDraws || cut)) {
      use(view.settings);
      // The time since the view's last frame, only when it drew in the display's previous frame as well: frames drawn
      // back to back are the ones that tell how fast it draws. A view at rest or capped skips frames between.
      view.draw(ms, drawnBy === view && drawnAt === lastTick ? ms - drawnAt : 0);
      drawnAt = ms;
      drawnBy = view;
    }
    lastTick = ms;
  }

  function updateLoop() {
    const want = !!main || showcases.size > 0;
    if (want === looping) return;
    looping = want;
    renderer.setAnimationLoop(want ? tick : null);
  }

  // The renderer listens for the restore first, as it was made first: the hooks run with its new state.
  canvas.addEventListener('webglcontextrestored', () => {
    for (const hook of restoreHooks) hook();
  });

  const viewport = new THREE.Vector4();

  return {
    canvas,
    renderer,
    use,
    /**
     * Show a main view in an element: the canvas moves into it, and from now on only this view's frames are drawn.
     */
    show(view: StageView, host: HTMLElement): void {
      if (main !== view) {
        main?.leave();
        main = view;
      }
      if (canvas.parentElement !== host) host.append(canvas);
      view.enter();
      updateLoop();
    },
    /** Hide a main view, if it is the one shown: the canvas leaves the page, and nothing draws in it. */
    hide(view: StageView): void {
      if (main !== view) return;
      main = null;
      drawnBy = null;
      view.leave();
      canvas.remove();
      updateLoop();
    },
    /** Add a showcase, which draws in the frames it says it is due. */
    addShowcase(s: Showcase): void {
      showcases.add(s);
      updateLoop();
    },
    removeShowcase(s: Showcase): void {
      showcases.delete(s);
      updateLoop();
    },
    /**
     * Draw a scene into a 2D canvas: drawn in the drawing buffer's bottom left corner at the 2D canvas's size, or
     * smaller if the buffer is smaller, and copied out. Only for a showcase's draw(), which the main view's frame covers.
     */
    drawCut(
      scene: THREE.Object3D,
      camera: THREE.Camera,
      target: HTMLCanvasElement,
      ctx: CanvasRenderingContext2D,
      settings: StageSettings,
    ): void {
      const w = target.width,
        h = target.height;
      if (!main && (canvas.width < w || canvas.height < h)) {
        // Nothing else uses the drawing buffer: it grows to fit.
        renderer.setPixelRatio(1);
        renderer.setSize(Math.max(canvas.width, w), Math.max(canvas.height, h), false);
      }
      const k = Math.min(1, canvas.width / w, canvas.height / h);
      const cw = Math.floor(w * k),
        ch = Math.floor(h * k);
      if (!cw || !ch) return;
      use(settings);
      const pr = renderer.getPixelRatio();
      renderer.getViewport(viewport);
      renderer.setViewport(0, 0, cw / pr, ch / pr);
      renderer.setScissor(0, 0, cw / pr, ch / pr);
      renderer.setScissorTest(true);
      renderer.render(scene, camera);
      renderer.setScissorTest(false);
      renderer.setViewport(viewport);
      ctx.globalCompositeOperation = 'copy';
      ctx.drawImage(canvas, 0, canvas.height - ch, cw, ch, 0, 0, w, h);
    },
    /** Call fn after the context was lost and is back: what was drawn into render targets must be drawn again. */
    onRestore(fn: () => void): () => void {
      restoreHooks.add(fn);
      return () => void restoreHooks.delete(fn);
    },
  };
}
