// What panels laid over a 3D view hide of it, for the Sea Chart (chart-bridge.js) and the battle's board
// (board-bridge.js), which frame what they show inside the rest.
import type { Inset } from './board/board.js';

export type { Inset };

/** A box on the screen, as getBoundingClientRect gives it. */
export interface Rect {
  left: number;
  right: number;
  top: number;
  bottom: number;
  width: number;
  height: number;
}

/**
 * The screen pixels that panels hide of an area, on each side. `area` and each of `panels` are boxes with left, right,
 * top, bottom, width and height. Only the part of a panel over the area counts, and a panel beside the area hides
 * nothing of it. A panel that spans more of the area's height than of its width covers a side, the left or the right;
 * the others cover the top or the bottom. Each side's inset is the panel reaching furthest in from it.
 */
export function insetFrom(area: Rect, panels: Rect[]): Inset {
  const next = { left: 0, right: 0, top: 0, bottom: 0 };
  for (const panel of panels) {
    const left = Math.max(panel.left, area.left);
    const right = Math.min(panel.right, area.right);
    const top = Math.max(panel.top, area.top);
    const bottom = Math.min(panel.bottom, area.bottom);
    const r = { left, right, top, bottom, width: right - left, height: bottom - top };
    if (r.width <= 0 || r.height <= 0) continue;
    if (r.height / area.height > r.width / area.width) {
      if (r.left - area.left < area.right - r.right)
        next.left = Math.max(next.left, Math.round(r.right - area.left));
      else next.right = Math.max(next.right, Math.round(area.right - r.left));
    } else if (r.top - area.top < area.bottom - r.bottom)
      next.top = Math.max(next.top, Math.round(r.bottom - area.top));
    else next.bottom = Math.max(next.bottom, Math.round(area.bottom - r.top));
  }
  return next;
}
