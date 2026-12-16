import { describe, expect, test } from 'vite-plus/test';

import { neighborsOf, planeX, planeZ } from './hex.ts';

describe('the plane of the hexes', () => {
  test('every neighbor is one hex across away, the hexes being one unit from middle to corner', () => {
    for (const n of neighborsOf(2, -1)) {
      const d = Math.hypot(planeX(n.q, n.r) - planeX(2, -1), planeZ(n.r) - planeZ(-1));
      expect(d).toBeCloseTo(Math.sqrt(3), 12);
    }
  });

  test('a row is offset by half a hex from the row above it', () => {
    expect(planeX(0, 1) - planeX(0, 0)).toBeCloseTo(Math.sqrt(3) / 2, 12);
    expect(planeZ(1) - planeZ(0)).toBe(1.5);
  });
});
