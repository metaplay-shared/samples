// Stores a raw output of the image generator as source/<name>.webp, scaled down to the stored size for its kind.
//
//   node ingest.cjs <kind> <raw.png> <name>
//
// The raw output (from the generator's scratch folder, e.g. ~/.codex/generated_images/) is transient and not committed.
// The stored copy is the source that pack.cjs reads.
// A kind's maximum size is 2.5 to 4.5 times the size that pack.cjs scales it to, so that a sprite or icon made bigger in
// pack.cjs is still scaled down, never up.
// A raw output that is already within its kind's size is stored at its own size.
const fs = require('node:fs/promises');
const path = require('node:path');
const sharp = require('sharp');

// The kinds of source, each with how it is stored for what pack.cjs makes of it:
// - maxSide is the longest side in px that a raw output is scaled down to; null keeps the raw size.
// - snap is whether the near-opaque body is snapped to fully opaque, as pack.cjs snaps it.
// - lossless is whether it is stored as lossless WebP rather than as high-quality lossy WebP.
const kinds = {
  // grass, dirt, soil and water: opaque, and scaled to a 64 px quadrant of a 128 px repeating tile.
  terrain: { maxSide: 256, snap: false, lossless: false },
  // crop-<crop>-<stage> and crop-sprout: one plant each, trimmed and fitted inside at most 64 x 96.
  crop: { maxSide: 384, snap: true, lossless: false },
  // Item icons that have a source of their own (the produce and the seed packets): trimmed and fitted inside the 88 px
  // within a 96 px icon.
  icon: { maxSide: 384, snap: true, lossless: false },
  // A single sprite over several tiles (big-tree, merchant): fitted inside at most 200 x 208.
  sprite: { maxSide: 512, snap: true, lossless: false },
  // The 4 x 2 sheet of props: each cell is fitted into a sprite of at most about a third of the cell's size, which only the
  // cliff and the trees come close to.
  props: { maxSide: null, snap: false, lossless: false },
  // The strips of four directions of the base character and the garments, which pack.cjs fits into boxes on a shared
  // character canvas.
  // They are lossless, so that their edges and alignment stay exactly as generated.
  // A garment's icon is made from its south cell at the source's resolution, where the boots are only about twice the
  // icon's size.
  strip: { maxSide: null, snap: false, lossless: true }
};

/** Snaps the near-opaque body that the generator leaves at alpha 240-254 to fully opaque, as pack.cjs does. */
async function snapAlpha(png) {
  const { data, info } = await sharp(png).ensureAlpha().raw().toBuffer({ resolveWithObject: true });
  for (let i = 3; i < data.length; i += 4) if (data[i] >= 240) data[i] = 255;
  return sharp(data, { raw: info }).png().toBuffer();
}

async function main() {
  const [kindName, raw, name] = process.argv.slice(2);
  const kind = kinds[kindName];
  if (!kind || !raw || !name) throw new Error(`Usage: node ingest.cjs <${Object.keys(kinds).join('|')}> <raw.png> <name>`);
  let image = await fs.readFile(raw);
  const m = await sharp(image).metadata();
  if (kind.snap) image = await snapAlpha(image);
  if (kind.maxSide != null && Math.max(m.width, m.height) > kind.maxSide) {
    image = await sharp(image).resize(kind.maxSide, kind.maxSide, { fit: 'inside', kernel: 'lanczos3' }).png().toBuffer();
    if (kind.snap) image = await snapAlpha(image);
  }
  const options = kind.lossless ? { lossless: true, effort: 6 } : { quality: 90, alphaQuality: 100, smartSubsample: true, effort: 6 };
  const out = path.join(__dirname, 'source', name + '.webp');
  await fs.mkdir(path.dirname(out), { recursive: true });
  await fs.writeFile(out, await sharp(image).webp(options).toBuffer());
  const o = await sharp(out).metadata();
  console.log(`${path.relative(__dirname, out)}: ${kindName}, ${m.width} x ${m.height} -> ${o.width} x ${o.height}`);
}

main().catch(error => { console.error(error.message); process.exitCode = 1; });
