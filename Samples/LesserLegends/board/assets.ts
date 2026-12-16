// How the board's views get their art. The build writes the models and the Sea Chart's baked ground as packs
// (pack.ts, board/build/packs.ts) and the pictures as they are, all next to board.js under content-hashed names, so a
// browser keeps them until they change. Each is fetched once per page and kept; the home screen's are already on their
// way when board.js loads (board/build/vite-plugin.ts writes the preload script).
import * as THREE from 'three';
import packUrls from 'virtual:board-packs';
import { GROUND_PACK, MODEL_PACKS } from './asset-list.ts';
import { ISLANDS, buildGround, groundMeshes } from './chart-ground.ts';
import type { Island, TextureBytes } from './chart-ground.ts';
import { dataGeometry, geometryData, readPack } from './pack.ts';
import type { GeometryData } from './pack.ts';

/** The Sea Chart's ground as buildGround makes it and the build bakes it. */
type GroundData = ReturnType<typeof buildGround>;

/**
 * A file of the board's, fetched. A failure, of the network or of the server, is tried again after each of `retries`
 * milliseconds, so that a dropped connection does not leave a view without its art; the last one is thrown.
 */
export async function fetchAsset(url: string, retries = [500, 2000]): Promise<Response> {
  for (let attempt = 0; ; attempt++) {
    try {
      const r = await fetch(url);
      if (!r.ok) throw new Error(`Could not load ${url}: ${r.status}`);
      return r;
    } catch (e) {
      if (attempt >= retries.length) throw e;
      await new Promise((resolve) => setTimeout(resolve, retries[attempt]));
    }
  }
}

const packs = new Map<string, Promise<unknown>>();
/** A pack's contents, fetched and read once per page. A load that fails is tried again the next time. */
export function loadPack(name: string): Promise<unknown> {
  let p = packs.get(name);
  if (!p) {
    p = (async () => readPack(await (await fetchAsset(packUrls[name]!)).arrayBuffer()))();
    p.catch(() => packs.delete(name));
    packs.set(name, p);
  }
  return p;
}

/**
 * A picture, decoded, for a texture's image: an <img>, which three.js uploads as its TextureLoader's are, flipped and
 * with alpha not premultiplied. It is fetched rather than given to the <img> as a URL, so that it is the download that
 * the page's preload started (board/build/vite-plugin.ts).
 */
export async function loadPicture(url: string): Promise<HTMLImageElement> {
  const blob = await (await fetchAsset(url)).blob();
  const image = new Image();
  image.src = URL.createObjectURL(blob);
  try {
    await image.decode();
  } finally {
    URL.revokeObjectURL(image.src);
  }
  return image;
}

/** A model, from the pack that holds it (asset-list.ts). Each call returns a geometry of its own. */
export async function loadModel(name: string): Promise<THREE.BufferGeometry> {
  const pack = Object.keys(MODEL_PACKS).find((p) => MODEL_PACKS[p]!.includes(name));
  if (!pack) throw new Error(`No pack holds the model ${name}`);
  return dataGeometry(((await loadPack(pack)) as Record<string, GeometryData>)[name]!);
}

// The ground's meshes once made, by the islands they were made for.
const grounds = new Map<string, Omit<GroundData, 'terrain'> & { terrain: GeometryData[] }>();
/**
 * What never changes on the Sea Chart, for its islands (chartIslands): buildGround's result, with the ground's meshes
 * (terrain) and the port's (solids) as geometries of this call's own. It comes baked from the build for the game
 * config's islands; for others it is built here, which takes the page a second or so.
 */
export async function loadChartGround(islands: Map<string, Island>) {
  const key = [...islands.keys()].join();
  let g = grounds.get(key);
  if (!g) {
    let data: GroundData;
    if ([...islands.keys()].every((id) => id in ISLANDS))
      data = (await loadPack(GROUND_PACK)) as GroundData;
    else {
      console.warn(
        `The Sea Chart's islands are not the ones baked into the build: ${key}. Building them here.`,
      );
      data = buildGround(islands);
    }
    g = { ...data, terrain: groundMeshes(islands, data.terrain).map(geometryData) };
    grounds.set(key, g);
  }
  return {
    ...g,
    terrain: g.terrain.map(dataGeometry),
    solids: g.solids.map((s) => ({ geo: dataGeometry(s.geo), hull: dataGeometry(s.hull) })),
  };
}

/** A texture of raw bytes, as the sea's are: linear filtering, no mipmaps, row 0 at v = 0. */
export function dataTexture(
  { width, height, data }: TextureBytes,
  format: THREE.PixelFormat,
): THREE.DataTexture {
  const tex = new THREE.DataTexture(data, width, height, format);
  tex.minFilter = tex.magFilter = THREE.LinearFilter;
  tex.needsUpdate = true;
  return tex;
}
