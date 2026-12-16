import { afterEach, describe, expect, test, vi } from 'vite-plus/test';

// The board's kit is made without a page: the page's renderer is a stand-in, and every fetch of its art fails.
vi.mock('./stage.ts', () => ({
  REST_MS: 1000 / 30 - 2,
  getStage: () => ({ renderer: {}, onRestore: () => () => {} }),
}));

const { prepareBoard } = await import('./scene.ts');

afterEach(() => {
  vi.useRealTimers();
  vi.unstubAllGlobals();
});

// Runs prepareBoard to its end, through the waits between a failed fetch's tries.
async function prepareFails() {
  const done = expect(prepareBoard()).rejects.toThrow('Failed to fetch');
  await vi.runAllTimersAsync();
  await done;
}

describe('prepareBoard', () => {
  test('tries again after a kit whose art failed to load, instead of failing every later battle', async () => {
    vi.useFakeTimers();
    const fetch = vi.fn().mockRejectedValue(new TypeError('Failed to fetch'));
    vi.stubGlobal('fetch', fetch);

    await prepareFails();
    // The models are one pack, fetched once and tried again after each failure (assets.ts).
    const failedFetches = fetch.mock.calls.length;
    expect(failedFetches).toBe(3);
    expect(new Set(fetch.mock.calls.map(([url]) => String(url))).size).toBe(1);

    // The next battle fetches the pack again.
    await prepareFails();
    expect(fetch.mock.calls.length).toBe(failedFetches * 2);
  });
});
