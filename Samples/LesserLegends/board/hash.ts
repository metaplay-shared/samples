// A hash of ids, for choices that must be the same for an id in every browser and every frame.

/** A string's hash in [0, 1), the same in every browser. */
export function hashId(id: string, salt = 0): number {
  let h = 2166136261 ^ salt;
  for (let i = 0; i < id.length; i++) h = Math.imul(h ^ id.charCodeAt(i), 16777619);
  return ((h >>> 0) % 1000003) / 1000003;
}
