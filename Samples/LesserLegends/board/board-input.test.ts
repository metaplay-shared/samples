import { afterEach, beforeEach, describe, expect, test, vi } from 'vite-plus/test';

import { BoardInput, DRAG_PX, HOLD_MS, TWIST_SLACK } from './board-input.ts';
import type { KeyLike, PointerLike } from './board-input.ts';

interface Pointer extends PointerLike {
  name: string;
}

/** A board input whose handlers record what it asks for. */
function board(takesKey?: (ev: KeyLike) => boolean) {
  const asked = {
    clicks: [] as string[],
    holds: [] as string[],
    hovers: [] as [string, boolean][],
    pinches: [] as { zoom: number; turn: number }[],
    wheels: [] as number[],
    moved: 0,
    presses: 0,
  };
  const input = new BoardInput<Pointer, KeyLike>(
    {
      press: () => asked.presses++,
      hover: (ev, under) => asked.hovers.push([ev.name, under]),
      click: (ev) => asked.clicks.push(ev.name),
      hold: (ev) => asked.holds.push(ev.name),
      moved: () => asked.moved++,
      pinch: (zoom, turn) => asked.pinches.push({ zoom, turn }),
      wheel: (zoom) => asked.wheels.push(zoom),
    },
    takesKey,
  );
  let events = 0;
  const at = (
    x: number,
    y: number,
    { id = 1, type = 'touch', button = 0 }: { id?: number; type?: string; button?: number } = {},
  ): Pointer => ({
    name: `#${++events}`,
    pointerId: id,
    clientX: x,
    clientY: y,
    pointerType: type,
    button,
  });
  // A pointermove over the canvas reaches the canvas's listener, then the page's.
  const moveOver = (ev: Pointer) => {
    input.move(ev);
    input.drag(ev);
  };
  return { input, asked, at, moveOver };
}

const key = (code: string, mods: Partial<KeyLike> = {}) => {
  const ev: KeyLike & { prevented: boolean } = {
    key: code,
    code,
    ctrlKey: false,
    altKey: false,
    metaKey: false,
    prevented: false,
    preventDefault: () => (ev.prevented = true),
    ...mods,
  };
  return ev;
};

beforeEach(() => vi.useFakeTimers());
afterEach(() => vi.useRealTimers());

describe('a tap', () => {
  test('is a click on the hex under the release', () => {
    const { input, asked, at } = board();
    input.pointerDown(at(100, 100));
    const release = at(100, 100);
    input.up(release);
    expect(asked.clicks).toEqual([release.name]);
    expect(asked.moved).toBe(0);
  });

  test('that wandered no more than the drag threshold is still a click, though the camera moved with it', () => {
    const { input, asked, at, moveOver } = board();
    input.pointerDown(at(100, 100));
    moveOver(at(100 + DRAG_PX, 100));
    input.up(at(100 + DRAG_PX, 100));
    expect(asked.clicks).toHaveLength(1);
    expect(asked.moved).toBe(1);
  });

  test('counts its movement across plus down, so a short diagonal past the threshold is a drag', () => {
    const { input, asked, at, moveOver } = board();
    input.pointerDown(at(100, 100));
    // 4 across and 3 down is 5 pixels away, but 7 by the count.
    moveOver(at(104, 103));
    input.up(at(104, 103));
    expect(asked.clicks).toEqual([]);
  });

  test('of a mouse button other than the main one is no click', () => {
    const { input, asked, at } = board();
    input.pointerDown(at(100, 100, { type: 'mouse', button: 2 }));
    input.up(at(100, 100, { type: 'mouse', button: 2 }));
    expect(asked.clicks).toEqual([]);
  });

  test('that the browser takes away is no click', () => {
    const { input, asked, at } = board();
    input.pointerDown(at(100, 100));
    input.cancel(at(100, 100));
    expect(asked.clicks).toEqual([]);
  });

  test('takes the camera over from a wheel zoom', () => {
    const { input, asked, at } = board();
    input.pointerDown(at(100, 100, { type: 'mouse' }));
    expect(asked.presses).toBe(1);
  });
});

describe('a drag', () => {
  test('moves the camera, stops hovering hexes and is no click', () => {
    const { input, asked, at, moveOver } = board();
    input.pointerDown(at(100, 100, { type: 'mouse' }));
    const first = at(110, 100, { type: 'mouse' });
    moveOver(first);
    const second = at(140, 120, { type: 'mouse' });
    moveOver(second);
    input.up(at(140, 120, { type: 'mouse' }));
    expect(asked.moved).toBe(2);
    // The move that crossed the threshold reaches the canvas before the press is known to drag.
    expect(asked.hovers).toEqual([
      [first.name, true],
      [second.name, false],
    ]);
    expect(asked.clicks).toEqual([]);
  });

  test('of another pointer leaves the press alone', () => {
    const { input, asked, at, moveOver } = board();
    input.pointerDown(at(100, 100, { type: 'mouse' }));
    moveOver(at(300, 300, { id: 2, type: 'mouse' }));
    input.up(at(100, 100, { type: 'mouse' }));
    expect(asked.moved).toBe(0);
    expect(asked.clicks).toHaveLength(1);
  });
});

describe('a hold', () => {
  test('of a touch in place asks about the hex it was pressed on, and its release is no click', () => {
    const { input, asked, at } = board();
    const press = at(100, 100);
    input.pointerDown(press);
    vi.advanceTimersByTime(HOLD_MS - 1);
    expect(asked.holds).toEqual([]);
    vi.advanceTimersByTime(1);
    expect(asked.holds).toEqual([press.name]);
    input.up(at(100, 100));
    expect(asked.clicks).toEqual([]);
  });

  test('of a pen is a hold too', () => {
    const { input, asked, at } = board();
    input.pointerDown(at(100, 100, { type: 'pen' }));
    vi.advanceTimersByTime(HOLD_MS);
    expect(asked.holds).toHaveLength(1);
  });

  test('of a mouse is none: a long press of the mouse is a click', () => {
    const { input, asked, at } = board();
    input.pointerDown(at(100, 100, { type: 'mouse' }));
    vi.advanceTimersByTime(HOLD_MS * 4);
    input.up(at(100, 100, { type: 'mouse' }));
    expect(asked.holds).toEqual([]);
    expect(asked.clicks).toHaveLength(1);
  });

  test('is none once the press drags, nor after its release', () => {
    const { input, asked, at, moveOver } = board();
    input.pointerDown(at(100, 100));
    moveOver(at(100, 100 + DRAG_PX + 1));
    vi.advanceTimersByTime(HOLD_MS);
    input.pointerDown(at(100, 100, { id: 3, type: 'pen' }));
    input.up(at(100, 100, { id: 3, type: 'pen' }));
    vi.advanceTimersByTime(HOLD_MS);
    expect(asked.holds).toEqual([]);
  });
});

describe('a pinch', () => {
  /** Two fingers down, 100 pixels apart across, the second finger going down last. */
  function pinched() {
    const b = board();
    b.input.pointerDown(b.at(100, 100, { id: 1 }));
    const second = b.at(200, 100, { id: 2 });
    b.input.pointerDown(second);
    return { ...b, second };
  }

  test('starts with the second finger, which stops the hover and any hold', () => {
    const { asked, second } = pinched();
    expect(asked.hovers).toEqual([[second.name, false]]);
    vi.advanceTimersByTime(HOLD_MS);
    expect(asked.holds).toEqual([]);
  });

  test('zooms by the fingers spreading, without a turn', () => {
    const { input, asked, at } = pinched();
    input.drag(at(300, 100, { id: 2 }));
    expect(asked.pinches).toHaveLength(1);
    expect(asked.pinches[0]!.zoom).toBeCloseTo(0.5);
    expect(asked.pinches[0]!.turn).toBe(0);
  });

  test('turns only once the fingers have twisted past the slack, from the step after', () => {
    const { input, asked, at } = pinched();
    // Each step twists the second finger a little more than half the slack around the first.
    const step = TWIST_SLACK * 0.6;
    const twistTo = (angle: number) =>
      input.drag(at(100 + 100 * Math.cos(angle), 100 + 100 * Math.sin(angle), { id: 2 }));
    twistTo(step);
    twistTo(2 * step);
    twistTo(3 * step);
    expect(asked.pinches.map((p) => p.zoom)).toEqual([
      expect.closeTo(1),
      expect.closeTo(1),
      expect.closeTo(1),
    ]);
    // The second step takes the twist past the slack: the third is the first that turns, by its own twist.
    expect(asked.pinches[0]!.turn).toBe(0);
    expect(asked.pinches[1]!.turn).toBe(0);
    expect(asked.pinches[2]!.turn).toBeCloseTo(step);
  });

  test('is never a click, as either finger lifts', () => {
    const { input, asked, at } = pinched();
    input.drag(at(250, 100, { id: 2 }));
    input.up(at(250, 100, { id: 2 }));
    input.up(at(100, 100, { id: 1 }));
    expect(asked.clicks).toEqual([]);
  });

  test('ends when a finger lifts: the other finger alone moves nothing', () => {
    const { input, asked, at } = pinched();
    input.up(at(200, 100, { id: 2 }));
    input.drag(at(150, 150, { id: 1 }));
    expect(asked.pinches).toEqual([]);
    expect(asked.moved).toBe(0);
  });
});

describe('the wheel', () => {
  test('zooms out a notch away and in a notch toward, by lines or pixels', () => {
    const { input, asked } = board();
    input.wheel({ deltaY: 100, deltaMode: 0 });
    input.wheel({ deltaY: -3, deltaMode: 1 });
    expect(asked.wheels[0]).toBeCloseTo(Math.exp(0.12));
    expect(asked.wheels[1]).toBeCloseTo(Math.exp(-96 * 0.0012));
  });
});

describe('the keys', () => {
  test('that drive the camera are held until let go, and taken from the page', () => {
    const { input } = board();
    const w = key('KeyW');
    input.keyDown(w);
    input.keyDown(key('KeyX'));
    expect([...input.held]).toEqual(['KeyW']);
    expect(w.prevented).toBe(true);
    input.keyUp(key('KeyW'));
    expect(input.held.size).toBe(0);
  });

  test('are left to the page with a modifier, or where the board does not take them', () => {
    const { input } = board((ev) => ev.code !== 'KeyA');
    const a = key('KeyA');
    input.keyDown(key('KeyW', { ctrlKey: true }));
    input.keyDown(a);
    expect(input.held.size).toBe(0);
    expect(a.prevented).toBe(false);
  });

  test('are all let go when the page loses the focus or Meta is pressed', () => {
    const { input } = board();
    input.keyDown(key('KeyW'));
    input.blur();
    expect(input.held.size).toBe(0);
    input.keyDown(key('KeyD'));
    input.keyDown({ ...key('MetaLeft'), key: 'Meta', metaKey: true });
    expect(input.held.size).toBe(0);
  });
});
