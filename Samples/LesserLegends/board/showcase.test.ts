import { beforeEach, describe, expect, test, vi } from 'vite-plus/test';

// A showcase is made without a page: the page's stage is a stand-in that keeps what the showcase registers, the
// standee's art is missing, its card shaped like its base, and the canvas only reports a size.
type View = { due(ms: number, restFrame: boolean): boolean; draw(ms: number): void };
const page = vi.hoisted(() => ({
  views: new Set<View>(),
  restoreHooks: new Set<() => void>(),
  resized: [] as (() => void)[],
}));
vi.mock('./stage.ts', () => ({
  REST_MS: 1000 / 30 - 2,
  getStage: () => ({
    addShowcase: (v: View) => page.views.add(v),
    removeShowcase: (v: View) => page.views.delete(v),
    onRestore: (fn: () => void) => {
      page.restoreHooks.add(fn);
      return () => page.restoreHooks.delete(fn);
    },
    drawCut: () => {},
  }),
}));
vi.mock('./standee.ts', async (original) => {
  const actual = await original<any>();
  return {
    ...actual,
    loadStandee: async (art: string) => ({
      ...actual.STANDEE[art],
      w: 1,
      map: null,
      geo: actual.baseGeo,
      depth: actual.shadowPoolMat,
    }),
  };
});
vi.stubGlobal('devicePixelRatio', 1);
vi.stubGlobal(
  'ResizeObserver',
  class {
    constructor(fn: () => void) {
      page.resized.push(fn);
    }
    observe() {}
    disconnect() {}
  },
);

const { createHeroShowcase } = await import('./scene.ts');
const canvas = () =>
  ({ getContext: () => ({}), clientWidth: 100, clientHeight: 150 }) as unknown as HTMLCanvasElement;
const onlyView = () => [...page.views][0]!;

describe('hero showcase', () => {
  beforeEach(() => {
    page.views.clear();
    page.restoreHooks.clear();
    page.resized.length = 0;
  });

  test('draws in the frame after its canvas is resized, even at one frame a second', async () => {
    await createHeroShowcase(canvas(), { art: 'guard', selected: true, fps: 1 });
    const view = onlyView();
    expect(view.due(1000, true)).toBe(true);
    expect(view.due(1100, true)).toBe(false);
    // A resize clears the canvas.
    page.resized[0]!();
    expect(view.due(1200, true)).toBe(true);
  });

  test('draws a still pose again once a lost context is back', async () => {
    const showcase = await createHeroShowcase(canvas(), {
      art: 'guard',
      selected: true,
      still: true,
    });
    const view = onlyView();
    expect(view.due(0, true)).toBe(true);
    expect(view.due(16, true)).toBe(false);
    for (const hook of page.restoreHooks) hook();
    expect(view.due(32, true)).toBe(true);
    showcase.dispose();
    expect(page.restoreHooks.size).toBe(0);
  });
});
