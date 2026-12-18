import { describe, expect, test } from 'vite-plus/test';

import {
  framedRise,
  framingDistance,
  shiftedFramingDistance,
  keepNear,
  keepNearAlong,
  keyVelocity,
  pinchStep,
  pitchAt,
  spanOf,
} from './camera.ts';

const zoom = { min: 10, home: 30, max: 60 };
const pitch = { low: 0.3, home: 0.8, high: 1.2 };

describe('pitchAt', () => {
  test('gives each end of the zoom range and the framing distance its own pitch', () => {
    expect(pitchAt(10, zoom, pitch)).toBeCloseTo(0.3);
    expect(pitchAt(30, zoom, pitch)).toBeCloseTo(0.8);
    expect(pitchAt(60, zoom, pitch)).toBeCloseTo(1.2);
  });

  test('levels the camera steadily as it comes down', () => {
    let last = Infinity;
    for (let distance = 60; distance >= 10; distance -= 2) {
      const now = pitchAt(distance, zoom, pitch);
      expect(now).toBeLessThanOrEqual(last);
      last = now;
    }
  });

  test('holds the end pitches outside the zoom range', () => {
    expect(pitchAt(2, zoom, pitch)).toBeCloseTo(0.3);
    expect(pitchAt(500, zoom, pitch)).toBeCloseTo(1.2);
  });

  test('keeps the framing pitch when the framing distance is the farthest one', () => {
    expect(pitchAt(60, { min: 10, home: 60, max: 60 }, pitch)).toBeCloseTo(0.8);
  });
});

describe('pinchStep', () => {
  test('spreading the fingers brings the camera closer, without a turn', () => {
    const step = pinchStep(
      spanOf({ x: 0, y: 0 }, { x: 100, y: 0 }),
      spanOf({ x: -50, y: 0 }, { x: 150, y: 0 }),
    );
    expect(step.zoom).toBeCloseTo(0.5);
    expect(step.twist).toBeCloseTo(0);
  });

  test('turning the fingers clockwise on the screen is a positive twist', () => {
    // The screen's y axis points down, so from right to below is clockwise.
    const step = pinchStep(
      spanOf({ x: 0, y: 0 }, { x: 100, y: 0 }),
      spanOf({ x: 0, y: 0 }, { x: 0, y: 100 }),
    );
    expect(step.twist).toBeCloseTo(Math.PI / 2);
    expect(step.zoom).toBeCloseTo(1);
  });

  test('takes the short way round where the direction wraps', () => {
    const from = spanOf({ x: 0, y: 0 }, { x: -100, y: -1 });
    const to = spanOf({ x: 0, y: 0 }, { x: -100, y: 1 });
    expect(Math.abs(pinchStep(from, to).twist)).toBeLessThan(0.1);
  });
});

describe('keyVelocity', () => {
  const rates = { pan: 0.5, turn: 2 };
  // How far the keys move the camera in a tenth of a second.
  const step = (keys: string[], offset = { x: 0, y: 3, z: 4 }) => {
    const v = keyVelocity(new Set(keys), offset, rates);
    return { dx: v.x * 0.1, dz: v.z * 0.1, turn: v.turn * 0.1 };
  };

  test('W moves away from the camera along the ground, S toward it', () => {
    const w = step(['KeyW']);
    expect(w.dx).toBeCloseTo(0);
    expect(w.dz).toBeCloseTo(-0.25);
    expect(step(['KeyS']).dz).toBeCloseTo(0.25);
  });

  test('D moves to the right of the camera and A to its left, at any heading', () => {
    expect(step(['KeyD']).dx).toBeCloseTo(0.25);
    expect(step(['KeyA']).dx).toBeCloseTo(-0.25);
    // A camera on the +x side looks toward -x, so its right is -z.
    const turned = step(['KeyD'], { x: 4, y: 3, z: 0 });
    expect(turned.dx).toBeCloseTo(0);
    expect(turned.dz).toBeCloseTo(-0.25);
  });

  test('pans by the camera distance, so the pace on screen holds at every zoom', () => {
    expect(step(['KeyW'], { x: 0, y: 6, z: 8 }).dz).toBeCloseTo(-0.5);
  });

  test('moves no faster on a diagonal', () => {
    const d = step(['KeyW', 'KeyD']);
    expect(Math.hypot(d.dx, d.dz)).toBeCloseTo(0.25);
  });

  test('Q turns the view left and E right', () => {
    expect(step(['KeyQ']).turn).toBeCloseTo(0.2);
    expect(step(['KeyE']).turn).toBeCloseTo(-0.2);
  });

  test('the arrow keys pan as W, A, S and D do', () => {
    expect(step(['ArrowUp'])).toEqual(step(['KeyW']));
    expect(step(['ArrowDown'])).toEqual(step(['KeyS']));
    expect(step(['ArrowLeft'])).toEqual(step(['KeyA']));
    expect(step(['ArrowRight'])).toEqual(step(['KeyD']));
    // An arrow and its letter held together move no faster than either alone.
    expect(step(['ArrowUp', 'KeyW'])).toEqual(step(['KeyW']));
  });

  test('opposite keys cancel out', () => {
    const none = step(['KeyW', 'KeyS', 'KeyA', 'KeyD', 'KeyQ', 'KeyE']);
    expect([none.dx, none.dz, none.turn]).toEqual([0, 0, 0].map(() => expect.closeTo(0)));
  });
});

describe('keepNear', () => {
  const a = { x: 0, z: 0 },
    b = { x: 2, z: 0 },
    c = { x: 5, z: 0 };
  const edges = [[a, b] as const, [c, c] as const];

  test('leaves a point within reach of a segment where it is', () => {
    expect(keepNear(edges, 1, 0.5, 1)).toEqual({ x: 1, z: 0.5, distance: 0.5 });
  });

  test('pulls a point beside a segment straight back to reach, so sliding along the edge does not bob', () => {
    for (const x of [0, 0.5, 1, 1.5, 2])
      expect(keepNear(edges, x, 3, 1)).toEqual({ x, z: 1, distance: 1 });
  });

  test('pulls a point past the end of a segment back toward that end', () => {
    const kept = keepNear(edges, 2 + 1.5, 2, 1);
    expect(kept.x).toBeCloseTo(2 + 0.6);
    expect(kept.z).toBeCloseTo(0.8);
    expect(kept.distance).toBe(1);
  });

  test('goes to the nearer of two segments, even when they are close to a tie', () => {
    // 1.6 from the end of the first segment, at (2, 0), and 1.4 from the lone point at (5, 0).
    const kept = keepNear(edges, 3.6, 0, 1);
    expect(kept.x).toBeCloseTo(4);
    expect(kept.z).toBeCloseTo(0);
  });
});

describe('keepNearAlong', () => {
  // Two shores ten long, six apart: the stretch out of reach of both, four wide, is wider than one reach.
  const shores = [
    [
      { x: 0, z: 0 },
      { x: 0, z: 10 },
    ] as const,
    [
      { x: 6, z: 0 },
      { x: 6, z: 10 },
    ] as const,
  ];

  test('stops a long move at the edge of the first shore, instead of jumping across the bay', () => {
    const kept = keepNearAlong(shores, { x: 0, z: 5 }, { x: 6, z: 5 }, 1);
    expect(kept.x).toBeCloseTo(1);
    expect(kept.z).toBeCloseTo(5);
    expect(kept.distance).toBeCloseTo(1);
  });

  test('makes the whole move when it stays within reach', () => {
    expect(keepNearAlong(shores, { x: 0, z: 1 }, { x: 0.5, z: 9 }, 1)).toEqual(
      expect.objectContaining({ x: 0.5, z: 9 }),
    );
  });

  test('slides along the shore toward a point out at sea, and stays at its edge', () => {
    const kept = keepNearAlong(shores, { x: 0, z: 1 }, { x: -3, z: 8 }, 1);
    expect(kept.x).toBeCloseTo(-1);
    expect(kept.z).toBeGreaterThan(5);
    expect(kept.z).toBeLessThanOrEqual(8);
  });
});

describe('framingDistance', () => {
  const area = { pitch: Math.PI / 2, fov: Math.PI / 2, aspect: 2, width: 1, height: 1 };

  test('puts the widest point on the edge of the screen', () => {
    // Straight down with a 90 degree view, the screen reaches as far up as the camera is high, and twice as far across.
    expect(framingDistance([[8, 0, 0]], area)).toBeCloseTo(4);
    expect(framingDistance([[0, 0, -3]], area)).toBeCloseTo(3);
  });

  test('takes the point that asks for the farthest camera', () => {
    expect(
      framingDistance(
        [
          [2, 0, 1],
          [-10, 0, 0],
          [0, 0, 4],
        ],
        area,
      ),
    ).toBeCloseTo(5);
  });

  test('stands back for a point that rises toward the camera', () => {
    expect(framingDistance([[8, 2, 0]], area)).toBeCloseTo(6);
  });

  test('stands back farther when the board may fill less of the screen', () => {
    expect(framingDistance([[8, 0, 0]], { ...area, width: 0.5 })).toBeCloseTo(8);
    expect(framingDistance([[0, 0, 3]], { ...area, height: 0.75 })).toBeCloseTo(4);
  });

  test('stands infinitely far back when the area has no room', () => {
    expect(framingDistance([[0, 0, 0]], { ...area, width: 0 })).toBe(Infinity);
    expect(framingDistance([[8, 0, 0]], { ...area, width: -0.2 })).toBe(Infinity);
    expect(framingDistance([[0, 0, 3]], { ...area, height: 0 })).toBe(Infinity);
  });

  test('fits every point of a board under a tilted camera', () => {
    const tilted = { pitch: 0.75, fov: 0.49, aspect: 1.78, width: 0.8, height: 0.8 };
    const points = [
      [-9, 0, -6],
      [9, 0, -6],
      [-9, 0, 6],
      [9, 0, 6],
      [0, 3, -6],
    ] as const;
    const distance = framingDistance(points, tilted);
    const sin = Math.sin(tilted.pitch),
      cos = Math.cos(tilted.pitch),
      reach = Math.tan(tilted.fov / 2);
    let widest = 0;
    for (const [x, y, z] of points) {
      const depth = distance - (y * sin + z * cos);
      const across = Math.abs(x) / (depth * reach * tilted.aspect),
        up = Math.abs(y * cos - z * sin) / (depth * reach);
      expect(across).toBeLessThanOrEqual(tilted.width + 1e-9);
      expect(up).toBeLessThanOrEqual(tilted.height + 1e-9);
      widest = Math.max(widest, across / tilted.width, up / tilted.height);
    }
    expect(widest).toBeCloseTo(1);
  });
});

describe('shiftedFramingDistance', () => {
  const area = { pitch: Math.PI / 2, fov: Math.PI / 2, aspect: 2, width: 1, height: 1 };

  test('fits a board lying off the middle as close as one in the middle', () => {
    // Straight down, a board 6 deep fits from 3 when centered; framingDistance stands back to 5 for one from z -5 to 1.
    const off = [
      [0, 0, -5],
      [0, 0, 1],
    ] as const;
    expect(framingDistance(off, area)).toBeCloseTo(5);
    expect(shiftedFramingDistance(off, area)).toBeCloseTo(3);
    // From there, its middle is 2 above the point looked at, two thirds of the way up half the screen.
    expect(framedRise(off, area, 3)).toBeCloseTo(2 / 3);
  });

  test('still fits the board across', () => {
    expect(shiftedFramingDistance([[8, 0, 0]], area)).toBeCloseTo(4);
  });

  test('is never farther than framingDistance', () => {
    const tilted = { pitch: 0.75, fov: 0.49, aspect: 1.78, width: 0.8, height: 0.8 };
    const points = [
      [-9, 0, -6],
      [9, 0, -6],
      [-9, 0, 6],
      [9, 0, 6],
      [0, 3, -6],
    ] as const;
    const distance = shiftedFramingDistance(points, tilted);
    expect(distance).toBeLessThanOrEqual(framingDistance(points, tilted) + 1e-9);
    // The points' height on the screen fits the area's, wherever it sits.
    const sin = Math.sin(tilted.pitch),
      cos = Math.cos(tilted.pitch);
    const ups = points.map(([, y, z]) => (y * cos - z * sin) / (distance - (y * sin + z * cos)));
    expect(Math.max(...ups) - Math.min(...ups)).toBeLessThanOrEqual(
      2 * Math.tan(tilted.fov / 2) * tilted.height + 1e-9,
    );
  });

  test('stands infinitely far back when the area has no room', () => {
    expect(shiftedFramingDistance([[0, 0, 3]], { ...area, height: 0 })).toBe(Infinity);
  });
});
