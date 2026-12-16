import { afterEach, expect, test, vi } from 'vite-plus/test';

import { fetchAsset } from './assets.ts';

afterEach(() => vi.unstubAllGlobals());

// The board's art is files of its own, so a dropped connection or a server error while one loads would leave the chart
// or the battle without it.
test('a fetch that fails is tried again', async () => {
  const fetch = vi
    .fn()
    .mockRejectedValueOnce(new TypeError('Failed to fetch'))
    .mockResolvedValueOnce(new Response(null, { status: 503 }))
    .mockResolvedValueOnce(new Response('pack'));
  vi.stubGlobal('fetch', fetch);
  const r = await fetchAsset('assets/x.bin', [0, 0]);
  expect(await r.text()).toBe('pack');
  expect(fetch).toHaveBeenCalledTimes(3);
});

test('a fetch that keeps failing throws its last failure', async () => {
  const fetch = vi.fn().mockResolvedValue(new Response(null, { status: 404 }));
  vi.stubGlobal('fetch', fetch);
  await expect(fetchAsset('assets/x.bin', [0, 0])).rejects.toThrow(
    'Could not load assets/x.bin: 404',
  );
  expect(fetch).toHaveBeenCalledTimes(3);
});
