// Hex math on axial coordinates. Pointy-top hexes; rows are offset as in the game's maps.
import type { Hex } from './types.ts';

/** Half the width of a hex, in hex radii, times two: the distance between the centers of two neighbors in a row. */
export const SQ3 = Math.sqrt(3);

/**
 * The board's plane x (east) of a hex position, in hex radii, before the board centers its map. Fractional positions
 * fall between hexes, and a difference of two positions gives the offset between them.
 */
export function planeX(q: number, r: number): number {
  return SQ3 * (q + r / 2);
}

/** The board's plane z (south, toward the viewer) of a hex position, as planeX. */
export function planeZ(r: number): number {
  return 1.5 * r;
}

export function key(q: number, r: number): string {
  return `${q},${r}`;
}

export function parseKey(k: string): Hex {
  const [q, r] = k.split(',').map(Number);
  return { q: q!, r: r! };
}

/** The six neighbors, in the same order as the game's Hex.Neighbor. */
export function neighborsOf(q: number, r: number): Hex[] {
  return [
    { q: q + 1, r },
    { q: q + 1, r: r - 1 },
    { q, r: r - 1 },
    { q: q - 1, r },
    { q: q - 1, r: r + 1 },
    { q, r: r + 1 },
  ];
}

export function hexDist(a: Hex, b: Hex): number {
  const dq = a.q - b.q;
  const dr = a.r - b.r;
  return (Math.abs(dq) + Math.abs(dq + dr) + Math.abs(dr)) / 2;
}
