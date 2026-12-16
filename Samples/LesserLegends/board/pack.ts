// The board's asset packs: one file holding JSON and the typed arrays it refers to, so a group of models or the sea
// chart's baked ground is one download that the browser decompresses (Brotli, from the server) and the page reads
// without parsing or copying: each array is a view on the downloaded buffer.
//
// Layout: 'LLPK', the JSON's length (u32, little-endian), the JSON in UTF-8, then each array's bytes at an offset that
// is a multiple of 8. In the JSON, an array is { "$": type, "at": byte offset, "n": length }.
import * as THREE from 'three';

/** A typed array a pack can hold. */
export type PackArray =
  | Int8Array
  | Uint8Array
  | Int16Array
  | Uint16Array
  | Int32Array
  | Uint32Array
  | Float32Array;
type PackArrayType = new (buffer: ArrayBufferLike, byteOffset: number, length: number) => PackArray;

const TYPES: Record<string, PackArrayType> = {
  i8: Int8Array,
  u8: Uint8Array,
  i16: Int16Array,
  u16: Uint16Array,
  i32: Int32Array,
  u32: Uint32Array,
  f32: Float32Array,
};
const MAGIC = 0x4b504c4c; // 'LLPK'

/** Writes a value of JSON, typed arrays and nested objects and arrays of them as a pack. */
export function writePack(value: unknown): Uint8Array {
  const blobs: { at: number; bytes: Uint8Array }[] = [];
  let size = 0;
  const json = JSON.stringify(value, (_, v: unknown) => {
    if (!ArrayBuffer.isView(v) || v instanceof DataView) return v;
    const type = Object.keys(TYPES).find((t) => v instanceof TYPES[t]!);
    if (!type) throw new Error(`A pack cannot hold a ${v.constructor.name}`);
    const at = size;
    blobs.push({ at, bytes: new Uint8Array(v.buffer, v.byteOffset, v.byteLength) });
    size += Math.ceil(v.byteLength / 8) * 8;
    return { $: type, at, n: (v as PackArray).length };
  });
  const text = new TextEncoder().encode(json);
  const head = Math.ceil((8 + text.length) / 8) * 8;
  const out = new Uint8Array(head + size);
  new DataView(out.buffer).setUint32(0, MAGIC, true);
  new DataView(out.buffer).setUint32(4, text.length, true);
  out.set(text, 8);
  for (const b of blobs) out.set(b.bytes, head + b.at);
  return out;
}

/** Reads a pack written by writePack: the same value, with each typed array a view on `buffer`. */
export function readPack(buffer: ArrayBuffer): unknown {
  const view = new DataView(buffer);
  if (view.getUint32(0, true) !== MAGIC) throw new Error('Not an asset pack');
  const length = view.getUint32(4, true);
  const head = Math.ceil((8 + length) / 8) * 8;
  const text = new TextDecoder().decode(new Uint8Array(buffer, 8, length));
  return JSON.parse(text, (_, v: unknown) => {
    const a = v as { $?: unknown; at: number; n: number } | null;
    const type = a && typeof a === 'object' && typeof a.$ === 'string' ? TYPES[a.$] : undefined;
    return type ? new type(buffer, head + a!.at, a!.n) : v;
  });
}

export interface GeometryData {
  attributes: Record<string, { array: THREE.TypedArray; itemSize: number; normalized: boolean }>;
  index: THREE.TypedArray | null;
  sphere: number[] | null;
}

/**
 * A geometry as pack data: its attributes, its index (16-bit where its vertices allow) and its bounding sphere if it
 * has one.
 */
export function geometryData(g: THREE.BufferGeometry): GeometryData {
  const attributes: GeometryData['attributes'] = {};
  for (const [name, a] of Object.entries(g.attributes) as [string, THREE.BufferAttribute][])
    attributes[name] = { array: a.array, itemSize: a.itemSize, normalized: a.normalized };
  let index: THREE.TypedArray | null = g.index?.array ?? null;
  if (index && !(index instanceof Uint16Array) && g.getAttribute('position').count <= 65536)
    index = Uint16Array.from(index);
  const s = g.boundingSphere;
  return { attributes, index, sphere: s ? [...s.center.toArray(), s.radius] : null };
}

/** The geometry that geometryData describes, sharing its arrays. */
export function dataGeometry(d: GeometryData): THREE.BufferGeometry {
  const g = new THREE.BufferGeometry();
  for (const [name, a] of Object.entries(d.attributes))
    g.setAttribute(name, new THREE.BufferAttribute(a.array, a.itemSize, a.normalized));
  if (d.index) g.setIndex(new THREE.BufferAttribute(d.index, 1));
  if (d.sphere)
    g.boundingSphere = new THREE.Sphere(new THREE.Vector3().fromArray(d.sphere), d.sphere[3]);
  return g;
}
