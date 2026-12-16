import { describe, expect, test } from 'vite-plus/test';

import {
  BREAK_S,
  BattleLife,
  END_S,
  RISE_S,
  SINK_S,
  clashBeat,
  droopAt,
  hoistAt,
  leavingPoseAt,
  poseAt,
  riseAt,
  sinkAt,
  spinAt,
  unfurlAt,
} from './battle-life.ts';

const battle = (id: string, ended = false, won = true) => ({ id, ended, won, at: id });
const samples = (f: (s: number) => number, until: number) =>
  Array.from({ length: 60 }, (_, i) => f((i / 60) * until));

describe('the banner curves', () => {
  test('a pole springs up from under the ground, shoots past its height and settles at it', () => {
    expect(riseAt(0)).toBe(0);
    expect(Math.max(...samples(riseAt, RISE_S))).toBeGreaterThan(1);
    expect(riseAt(RISE_S)).toBe(1);
    expect(riseAt(Infinity)).toBe(1);
  });

  test('the cloth unfurls once the pole is up, snaps past its width and settles, all within the outbreak', () => {
    expect(unfurlAt(RISE_S * 0.5)).toBe(0);
    expect(Math.max(...samples(unfurlAt, BREAK_S))).toBeGreaterThan(1);
    expect(unfurlAt(BREAK_S)).toBe(1);
    expect(unfurlAt(Infinity)).toBe(1);
  });

  test('a won banner is hoisted high and spun one turn, and is back at its height when the beat is over', () => {
    expect(hoistAt(0)).toBe(0);
    expect(Math.max(...samples(hoistAt, END_S))).toBeGreaterThan(0.3);
    expect(hoistAt(END_S)).toBe(0);
    expect(hoistAt(Infinity)).toBe(0);
    expect(spinAt(0)).toBe(0);
    expect(spinAt(END_S)).toBe(1);
  });

  test('a lost banner droops, sags past and hangs for good', () => {
    expect(droopAt(0)).toBe(0);
    expect(Math.max(...samples(droopAt, END_S))).toBeGreaterThan(1);
    expect(droopAt(END_S)).toBe(1);
    expect(droopAt(Infinity)).toBe(1);
  });

  test('a leaving banner hops, then goes down out of sight', () => {
    expect(sinkAt(SINK_S * 0.1)).toBeGreaterThan(1);
    expect(sinkAt(SINK_S * 0.6)).toBeLessThan(1);
    expect(sinkAt(SINK_S)).toBe(0);
  });

  test('battles clash on beats of their own', () => {
    const beats = ['b0001', 'b0002', 'b0003', 'b0004'].map(clashBeat);
    expect(new Set(beats.map((b) => b.phase.toFixed(3))).size).toBe(beats.length);
    for (const b of beats) expect(b.phase).toBeLessThan(b.period);
  });
});

describe('the banner poses', () => {
  test('a won banner spins and is hoisted, a lost one droops and stays drooped as it leaves', () => {
    const life = new BattleLife<string>(false);
    life.update([battle('a'), battle('b')], 0, true);
    life.update([battle('a', true), battle('b', true, false)], 10);
    const won = poseAt(life.banners.get('a')!, 10.3);
    expect(won.turn).toBeGreaterThan(0);
    expect(won.hoist).toBeGreaterThan(0);
    expect(won.droop).toBe(0);
    const lost = poseAt(life.banners.get('b')!, 10 + END_S);
    expect(lost).toMatchObject({ up: 1, open: 1, turn: 0, hoist: 0, droop: 1 });
    const [, leaving] = life.update([], 20).left;
    expect(leavingPoseAt(leaving!, 20).droop).toBe(1);
  });

  test('a banner on a still chart stands in its final pose', () => {
    const life = new BattleLife<string>(true);
    life.update([battle('a', true)], 0, true);
    expect(poseAt(life.banners.get('a')!, 0)).toEqual({
      up: 1,
      open: 1,
      turn: 0,
      hoist: 0,
      droop: 0,
    });
  });
});

describe('BattleLife', () => {
  test("the chart's first state stands without ceremony; a battle that comes later breaks out", () => {
    const life = new BattleLife<string>(false);
    expect(life.update([battle('a')], 0, true).risen).toEqual([]);
    expect(life.busy(0)).toBe(false);
    expect(life.update([battle('a'), battle('b')], 5).risen).toEqual(['b']);
    expect(life.banners.get('b')?.up).toBe(5);
    expect(life.busy(5 + BREAK_S / 2)).toBe(true);
    expect(life.busy(5 + BREAK_S + 0.01)).toBe(false);
  });

  test('a battle that ends plays its end from that moment with its outcome, and one that arrives ended does not', () => {
    const life = new BattleLife<string>(false);
    life.update([battle('a'), battle('c')], 0, true);
    life.update([battle('a', true), battle('b', true), battle('c', true, false)], 3);
    expect(life.banners.get('a')).toMatchObject({ ended: 3, won: true });
    expect(life.banners.get('b')?.ended).toBe(-Infinity);
    expect(life.banners.get('c')).toMatchObject({ ended: 3, won: false });
    expect(life.busy(3 + END_S - 0.01)).toBe(true);
    expect(life.busy(3 + END_S + 0.01)).toBe(false);
  });

  test('a battle that leaves sinks where it stood, drooped if it was lost, and is gone once it has sunk', () => {
    const life = new BattleLife<string>(false);
    life.update([battle('a', true), battle('b', true, false), battle('c')], 0, true);
    expect(life.update([], 2).left).toEqual([
      { at: 'a', since: 2, lost: false },
      { at: 'b', since: 2, lost: true },
      { at: 'c', since: 2, lost: false },
    ]);
    expect(life.leaving).toHaveLength(3);
    expect(life.busy(2)).toBe(true);
    life.prune(2 + SINK_S + 0.01);
    expect(life.leaving).toEqual([]);
  });

  test('a still chart shows only the states', () => {
    const life = new BattleLife<string>(true);
    life.update([], 0, true);
    expect(life.update([battle('a')], 1).risen).toEqual([]);
    life.update([battle('a', true, false)], 2);
    expect(life.banners.get('a')).toMatchObject({ ended: -Infinity, won: false });
    life.update([], 3);
    expect(life.leaving).toEqual([]);
    expect(life.busy(3)).toBe(false);
  });
});
