import { describe, expect, test } from 'vite-plus/test';

import { keepInView } from './marker.ts';

// The battle screen's panels on a 1440 x 900 screen: the plaques on the left, the top bar and the hand.
const inset = { left: 260, right: 0, top: 64, bottom: 140 };
const width = 1440,
  height = 900,
  margin = 30;

/** Screen pixels of a point in normalized device coordinates. */
const px = (p: { x: number; y: number }) => ({
  x: ((p.x + 1) / 2) * width,
  y: ((1 - p.y) / 2) * height,
});
/** Normalized device coordinates of a screen pixel. */
const ndc = (x: number, y: number) => ({ x: (x / width) * 2 - 1, y: 1 - (y / height) * 2 });

describe('keepInView', () => {
  test('leaves a marker the panels do not cover where it is', () => {
    const at = ndc(700, 400);
    expect(keepInView(at, width, height, inset, margin)).toEqual(at);
  });

  test('brings a marker under the top bar down into view, over the same spot across', () => {
    // A hero on the board's far edge: its marker stands above it, behind the top bar.
    const kept = px(keepInView(ndc(500, 20), width, height, inset, margin));
    expect(kept.x).toBeCloseTo(500);
    expect(kept.y).toBeCloseTo(64 + margin);
  });

  test('brings a marker behind the plaques out beside them', () => {
    const kept = px(keepInView(ndc(240, 300), width, height, inset, margin));
    expect(kept.x).toBeCloseTo(260 + margin);
    expect(kept.y).toBeCloseTo(300);
  });

  test('keeps a marker above the hand', () => {
    const kept = px(keepInView(ndc(900, 880), width, height, inset, margin));
    expect(kept.y).toBeCloseTo(height - 140 - margin);
  });

  test('holds a marker in the middle of a view too small for the margins', () => {
    const kept = keepInView(
      { x: -0.9, y: 0.9 },
      300,
      200,
      { left: 200, right: 200, top: 100, bottom: 100 },
      margin,
    );
    expect(kept.x).toBeCloseTo(0);
    expect(kept.y).toBeCloseTo(0);
  });
});
