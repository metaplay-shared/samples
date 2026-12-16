import { describe, expect, test } from 'vite-plus/test';

import { MIN_SCALE, RenderScale } from './render-scale.ts';

const REFRESH = 1000 / 60;

/** A clock and a render scale, run frame by frame on a 60 Hz display. */
function display(rs = new RenderScale()) {
  let now = 0;
  return {
    rs,
    /** Frames that each take drawMs(scale) to draw, drawn back to back: each shows at the next refresh after it. */
    run(frames: number, drawMs: (scale: number) => number) {
      for (let i = 0; i < frames; i++) {
        const gap = Math.ceil(drawMs(rs.scale) / REFRESH - 1e-9) * REFRESH;
        now += gap;
        rs.frame(now, gap);
      }
      return rs.scale;
    },
    /** A view at rest for ms: frames that are not drawn back to back. */
    rest(ms: number) {
      for (let t = 0; t < ms; t += 2 * REFRESH) rs.frame((now += 2 * REFRESH), 0);
      return rs.scale;
    },
  };
}
/** A device whose frames take as long as their pixels: ms at full scale. */
const pixelBound = (ms: number) => (scale: number) => ms * scale * scale;

describe('RenderScale', () => {
  test('keeps full resolution where frames come at the display rate', () => {
    expect(display().run(2000, pixelBound(12))).toBe(1);
  });

  test('takes no notice of a single slow frame', () => {
    const d = display();
    for (let i = 0; i < 20; i++) {
      d.run(100, pixelBound(12));
      d.run(1, () => 80);
    }
    expect(d.rs.scale).toBe(1);
  });

  test('lowers the resolution until frames come at the display rate, though small steps show no gain', () => {
    // 26 ms of drawing shows every other refresh, and so does 20 ms: a step to 0.85 alone would look like no gain.
    const d = display();
    const scale = d.run(600, pixelBound(26));
    expect(scale).toBeLessThan(0.85);
    expect(scale).toBeGreaterThanOrEqual(MIN_SCALE);
    expect(pixelBound(26)(scale)).toBeLessThanOrEqual(REFRESH);
    // And it ends there, after any raise that proves slow.
    expect(d.run(6000, pixelBound(26))).toBe(scale);
  });

  test('stops at the lowest scale while that is faster, though still slow', () => {
    expect(display().run(600, pixelBound(80))).toBe(MIN_SCALE);
  });

  test('lowers the resolution of a device drawing fewer than 10 frames a second', () => {
    expect(display().run(300, pixelBound(120))).toBe(MIN_SCALE);
  });

  test('goes back to full resolution where fewer pixels are no faster, and stays until restarted', () => {
    const d = display();
    expect(d.run(600, () => 30)).toBe(1);
    expect(d.run(600, pixelBound(26))).toBe(1);
    d.rs.restart();
    expect(d.run(600, pixelBound(26))).toBeLessThan(1);
  });

  test('raises the resolution all the way back after a long stretch with no slow frames', () => {
    const d = display();
    d.run(300, pixelBound(60));
    expect(d.rs.scale).toBe(MIN_SCALE);
    expect(d.run(8000, pixelBound(8))).toBe(1);
  });

  test('raises the resolution of a view at rest, and undoes it once its frames show it slow', () => {
    const d = display();
    const low = d.run(300, pixelBound(26));
    expect(d.rest(20000)).toBeGreaterThan(low);
    expect(d.run(60, pixelBound(26))).toBe(low);
  });

  test('judges a restarted view only after it settles', () => {
    const d = display();
    d.run(3000, pixelBound(8));
    d.rs.restart();
    // A new battle's first frames upload its art.
    d.run(3, () => 33);
    expect(d.run(40, pixelBound(8))).toBe(1);
  });

  test('leaves pauses out', () => {
    const rs = new RenderScale();
    for (let i = 0; i < 500; i++) rs.frame(i * 1000, 1000);
    expect(rs.scale).toBe(1);
  });
});
