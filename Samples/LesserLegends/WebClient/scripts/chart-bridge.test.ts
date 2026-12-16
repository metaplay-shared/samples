import { beforeEach, describe, expect, test, vi } from 'vite-plus/test';
import { type RenderConfig, renderConfig } from '../../board/render-config.ts';

// The home screen's chart bridge (chart-bridge.ts) without a page: the board bundle is a stand-in
// whose charts are made when the test says so, and the page's globals are just enough for a mount.
type Made = {
  resolve: (chart: unknown) => void;
  reject: (error: Error) => void;
  opts: { still?: number } & Partial<RenderConfig['chart']>;
};
const page = vi.hoisted(() => ({
  made: [] as Made[],
  reducedMotion: false,
}));
vi.mock('./board/board.js', async () => {
  const { renderConfig, rendererPreset } = await import('../../board/render-config.ts');
  return {
    createSeaChart: (opts: Made['opts']) =>
      new Promise((resolve, reject) => page.made.push({ resolve, reject, opts })),
    prepareBoard: () => Promise.resolve(),
    // The page's config as stage.ts works it out, for a page whose WebGL draws in software.
    pageRenderConfig: () => renderConfig(rendererPreset(location.search), true),
  };
});
const element = () => ({
  isConnected: true,
  addEventListener() {},
  removeEventListener() {},
  hasAttribute: () => true,
  setAttribute() {},
  getBoundingClientRect: () => ({
    left: 0,
    top: 0,
    right: 800,
    bottom: 600,
    width: 800,
    height: 600,
  }),
});
vi.stubGlobal('window', { addEventListener() {}, removeEventListener() {} });
vi.stubGlobal('document', {
  createElement: () => ({ getContext: () => ({}) }),
  querySelectorAll: () => [],
});
const location = { search: '' };
vi.stubGlobal('location', location);
vi.stubGlobal('matchMedia', () => ({ matches: page.reducedMotion }));
vi.stubGlobal('requestAnimationFrame', () => 0);
vi.stubGlobal('cancelAnimationFrame', () => {});
vi.stubGlobal(
  'ResizeObserver',
  class {
    observe() {}
    disconnect() {}
  },
);

// Loaded afresh for each test, with the page's globals above. Its calls take the stand-ins below.
let bridge: any;

/** A chart as the bridge uses it, recording where it is shown. */
const fakeChart = (fits = true) => ({
  shownIn: null as unknown,
  disposed: false,
  stats: { frames: 1 },
  fits: () => fits,
  labels: () => [],
  show(el: unknown) {
    this.shownIn = el;
  },
  hide() {},
  dispose() {
    this.disposed = true;
  },
});
const STATE = JSON.stringify({ me: null, ships: [], battles: [], islands: [] });
/** Lets the bridge run until it waits on a chart being made again, or finishes. */
const settle = () => new Promise((resolve) => setTimeout(resolve, 0));

describe('chart bridge', () => {
  // Each test starts from a page that has not made a chart yet.
  beforeEach(async () => {
    vi.resetModules();
    page.made.length = 0;
    page.reducedMotion = false;
    location.search = '';
    bridge = await import('./chart-bridge.ts');
  });

  test('makes the chart again for a mount that wants another still moment than the one it waited for', async () => {
    const first = bridge.mount(element(), element(), '', STATE);
    page.reducedMotion = true;
    const host = element();
    const second = bridge.mount(host, element(), '', STATE);
    const moving = fakeChart();
    page.made[0]!.resolve(moving);
    expect(await first).toBe(false);
    await settle();
    expect(page.made.length).toBe(2);
    expect(page.made[1]!.opts.still).toBe(3);
    const still = fakeChart();
    page.made[1]!.resolve(still);
    expect(await second).toBe(true);
    expect(moving.disposed).toBe(true);
    expect(still.shownIn).toBe(host);
  });

  test('shows the chart that prepare() made, and makes no other', async () => {
    bridge.prepare();
    const chart = fakeChart();
    page.made[0]!.resolve(chart);
    await settle();
    const host = element();
    expect(await bridge.mount(host, element(), '', STATE)).toBe(true);
    expect(chart.shownIn).toBe(host);
    // A later mount shows the same chart.
    expect(await bridge.mount(host, element(), '', STATE)).toBe(true);
    expect(page.made.length).toBe(1);
    expect((window as any).lesserLegendsChart.made()).toBe(1);
  });

  test('shows the chart that prepare() is still making once it is made', async () => {
    bridge.prepare();
    const host = element();
    const mounted = bridge.mount(host, element(), '', STATE);
    const chart = fakeChart();
    page.made[0]!.resolve(chart);
    expect(await mounted).toBe(true);
    expect(chart.shownIn).toBe(host);
    expect(page.made.length).toBe(1);
  });

  test('makes the chart again for a mount that waited for one prepare() could not make', async () => {
    bridge.prepare();
    const host = element();
    const mounted = bridge.mount(host, element(), '', STATE);
    page.made[0]!.reject(new Error('a pack could not be fetched'));
    await settle();
    expect(page.made.length).toBe(2);
    const chart = fakeChart();
    page.made[1]!.resolve(chart);
    expect(await mounted).toBe(true);
    expect(chart.shownIn).toBe(host);
  });

  test('reports a chart the mount itself could not make', async () => {
    vi.spyOn(console, 'warn').mockImplementation(() => {});
    const mounted = bridge.mount(element(), element(), '', STATE);
    page.made[0]!.reject(new Error('no WebGL'));
    expect(await mounted).toBe(false);
    expect(page.made.length).toBe(1);
  });

  test('makes the chart again when the one prepare() made does not fit the state', async () => {
    bridge.prepare();
    const prepared = fakeChart(false);
    page.made[0]!.resolve(prepared);
    await settle();
    const host = element();
    const mounted = bridge.mount(host, element(), '', STATE);
    await settle();
    expect(prepared.disposed).toBe(true);
    expect(page.made.length).toBe(2);
    const chart = fakeChart();
    page.made[1]!.resolve(chart);
    expect(await mounted).toBe(true);
    expect(chart.shownIn).toBe(host);
  });

  test('draws the features ?renderer=lite picks, as one still moment drawn on demand', () => {
    location.search = '?renderer=lite';
    bridge.prepare();
    expect(page.made[0]!.opts).toMatchObject({ ...renderConfig('lite', true).chart, still: 3 });
  });

  test('makes nothing with ?chart=off', () => {
    location.search = '?chart=off';
    bridge.prepare();
    expect(page.made.length).toBe(0);
  });

  test('leaves a chart that prepare() could not make to the first mount', async () => {
    bridge.prepare();
    page.made[0]!.reject(new Error('no WebGL'));
    await settle();
    const mounted = bridge.mount(element(), element(), '', STATE);
    expect(page.made.length).toBe(2);
    page.made[1]!.resolve(fakeChart());
    expect(await mounted).toBe(true);
  });
});
