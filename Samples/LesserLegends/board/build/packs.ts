// Builds the board's asset packs (pack.ts) from their sources, in Node: each group of models in asset-list.ts from the
// files tools/sculpt.py writes, and the Sea Chart's ground from chart-ground.ts. vite-plugin.ts serves them to the look
// test and writes them into the build; build.test.ts checks that the committed build holds what these produce.
import { readFileSync } from 'node:fs';
import * as THREE from 'three';
import { GROUND_PACK, MODEL_PACKS } from '../asset-list.ts';
import { buildGround, chartIslands } from '../chart-ground.ts';
import { type GeometryData, geometryData, writePack } from '../pack.ts';
import { withPortableMath } from './portable-math.ts';

const MODELS = new URL('../models/', import.meta.url);

/** The typed arrays a model's attributes are read as. */
type TypedArrayType = typeof Float32Array | typeof Int8Array | typeof Uint8Array;

/**
 * A model as tools/sculpt.py writes it: vertex count and index count (u32), then position (f32 x3), normal (i8 x4,
 * the fourth unused), colour and corner shading (u8 x4), glow and roughness (u8 x4, two unused) and the index (u32).
 */
function readSculpt(buffer: ArrayBuffer): THREE.BufferGeometry {
  const counts = new Uint32Array(buffer, 0, 2);
  const n = counts[0]!,
    m = counts[1]!;
  const g = new THREE.BufferGeometry();
  const at = (T: TypedArrayType, o: number, c: number, norm?: boolean) =>
    new THREE.BufferAttribute(new T(buffer, o, n * c), c, norm);
  let o = 8;
  g.setAttribute('position', at(Float32Array, o, 3));
  o += n * 12;
  g.setAttribute('normal', at(Int8Array, o, 4, true));
  o += n * 4;
  g.setAttribute('paint', at(Uint8Array, o, 4, true));
  o += n * 4;
  g.setAttribute('fx', at(Uint8Array, o, 4, true));
  o += n * 4;
  g.setIndex(new THREE.BufferAttribute(new Uint32Array(buffer, o, m), 1));
  g.computeBoundingSphere();
  return g;
}

/** A pack of the named models, by name. */
function modelPack(names: readonly string[]): Uint8Array {
  const models: Record<string, GeometryData> = {};
  for (const name of names) {
    const file = readFileSync(new URL(`${name}.bin`, MODELS));
    const buffer = file.buffer.slice(file.byteOffset, file.byteOffset + file.byteLength);
    models[name] = geometryData(readSculpt(buffer));
  }
  return writePack(models);
}

/**
 * The Sea Chart's ground for the game config's islands, as assets.ts's loadChartGround reads it. It is worked out with
 * portable Math functions, so that every machine bakes the same bytes.
 */
function groundPack(): Uint8Array {
  return writePack(withPortableMath(() => buildGround(chartIslands([]))));
}

/** The names of every pack. */
export const PACKS = [...Object.keys(MODEL_PACKS), GROUND_PACK];

/** A pack's file contents. */
export function buildPack(name: string): Uint8Array {
  // An unknown name throws, from iterating undefined.
  return name === GROUND_PACK ? groundPack() : modelPack(MODEL_PACKS[name]!);
}
