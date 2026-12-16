import { expect, test } from 'vite-plus/test';

import { buildPack } from './packs.ts';
import { PORTABLE, withPortableMath } from './portable-math.ts';

// The Sea Chart's ground is baked in Node and committed, and build.test.ts compares it byte for byte with a fresh bake.
// Engines are free to differ in the last bit of Math.sin and its kind, so the bake must not depend on theirs.
test('the chart ground bakes to the same bytes whatever the engine’s Math gives', () => {
  const expected = buildPack('chart-ground');
  const f64 = new Float64Array(1),
    u64 = new BigUint64Array(f64.buffer);
  // Each result one ulp off, in turn up and down: what another engine might give.
  let calls = 0;
  const nudge = (x: number) => {
    if (!Number.isFinite(x) || x === 0) return x;
    f64[0] = x;
    u64[0] = u64[0]! + (calls++ % 2 ? 1n : -1n);
    return f64[0];
  };
  const math = Math as unknown as Record<string, (...a: number[]) => number>;
  const native = Object.keys(PORTABLE).map((name) => [name, math[name]!] as const);
  try {
    for (const [name, f] of native) math[name] = (...a) => nudge(f(...a));
    expect(Math.sin(1)).not.toBe(Math.sin(1));
    expect(Buffer.from(buildPack('chart-ground')).equals(Buffer.from(expected))).toBe(true);
  } finally {
    for (const [name, f] of native) math[name] = f;
  }
});

test('portable Math is within a few ulps of the engine’s and is put back afterwards', () => {
  const f64 = new Float64Array(1),
    i64 = new BigInt64Array(f64.buffer);
  const ord = (x: number) => {
    f64[0] = x;
    const v = i64[0]!;
    return v < 0n ? -(v & 0x7fffffffffffffffn) : v;
  };
  const ulps = (a: number, b: number) => Math.abs(Number(ord(a) - ord(b)));
  let worst = 0;
  for (let i = 1; i < 2000; i++) {
    const x = (i - 1000) * 0.731;
    worst = Math.max(
      worst,
      ulps(PORTABLE.sin(x), Math.sin(x)),
      ulps(PORTABLE.cos(x), Math.cos(x)),
      ulps(PORTABLE.atan2(x, 1000 - i), Math.atan2(x, 1000 - i)),
      ulps(PORTABLE.exp(x / 2), Math.exp(x / 2)),
      ulps(PORTABLE.log(i * 0.37), Math.log(i * 0.37)),
    );
  }
  expect(worst).toBeLessThanOrEqual(2);
  expect(PORTABLE.log10(1000)).toBe(3);
  expect(PORTABLE.pow(10, 3)).toBe(1000);

  const sin = Math.sin;
  expect(withPortableMath(() => Math.sin)).toBe(PORTABLE.sin);
  expect(() => withPortableMath(() => Math.tan(1))).toThrow(/no portable version/);
  expect(Math.sin).toBe(sin);
});
