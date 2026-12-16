// The life of a battle's banner on the Sea Chart (chart.ts). Each change to a battle is a comic beat:
// - The battle breaks out: an inked impact pops over its island, a shock ring runs out across the water, the banner's
//   pole shoots up out of the island and its cloth unfurls, and the banner holds still a moment before it whips.
// - While it runs, small comic clashes pop beside the banner, each battle on a beat of its own.
// - It ends: a won battle hoists its banner high and spins it round, with a star burst in the tier's color and
//   confetti. A lost one droops: its pole leans and its cloth hangs, in a puff of smoke.
// - It leaves the chart: the banner hops and sinks out of sight.
// A pure function of when the chart saw each change, so it costs no timers. A still chart (reduced motion, the lite
// chart of the browser tests) shows only the states, with none of the motion: a lost battle's banner hangs drooped.

import { hashId } from './hash.ts';

/** Seconds the battle's outbreak takes, from the impact to the banner whipping in the wind. */
export const BREAK_S = 1.4;
/** Seconds the pole takes to shoot up, and when the cloth starts and ends unfurling, all from the outbreak. */
export const RISE_S = 0.5;
const UNFURL = [0.3, 0.95] as const;
/** Seconds a won battle's banner takes to spin round and to be hoisted and settle, and a lost one's to droop. */
const SPIN_S = 0.8;
const HOIST_S = 1.6;
const DROOP_S = 1.1;
/** Seconds the end's beat takes. */
export const END_S = Math.max(SPIN_S, HOIST_S, DROOP_S);
/** Seconds a leaving banner takes to sink away. */
export const SINK_S = 0.9;
/** The clashes beside a running battle: one in each period, which is between these many seconds for each battle. */
const CLASH_PERIOD = [2.2, 3.6] as const;
/** The share of its period that a clash is seen. */
export const CLASH_SHOWN = 0.2;

const clamp01 = (x: number) => Math.min(1, Math.max(0, x));

/**
 * A spring from 0 to 1 over u from 0 to 1: it shoots past 1 and settles back, the harder the larger `wobble`, and is
 * damped by `damp`. At rest at 1 from u = 1.
 */
function settle(u: number, damp: number, wobble: number): number {
  const v = clamp01(u);
  return v <= 0 ? 0 : 1 - Math.exp(-damp * v) * Math.cos(wobble * v) * (1 - v);
}

/**
 * How far up the pole stands, seconds after the battle broke out: 0 under the ground, 1 at its full height. It shoots
 * past its height and settles back, as on a spring.
 */
export const riseAt = (s: number): number => settle(s / RISE_S, 5, 7.5);

/**
 * How far the banner's cloth has unfurled from its pole, seconds after the battle broke out: 0 furled, 1 at its full
 * width. It snaps open once the pole is up, past its width and back.
 */
export const unfurlAt = (s: number): number =>
  settle((s - UNFURL[0]) / (UNFURL[1] - UNFURL[0]), 4, 9);

/** How far round a won battle's banner has spun, in turns from 0 to 1, seconds after it ended: fast, then easing out. */
export function spinAt(s: number): number {
  const u = clamp01(s / SPIN_S);
  return 1 - (1 - u) ** 3;
}

/**
 * How much higher than its usual height a won battle's banner stands, as a share of the pole, seconds after it ended:
 * hoisted up fast, then settling back down on a spring.
 */
export function hoistAt(s: number): number {
  const u = s / HOIST_S;
  if (u <= 0 || u >= 1) return 0;
  if (u < 0.2) return 0.4 * Math.sin((u / 0.2) * (Math.PI / 2));
  return 0.4 * (1 - settle((u - 0.2) / 0.8, 3, 5));
}

/** How far a lost battle's banner has drooped, seconds after it ended: 0 flying, 1 hanging. It sags past and bounces. */
export const droopAt = (s: number): number => settle(s / DROOP_S, 4, 6);

/** How far up a leaving banner still stands, seconds after its battle left: a little hop, then down out of sight. */
export function sinkAt(s: number): number {
  const u = clamp01(s / SINK_S);
  return u < 0.2 ? 1 + 0.08 * Math.sin((u / 0.2) * Math.PI) : 1 - ((u - 0.2) / 0.8) ** 2;
}

/**
 * How a banner stands: up to `up` of its height (more than 1 at the top of its spring), its cloth `open` of its width,
 * `hoist` of its height higher, spun `turn` round and drooped `droop` of the way.
 */
export interface Pose {
  up: number;
  open: number;
  turn: number;
  hoist: number;
  droop: number;
}

/** The pose of a battle's banner at time t. */
export function poseAt(banner: Banner<unknown>, t: number): Pose {
  const since = t - banner.up;
  const end = banner.ended === null ? null : t - banner.ended;
  const won = end !== null && banner.won;
  return {
    up: riseAt(since),
    open: unfurlAt(since),
    turn: won ? spinAt(end) % 1 : 0,
    hoist: won ? hoistAt(end) : 0,
    droop: end !== null && !banner.won ? droopAt(end) : 0,
  };
}

/** The pose of a leaving banner at time t: sinking, and still drooped if its battle was lost. */
export const leavingPoseAt = (l: Leaving<unknown>, t: number): Pose => ({
  up: sinkAt(t - l.since),
  open: 1,
  turn: 0,
  hoist: 0,
  droop: l.lost ? 1 : 0,
});

/** A battle's clashes: their period in seconds, where in it this battle's start, so battles do not pop together, and a
 * seed for where each pops. */
export interface Beat {
  period: number;
  phase: number;
  seed: number;
}
export function clashBeat(id: string): Beat {
  const period = CLASH_PERIOD[0] + (CLASH_PERIOD[1] - CLASH_PERIOD[0]) * hashId(id, 31);
  return { period, phase: hashId(id, 37) * period, seed: hashId(id, 41) };
}

/**
 * What the chart knows of a battle's banner: when its battle broke out, when it ended and whether it was won, in
 * the chart's seconds, where it stands (whatever the chart needs to draw it once its battle has left), and the beat of
 * its clashes.
 */
export interface Banner<T> {
  up: number;
  ended: number | null;
  won: boolean;
  at: T;
  beat: Beat;
}

/** A banner whose battle left the chart, sinking away where it stood since the time `since`, drooped if it was lost. */
export interface Leaving<T> {
  at: T;
  since: number;
  lost: boolean;
}

/** The battles of a state, as BattleLife takes them: `won` is whether an ended battle was won. */
export interface LifeBattle<T> {
  id: string;
  ended: boolean;
  won: boolean;
  at: T;
}

/**
 * The banners of the battles on the chart, and those sinking away. A still chart starts nothing: every banner stands,
 * and one that leaves is gone at once.
 */
export class BattleLife<T> {
  readonly banners = new Map<string, Banner<T>>();
  readonly leaving: Leaving<T>[] = [];

  constructor(private readonly still: boolean) {}

  /** Forget everything, as for a chart shown afresh: battles already running stand without ceremony. */
  reset() {
    this.banners.clear();
    this.leaving.length = 0;
  }

  /**
   * Takes the battles of a new state at time t. A battle new to the chart breaks out, unless `quiet` (the chart's first
   * state) or the chart is still. One that has just ended plays its end. One that left sinks. Returns the ids that broke
   * out and the banners that started to sink.
   */
  update(
    battles: readonly LifeBattle<T>[],
    t: number,
    quiet = false,
  ): { risen: string[]; left: Leaving<T>[] } {
    const risen: string[] = [];
    const left: Leaving<T>[] = [];
    const now = new Set<string>();
    const calm = quiet || this.still;
    for (const b of battles) {
      now.add(b.id);
      const banner = this.banners.get(b.id);
      if (!banner) {
        this.banners.set(b.id, {
          up: calm ? -Infinity : t,
          ended: b.ended ? -Infinity : null,
          won: b.won,
          at: b.at,
          beat: clashBeat(b.id),
        });
        if (!calm) risen.push(b.id);
        continue;
      }
      banner.at = b.at;
      if (b.ended && banner.ended === null) {
        banner.ended = calm ? -Infinity : t;
        banner.won = b.won;
      }
    }
    for (const [id, banner] of this.banners) {
      if (now.has(id)) continue;
      this.banners.delete(id);
      if (!calm) left.push({ at: banner.at, since: t, lost: banner.ended !== null && !banner.won });
    }
    this.leaving.push(...left);
    return { risen, left };
  }

  /** Drops the leaving banners that have sunk out of sight by time t. */
  prune(t: number) {
    for (let i = this.leaving.length - 1; i >= 0; i--)
      if (t - this.leaving[i]!.since >= SINK_S) this.leaving.splice(i, 1);
  }

  /** Whether any banner is still in one of its beats at time t, so the chart keeps its full frame rate. */
  busy(t: number): boolean {
    if (this.leaving.length) return true;
    for (const b of this.banners.values())
      if (t - b.up < BREAK_S || (b.ended !== null && t - b.ended < END_S)) return true;
    return false;
  }
}
