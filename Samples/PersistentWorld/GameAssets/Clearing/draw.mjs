/**
 * Loads the art pack from a served directory URL ending in /: its manifest (manifest.json), and every image the manifest
 * names.
 * The images are all loaded up front, in parallel, so that drawing never waits on a fetch.
 * Fails if the manifest or any of the images doesn't load.
 */
export async function loadClearingArt(baseUrl) {
  const root = new URL(baseUrl, document.baseURI);
  const response = await fetch(new URL('manifest.json', root));
  if (!response.ok) throw new Error(`Cannot load art manifest: ${response.status}`);
  const manifest = await response.json();
  const images = {};
  await Promise.all(Object.entries(manifest.assets).map(async ([id, asset]) => {
    const image = new Image();
    image.src = new URL(asset.file, root).href;
    try {
      await image.decode();
    } catch (error) {
      throw new Error(`Cannot load art image ${asset.file}`, { cause: error });
    }
    images[id] = image;
  }));
  return { manifest, images };
}

/**
 * Composes a standing character on a transparent canvas of its own, which the caller should cache by direction and outfit.
 * outfit names the garment worn in each slot, for example
 * { head: 'straw-hat', top: 'coral-tunic', bottom: 'blue-overalls', feet: 'rain-boots' }.
 * Leave a slot out to show the base character there, who always wears a cream gown and brown shoes.
 * Throws for an unknown direction, for a garment the pack doesn't have, and for a garment in the wrong slot.
 */
export function composeCharacter(pack, direction = 'south', outfit = {}) {
  if (!pack.manifest.directions.includes(direction)) throw new Error(`Unknown direction: ${direction}`);
  const canvas = document.createElement('canvas');
  [canvas.width, canvas.height] = pack.manifest.characterFrame;
  const ctx = canvas.getContext('2d');
  for (const layer of pack.manifest.layerOrder) {
    let id;
    if (layer === 'base' || layer === 'hands') id = `${layer}.${direction}`;
    else if (outfit[layer]) id = `${outfit[layer]}.${direction}`;
    else continue;
    const asset = getAsset(pack, id);
    if (asset.slot && asset.slot !== layer) throw new Error(`${id} belongs in ${asset.slot}`);
    // Clear the parts of the layers beneath that this garment marks (eraseUnder), so that they don't show around it.
    for (const rect of asset.eraseUnder ?? []) ctx.clearRect(...rect);
    ctx.drawImage(pack.images[id], 0, 0, asset.width, asset.height);
  }
  return canvas;
}

function getAsset(pack, id) {
  const asset = pack.manifest.assets[id];
  if (!asset) throw new Error(`Unknown art asset: ${id}`);
  return asset;
}
