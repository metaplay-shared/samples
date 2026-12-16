// What the page's WebGL views draw, feature by feature. Every view takes its features from a RenderConfig, so a feature
// is turned on or off in one place. The page URL picks a preset with `?renderer=`: without it every feature is on, and
// `?renderer=lite` is the preset browser tests use (renderConfig).

export type RendererPreset = 'full' | 'lite';

export interface RenderConfig {
  /** The page's one canvas (stage.ts): whether it multisamples. */
  canvas: { antialias: boolean };
  /**
   * The battle board: its glow, the samples of its render target's multisampling (unset: the board's own), its ink
   * outlines, and the frames it draws a second at most (0: the display's rate).
   */
  board: { bloom: boolean; msaa?: number; ink: boolean; fps: number };
  /**
   * The Sea Chart: its ink outlines, its shadows, the finish over the picture, whether it draws one still moment again
   * only when something changes (onDemand), and the frames it draws a second at most (0: its own rate).
   */
  chart: { ink: boolean; shadows: boolean; finish: boolean; onDemand: boolean; fps: number };
  /** The hero showcases: the frames they draw a second at most (0: the display's rate). */
  showcase: { fps: number };
}

const FULL: RenderConfig = {
  canvas: { antialias: true },
  board: { bloom: true, ink: true, fps: 0 },
  chart: { ink: true, shadows: true, finish: true, onDemand: false, fps: 0 },
  showcase: { fps: 0 },
};

/** The preset `?renderer=` asks for in a page's query string. Without it, or with a name it does not know, full. */
export function rendererPreset(search: string): RendererPreset {
  return new URLSearchParams(search).get('renderer') === 'lite' ? 'lite' : 'full';
}

/**
 * The features of a preset, where `software` says whether WebGL draws in software. The canvas's and the chart's
 * features do not depend on it, so the canvas, which is made before WebGL can say, leaves it out.
 *
 * Lite is for browser tests. With software WebGL the page's main thread waits on every frame drawn, and the tests'
 * calls wait with it. So lite drops the canvas's multisampling and the chart's costliest effects, and draws the chart
 * as one still moment, on a GPU as well. In software it also draws the board without its effects, and the board and the
 * showcases at one frame a second. On a GPU those draw as they do for players.
 */
export function renderConfig(preset: RendererPreset, software = false): RenderConfig {
  if (preset === 'full') return FULL;
  return {
    canvas: { antialias: false },
    board: software ? { bloom: false, msaa: 0, ink: false, fps: 1 } : FULL.board,
    chart: { ink: false, shadows: false, finish: false, onDemand: true, fps: 1 },
    showcase: { fps: software ? 1 : 0 },
  };
}
