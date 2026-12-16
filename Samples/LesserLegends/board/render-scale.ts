// How much of the display's resolution a view draws: lowered while frames are slow, and raised again after a long
// stretch with none. Browsers do not say how long the GPU takes to draw, so the scale goes by the time between frames
// that were drawn back to back (stage.ts passes 0 for the others).
//
// Frames are judged a window at a time, by the window's median, so a single hitch (a garbage collection, a texture
// upload) says nothing. A display shows frames only at its refresh, so that time moves in whole refreshes: at 60 Hz a
// frame that takes the GPU 20 ms and one that takes it 30 ms both come every 33 ms. A small drop in resolution
// therefore often shows no gain at all. So a drop is judged only once it has gone as far as it goes, against the time
// between frames before its first step: if the lowest scale is no faster, pixels are not what holds the frames back,
// and the scale goes back to where it was and stays there until the view starts again (restart).

/** The lowest scale: a little over a third of the pixels. */
export const MIN_SCALE = 0.6;
/** Frames further apart than this, in milliseconds, are slow: below about 48 a second. */
const SLOW_MS = 21;
/** The time between frames the steps aim for, a 60 Hz display's. */
const AIM_MS = 1000 / 60;
/** The frames judged together; and the frames left out after a start or a change of scale, which settle it. */
const WINDOW = 30;
const SKIP = 5;
/** Milliseconds with no slow window, after the last change, before the scale is raised again. */
const RAISE_AFTER_MS = 15000;
const RAISE_STEP = 1 / 0.85;
/** Raises that made the frames slow, and were undone, after which the scale is raised no more. */
const MAX_FAILED_RAISES = 3;
/** A gap this long is a pause, such as a hidden tab, and says nothing about drawing. */
const PAUSE_MS = 250;

export class RenderScale {
  /** The share of the display's resolution to draw, across and down: the pixels drawn go as its square. */
  scale: number;
  /** The gaps of the window being gathered. */
  private gaps: number[] = [];
  /** Gaps still to leave out. */
  private skip = SKIP;
  /** When the scale last changed or a window was slow, in the clock of frame(); null until the first frame. */
  private calmSince: number | null = null;
  private failedRaises = 0;
  /** Where the drop under way started: the scale, and the median time between frames there. */
  private drop: { scale: number; ms: number } | null = null;
  /** The scale before the last raise, until a window after it is judged: a raise that makes it slow is undone. */
  private raisedFrom: number | null = null;
  /** Set once the lowest scale was no faster: the scale stays as it is until restart. */
  private settled = false;

  constructor(scale = 1) {
    this.scale = scale;
  }

  /** Starts judging afresh, as for a new battle, keeping the scale found so far. */
  restart() {
    this.gaps = [];
    this.skip = SKIP;
    this.calmSince = null;
    this.failedRaises = 0;
    this.drop = null;
    this.raisedFrom = null;
    this.settled = false;
  }

  /**
   * Takes the time of a frame and the time since the previous one when they were drawn back to back, else 0, in
   * milliseconds. Returns whether the scale changed.
   */
  frame(nowMs: number, gapMs: number): boolean {
    if (this.settled) return false;
    this.calmSince ??= nowMs;
    const was = this.scale;
    if (gapMs > 0 && gapMs < PAUSE_MS) {
      if (this.skip > 0) this.skip--;
      else this.gaps.push(gapMs);
    }
    if (this.gaps.length >= WINDOW) {
      this.judge(nowMs, this.gaps.sort((a, b) => a - b)[WINDOW >> 1] ?? 0);
      this.gaps = [];
    } else if (
      nowMs - this.calmSince > RAISE_AFTER_MS &&
      this.scale < 1 &&
      this.raisedFrom === null &&
      this.failedRaises < MAX_FAILED_RAISES
    ) {
      // Raised on time alone, since a view at rest draws no frames back to back: the next window judges it.
      this.raisedFrom = this.scale;
      this.scale = Math.min(1, this.scale * RAISE_STEP);
    }
    if (this.scale === was) return false;
    this.calmSince = nowMs;
    this.gaps = [];
    this.skip = SKIP;
    return true;
  }

  private judge(nowMs: number, ms: number) {
    const raisedFrom = this.raisedFrom;
    this.raisedFrom = null;
    if (ms <= SLOW_MS) {
      this.drop = null;
      return;
    }
    this.calmSince = nowMs;
    if (raisedFrom !== null) {
      this.scale = raisedFrom;
      this.failedRaises++;
    } else if (this.scale > MIN_SCALE) {
      this.drop ??= { scale: this.scale, ms };
      // A step aims for the display's rate, and at most about halves the pixels.
      const step = Math.min(0.9, Math.max(0.7, Math.sqrt(AIM_MS / ms)));
      this.scale = Math.max(MIN_SCALE, this.scale * step);
    } else if (this.drop) {
      if (ms > this.drop.ms * 0.85) {
        this.scale = this.drop.scale;
        this.settled = true;
      }
      this.drop = null;
    }
  }
}
