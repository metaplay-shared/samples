// Where the marker over a piece is drawn on the screen: inside the part of the board the interface leaves showing.

/** Screen pixels the interface panels cover on each side of the board. */
export interface Inset {
  left: number;
  right: number;
  top: number;
  bottom: number;
}

/** A point in normalized device coordinates: x from -1 at the left edge to 1 at the right, y from -1 at the bottom to 1 at the top. */
export interface Ndc {
  x: number;
  y: number;
}

/**
 * The point moved into the part of a `width` by `height` screen that the inset leaves uncovered, with `margin`
 * pixels to spare on each side, so a marker drawn there shows whole. A point already inside is returned as it is. A
 * piece near the board's far edge stands below the top panel with its marker above it, under the panel: the marker
 * comes down onto the piece instead.
 */
export function keepInView(
  point: Ndc,
  width: number,
  height: number,
  inset: Inset,
  margin: number,
): Ndc {
  const left = -1 + (2 * (inset.left + margin)) / width;
  const right = 1 - (2 * (inset.right + margin)) / width;
  const bottom = -1 + (2 * (inset.bottom + margin)) / height;
  const top = 1 - (2 * (inset.top + margin)) / height;
  return { x: clampTo(point.x, left, right), y: clampTo(point.y, bottom, top) };
}

/** The value held between two bounds, or the middle between them when they cross. */
function clampTo(value: number, low: number, high: number): number {
  return low > high ? (low + high) / 2 : Math.min(Math.max(value, low), high);
}
