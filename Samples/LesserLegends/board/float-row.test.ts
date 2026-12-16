import { expect, test } from 'vite-plus/test';

import { floatKey, floatRow } from './board-pieces.ts';

const at = { q: 2.3, r: -0.6 };
const here = floatKey(at);

test('a float starts in the lowest row no float still showing over the same place took', () => {
  expect(floatRow([], at)).toBe(0);
  expect(floatRow([{ at: here, row: 0 }], at)).toBe(1);
  expect(floatRow([{ at: here, row: 0 }, undefined, { at: here, row: 1 }], at)).toBe(2);
  // The float in the lowest row ended first: its row is free again, under the one still showing.
  expect(floatRow([{ at: here, row: 1 }], at)).toBe(0);
});

test('floats over other places do not lift a float', () => {
  expect(floatRow([{ at: floatKey({ q: 4, r: 1 }), row: 0 }], at)).toBe(0);
});
