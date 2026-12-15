// Builds the art pack from the generated artwork in source/, which ingest.cjs stores there and this script never changes.
// It writes one lossless WebP per sprite, the manifest (manifest.json) that the client's draw.mjs reads, and preview images.
//
//   node pack.cjs
const fs = require('node:fs/promises');
const path = require('node:path');
const sharp = require('sharp');
const root = __dirname;
// The size of the character canvas in px: every layer of a character (the base, the hands and each garment) is a frame
// this size.
const W = 128, H = 176;
const directions = ['south', 'west', 'east', 'north'];
const transparent = { r: 0, g: 0, b: 0, alpha: 0 };
// The path of a source image, as ingest.cjs stores it.
const sourceFile = name => path.join(root, 'source', name + '.webp');
const canvas = (w, h, background = transparent) => sharp({ create: { width: w, height: h, channels: 4, background } });
// The crop sprites: [crop, growth stage, max width, max height], in px at the 64 px reference tile.
// A crop grows from a sprout, which all crops share (crop null), to its growing stage, and then to ripe.
// No stage is wider than a tile (64 px).
const crops = [
  ['carrot', 'ripe', 64, 96], ['tomato', 'ripe', 64, 96], ['pumpkin', 'ripe', 64, 96], ['pink-flower', 'ripe', 64, 96],
  [null, 'sprout', 36, 40],
  ['carrot', 'growing', 48, 64], ['tomato', 'growing', 56, 80], ['pumpkin', 'growing', 56, 64],
  ['pink-flower', 'growing', 56, 72]
];
const cropNames = ['carrot', 'tomato', 'pumpkin', 'pink-flower'];
// The obstacles over several tiles: [name, max width, max height, footprint in tiles], in px at the 64 px reference tile.
// The big tree's canopy is wider than its 2 x 2 footprint and stands tall over it, in the same proportions as the 1 x 1 trees
// have to their tile.
const bigProps = [['big-tree', 200, 200, [2, 2]]];
// The box that the merchant's sprite is fitted inside, [width, height] in px at the 64 px reference tile.
// It is as wide as the merchant's footprint of MERCHANT_FOOTPRINT tiles, and as tall as the art is at that width.
const MERCHANT = [128, 208];
const MERCHANT_FOOTPRINT = [2, 2];
// Item icons are ICON px square, with the art centred inside a clear margin of ICON_PAD px.
const ICON = 96, ICON_PAD = 4;
// The items whose icon is a source of its own, rather than a garment's south view.
const iconItems = ['carrot', 'tomato', 'pumpkin', 'pink-flower', 'carrot-seeds', 'tomato-seeds', 'pumpkin-seeds', 'pink-flower-seeds'];
// The manifest's entries, by sprite id.
const assets = {};
// Every sprite made so far, as PNG in memory, by sprite id.
const pngs = {};
// The base character's hands, as polygons in px on the character canvas, one list per direction (in the order of
// `directions`).
// The hands layer is the base with everything outside these polygons made transparent, and it is drawn over the top,
// bottom and feet garments.
const handPolygons = [
  [[[31,106],[42,110],[42,116],[39,121],[33,120],[29,115]], [[88,110],[98,106],[100,115],[95,120],[89,120],[86,116]]],
  [[[58,108],[77,108],[77,116],[73,122],[63,124],[57,119],[55,114]]],
  [[[53,108],[73,108],[75,114],[72,122],[64,125],[57,121],[53,116]]],
  [[[31,106],[42,110],[42,116],[38,121],[32,120],[29,114]], [[87,110],[97,106],[99,114],[95,120],[89,120],[86,115]]]
];

/** Whether the point (x, y) is inside the polygon, by the even-odd rule (ray casting). */
function inside(x, y, polygon) {
  let result = false;
  for (let i = 0, j = polygon.length - 1; i < polygon.length; j = i++) {
    const [xi, yi] = polygon[i], [xj, yj] = polygon[j];
    if ((yi > y) !== (yj > y) && x < (xj - xi) * (y - yi) / (yj - yi) + xi) result = !result;
  }
  return result;
}

/** Cuts cell number `index` out of a source sheet of `cols` x `rows` equal cells, numbered row by row, as PNG. */
async function cell(file, index, cols, rows = 1) {
  const image = sharp(sourceFile(file));
  const m = await image.metadata();
  const x = Math.round((index % cols) * m.width / cols);
  const y = Math.round(Math.floor(index / cols) * m.height / rows);
  const right = Math.round((index % cols + 1) * m.width / cols);
  const bottom = Math.round((Math.floor(index / cols) + 1) * m.height / rows);
  return image.extract({ left: x, top: y, width: right - x, height: bottom - y }).png().toBuffer();
}

/** RGB (0-255) to hue (degrees), saturation and lightness (0-1). */
function rgbToHsl(r, g, b) {
  r /= 255; g /= 255; b /= 255;
  const max = Math.max(r, g, b), min = Math.min(r, g, b), l = (max + min) / 2, d = max - min;
  if (d === 0) return [0, 0, l];
  const s = d / (1 - Math.abs(2 * l - 1));
  const h = max === r ? ((g - b) / d + 6) % 6 : max === g ? (b - r) / d + 2 : (r - g) / d + 4;
  return [h * 60, s, l];
}

function hslToRgb(h, s, l) {
  const c = (1 - Math.abs(2 * l - 1)) * s, x = c * (1 - Math.abs((h / 60) % 2 - 1)), m = l - c / 2;
  const [r, g, b] = h < 60 ? [c, x, 0] : h < 120 ? [x, c, 0] : h < 180 ? [0, c, x] : h < 240 ? [0, x, c] : h < 300 ? [x, 0, c] : [c, 0, x];
  return [Math.round((r + m) * 255), Math.round((g + m) * 255), Math.round((b + m) * 255)];
}

/**
 * Recolours a garment.
 * The pixels of its cloth are those within `range` degrees of the cloth's `hue`, and at least `minSat` saturated and
 * `minLight` light, which leaves out the dark outline, the buttons and a pale sole.
 * Their hue is rotated by `shift` degrees, and their saturation and lightness are scaled by `sat` and `light`.
 * The shape, the relative shading and the alpha stay as they were, so the recoloured garment fits exactly where the
 * original does.
 */
async function recolour(png, { hue, range = 40, shift, sat = 1, light = 1, minSat = 0.15, minLight = 0.08 }) {
  const { data, info } = await sharp(png).ensureAlpha().raw().toBuffer({ resolveWithObject: true });
  for (let i = 0; i < data.length; i += 4) {
    if (data[i + 3] === 0) continue;
    const [h, s, l] = rgbToHsl(data[i], data[i + 1], data[i + 2]);
    if (Math.abs(((h - hue + 540) % 360) - 180) > range || s < minSat || l < minLight) continue;
    [data[i], data[i + 1], data[i + 2]] = hslToRgb((h + shift + 360) % 360, Math.min(1, s * sat), Math.min(1, l * light));
  }
  return sharp(data, { raw: info }).png().toBuffer();
}

/** Snaps the near-opaque body that Codex's image generator leaves at alpha 240-254 to fully opaque. */
async function snapAlpha(png) {
  const { data, info } = await sharp(png).ensureAlpha().raw().toBuffer({ resolveWithObject: true });
  for (let i = 3; i < data.length; i += 4) if (data[i] >= 240) data[i] = 255;
  return sharp(data, { raw: info }).png().toBuffer();
}

/** The bounding box of the pixels that are more than faintly opaque (alpha above 20). Throws if there are none. */
async function bounds(png) {
  const { data, info } = await sharp(png).ensureAlpha().raw().toBuffer({ resolveWithObject: true });
  let x0 = info.width, y0 = info.height, x1 = 0, y1 = 0;
  for (let y = 0; y < info.height; y++) for (let x = 0; x < info.width; x++) {
    if (data[(y * info.width + x) * 4 + 3] > 20) {
      x0 = Math.min(x0, x); y0 = Math.min(y0, y); x1 = Math.max(x1, x); y1 = Math.max(y1, y);
    }
  }
  if (x0 > x1) throw new Error('Empty sprite');
  return { left: x0, top: y0, width: x1 - x0 + 1, height: y1 - y0 + 1 };
}

/** The art trimmed to its bounds, stretched to fill `box` ([x, y, w, h]), and placed on a character canvas. */
async function fitted(png, box) {
  const b = await bounds(png);
  const [x, y, w, h] = box;
  const part = await sharp(png).extract(b).resize(w, h, { fit: 'fill' }).png().toBuffer();
  return canvas(W, H).composite([{ input: part, left: x, top: y }]).png().toBuffer();
}

/**
 * Finds the base character's "shoe line" in one direction: the row just below the lowest row that still shows the cream gown.
 * It scans upwards from the feet anchor (row 152), and takes any mostly opaque pixel that is light (an average channel
 * value above 200) as the gown.
 * Below the shoe line, the base shows only its shoes, and bottom garments end there.
 */
async function shoeLine(basePng) {
  const { data, info } = await sharp(basePng).ensureAlpha().raw().toBuffer({ resolveWithObject: true });
  for (let y = 152; y > 0; y--) for (let x = 0; x < info.width; x++) {
    const i = (y * info.width + x) * 4;
    if (data[i + 3] > 128 && (data[i] + data[i + 1] + data[i + 2]) / 3 > 200) return y + 1;
  }
  throw new Error('No gown found above the feet');
}

/**
 * Cuts a bottom garment off at row `line`, so that it ends at the top of the shoes, and the feet garment drawn over it
 * doesn't sit on a trouser leg.
 * The new hem gets an outline in the garment's own outline colour, which is the mean colour of the lowest opaque pixel in each
 * column of the original.
 * The outline colour is blended in fully on the last `rows` rows above the cut, and at half strength on the `rows` rows
 * above those.
 */
async function hemAt(png, line, rows = 1) {
  const { data, info } = await sharp(png).ensureAlpha().raw().toBuffer({ resolveWithObject: true });
  const W0 = info.width, at = (x, y) => (y * W0 + x) * 4;
  const outline = [0, 0, 0];
  let n = 0;
  for (let x = 0; x < W0; x++) for (let y = info.height - 1; y >= 0; y--) {
    if (data[at(x, y) + 3] > 200) { for (let c = 0; c < 3; c++) outline[c] += data[at(x, y) + c]; n++; break; }
  }
  if (n > 0) for (let c = 0; c < 3; c++) outline[c] /= n;
  for (let y = line; y < info.height; y++) for (let x = 0; x < W0; x++) data[at(x, y) + 3] = 0;
  for (let r = 0; r < 2 * rows; r++) for (let x = 0; x < W0; x++) {
    const y = line - 1 - r, k = r < rows ? 1 : 0.5;
    if (y < 0) continue;
    const i = at(x, y);
    if (data[i + 3] === 0) continue;
    for (let c = 0; c < 3; c++) data[i + c] = Math.round(data[i + c] * (1 - k) + outline[c] * k);
  }
  return sharp(data, { raw: info }).png().toBuffer();
}

/**
 * Makes a garment's worn frame at its source's resolution, for its item icon.
 * It is the same processing as the worn frame's, at a larger scale: the art is fitted into the frame's `box` and placed on the
 * frame's canvas, both scaled by a factor k, and a bottom garment is cut at the shoe line `hemLine` (null for the other slots).
 * k is the largest factor at which the art isn't scaled up along either axis, so the art keeps its own size along one axis
 * and is shrunk along the other.
 * Throws if the art would still be smaller than the icon it is shrunk into, so that no icon is ever scaled up.
 */
async function wornAtSource(png, box, hemLine) {
  const b = await bounds(png);
  const [x, y, w, h] = box;
  const k = Math.min(b.width / w, b.height / h);
  const pw = Math.round(w * k), ph = Math.round(h * k);
  if (Math.max(pw, ph) < ICON - 2 * ICON_PAD) throw new Error(`Garment art ${pw} x ${ph} is smaller than its icon`);
  const part = await sharp(png).extract(b).resize(pw, ph, { fit: 'fill', kernel: 'lanczos3' }).png().toBuffer();
  const left = Math.round(x * k), top = Math.round(y * k);
  let art = await canvas(Math.max(Math.ceil(W * k), left + pw), Math.max(Math.ceil(H * k), top + ph))
    .composite([{ input: part, left, top }]).png().toBuffer();
  if (hemLine != null) art = await hemAt(art, Math.round(hemLine * k), Math.max(1, Math.round(k)));
  return art;
}

/** Makes an item icon: the art trimmed to its bounds, and centred in an ICON px square inside a clear margin of ICON_PAD px. */
async function squareIcon(png) {
  const trimmed = await sharp(png).extract(await bounds(png)).png().toBuffer();
  const inner = ICON - 2 * ICON_PAD;
  const scaled = await sharp(trimmed).resize(inner, inner, { fit: 'inside', kernel: 'lanczos3' }).png().toBuffer();
  const m = await sharp(scaled).metadata();
  return canvas(ICON, ICON).composite([{ input: scaled, left: Math.round((ICON - m.width) / 2), top: Math.round((ICON - m.height) / 2) }]).png().toBuffer();
}

/**
 * Saves one sprite of the pack.
 * It is written to `name` (its path without an extension, relative to this directory) as lossless WebP, which the client
 * loads as it is.
 * It is also kept as PNG in memory for the rest of the run, and listed in the manifest under `id` with its size and `extra`.
 */
async function save(id, png, name, extra = {}) {
  const file = name + '.webp';
  await fs.mkdir(path.dirname(path.join(root, file)), { recursive: true });
  await fs.writeFile(path.join(root, file), await sharp(png).webp({ lossless: true, effort: 6 }).toBuffer());
  const m = await sharp(png).metadata();
  pngs[id] = png;
  assets[id] = { file, width: m.width, height: m.height, ...extra };
}

// The folders pack.cjs writes the sprites to.
const outputDirs = ['terrain', 'props', 'characters', 'clothing', 'icons'];

async function main() {
  // Empty the output folders first, so that no sprite outlives its source.
  for (const dir of outputDirs) await fs.rm(path.join(root, dir), { recursive: true, force: true });
  // Each terrain tile is its source scaled to 64 px and three mirror images of it, as the four quadrants of a 128 px tile.
  // The mirroring makes the tile's opposite edges match, so it repeats seamlessly without repainting the artwork.
  for (const name of ['grass', 'dirt', 'soil', 'water']) {
    const q = await sharp(sourceFile(name)).resize(64, 64).removeAlpha().png().toBuffer();
    const parts = [q, await sharp(q).flop().png().toBuffer(), await sharp(q).flip().png().toBuffer(), await sharp(q).flip().flop().png().toBuffer()];
    const tile = await canvas(128, 128).composite(parts.map((input, i) => ({ input, left: (i % 2) * 64, top: Math.floor(i / 2) * 64 }))).png().toBuffer();
    await save('terrain.' + name, tile, 'terrain/' + name, { tileSize: [64, 64], repeat: true, blocked: name === 'water' });
  }
  // The 4 x 2 sheet of props, one cell per prop, row by row: [name, max width, max height, blocked]. The game doesn't use
  // the sheet's third cell, a small rock, so it isn't packed.
  const props = [
    ['deciduous-tree', 112, 144, true], ['pine-tree', 100, 160, true],
    null, ['boulder', 84, 64, true],
    ['cliff', 128, 128, true], ['wildflowers', 30, 28, false],
    ['grass-tuft', 24, 20, false], ['ownership-sign', 48, 52, false]
  ];
  for (let i = 0; i < props.length; i++) {
    if (!props[i]) continue;
    const [name, w, h, blocked] = props[i];
    const p = await cell('props', i, 4, 2);
    const b = await bounds(p);
    const sprite = await sharp(p).extract(b).resize(w, h, { fit: 'inside' }).extend({ top: 2, bottom: 2, left: 2, right: 2, background: transparent }).png().toBuffer();
    const m = await sharp(sprite).metadata();
    await save('prop.' + name, sprite, 'props/' + name, { anchor: [Math.round(m.width / 2), m.height - 3], blocked, footprint: name === 'cliff' ? [2, 1] : [1, 1] });
  }
  // The merchant: a market booth with the merchant behind its counter, as one sprite from a source of its own.
  // The source is from Codex's image generator, so its near-opaque body is snapped to fully opaque.
  // The client draws the sprite once over the merchant's footprint of 2 x 2 tiles, as it draws a prop over several tiles.
  // The sprite's anchor is the base centre of its front, which the client puts at the middle of the footprint's bottom row.
  // The sprite is at most MERCHANT[0] px wide (the footprint's width) and MERCHANT[1] px tall.
  {
    const p = await fs.readFile(sourceFile('merchant'));
    const trimmed = await snapAlpha(await sharp(p).extract(await bounds(p)).png().toBuffer());
    const scaled = await snapAlpha(await sharp(trimmed).resize(MERCHANT[0], MERCHANT[1], { fit: 'inside', kernel: 'lanczos3' }).png().toBuffer());
    const sprite = await sharp(scaled).extend({ top: 2, bottom: 2, left: 2, right: 2, background: transparent }).png().toBuffer();
    const m = await sharp(sprite).metadata();
    await save('prop.merchant', sprite, 'props/merchant', { anchor: [Math.round(m.width / 2), m.height - 3], blocked: true, footprint: MERCHANT_FOOTPRINT });
  }
  // The base character, one cell per direction: the art is scaled to 128 px tall, keeping its proportions, and centred on the
  // character canvas from row 24.
  // The hands layer is cut out of each direction's base (handPolygons).
  const baseBoxes = [];
  for (let i = 0; i < 4; i++) {
    const p = await cell('base', i, 4);
    const b = await bounds(p);
    const width = Math.round(b.width * 128 / b.height);
    const box = [Math.round((W - width) / 2), 24, width, 128];
    baseBoxes.push(box);
    await save('base.' + directions[i], await fitted(p, box), 'characters/base-' + directions[i], { anchor: [64, 152], direction: directions[i], animation: 'idle' });
    const { data, info } = await sharp(pngs['base.' + directions[i]]).raw().toBuffer({ resolveWithObject: true });
    for (let y = 0; y < H; y++) for (let x = 0; x < W; x++) {
      if (!handPolygons[i].some(polygon => inside(x + 0.5, y + 0.5, polygon))) data[(y * W + x) * 4 + 3] = 0;
    }
    await save('hands.' + directions[i], await sharp(data, { raw: info }).png().toBuffer(), 'characters/hands-' + directions[i], { anchor: [64, 152], direction: directions[i], layer: 'hands' });
  }
  // The garments, by name:
  // - `slot` is where the garment is worn: head, top, bottom or feet.
  // - A garment has a source strip of four directions (source/<name>.webp), and `boxes`: one box per direction, which the
  //   garment's trimmed art is fitted into.
  //   A box is either [x, y, w, h], placed by hand, or { cx, top | bottom, w | h }: centred on cx, with its other dimension
  //   from the art's own aspect ratio.
  //   `boxes` may instead name another garment whose boxes it shares.
  // - A garment with `from` has no source of its own: it takes the art and the boxes of the garment it names, in the colours
  //   that `recolour` gives it.
  // - `snapAlpha` marks the garments from Codex's image generator, whose near-opaque body is snapped to fully opaque.
  // - `eraseUnder` is, per direction, a rectangle of the layers beneath that is cleared before the garment is drawn, so that
  //   they don't show around it.
  const clothes = {
    'straw-hat': { slot: 'head', boxes: [[15, 8, 98, 44], [15, 8, 98, 47], [15, 8, 98, 47], [15, 8, 98, 44]] },
    'blue-cap': { slot: 'head', boxes: [[27, 12, 74, 43], [25, 12, 78, 43], [25, 12, 78, 43], [27, 12, 74, 43]] },
    'coral-tunic': { slot: 'top', boxes: [[30, 78, 68, 59], [40, 78, 48, 59], [40, 78, 48, 59], [30, 78, 68, 59]] },
    'blue-overalls': { slot: 'bottom', boxes: [[35, 80, 58, 68], [42, 80, 44, 68], [42, 80, 44, 68], [35, 80, 58, 68]], eraseUnder: [[28, 121, 72, 19], [30, 124, 68, 16], [30, 124, 68, 16], [28, 121, 72, 19]] },
    'rain-boots': { slot: 'feet', boxes: [[39, 132, 50, 22], [42, 132, 44, 22], [43, 132, 44, 22], [39, 132, 50, 22]] },
    'wool-beanie': { slot: 'head', snapAlpha: true, boxes: [{ cx: 64, top: 5, w: 70 }, { cx: 63, top: 5, w: 74 }, { cx: 65, top: 5, w: 74 }, { cx: 64, top: 5, w: 70 }] },
    'plaid-shirt': { slot: 'top', snapAlpha: true, boxes: 'coral-tunic' },
    'work-trousers': { slot: 'bottom', snapAlpha: true, boxes: [{ cx: 64, top: 108, h: 40 }, { cx: 64, top: 108, h: 40 }, { cx: 64, top: 108, h: 40 }, { cx: 64, top: 108, h: 40 }] },
    'leather-boots': { slot: 'feet', snapAlpha: true, boxes: [{ cx: 64, bottom: 154, h: 26 }, { cx: 62, bottom: 154, h: 26 }, { cx: 66, bottom: 154, h: 26 }, { cx: 64, bottom: 154, h: 26 }] },
    'red-cap': { slot: 'head', from: 'blue-cap', recolour: { hue: 225, range: 45, shift: 130, sat: 1.1, light: 1.35 } },
    'sage-tunic': { slot: 'top', from: 'coral-tunic', recolour: { hue: 5, range: 25, shift: 100, sat: 0.32, light: 0.88, minLight: 0.3 } },
    'sky-tunic': { slot: 'top', from: 'coral-tunic', recolour: { hue: 5, range: 25, shift: 200, sat: 0.7, light: 1.05, minLight: 0.3 } },
    'brown-overalls': { slot: 'bottom', from: 'blue-overalls', recolour: { hue: 215, range: 40, shift: 175, sat: 0.55, light: 0.9 } },
    'mustard-boots': { slot: 'feet', from: 'rain-boots', recolour: { hue: 130, range: 40, shift: -80, sat: 1.4, light: 2.3 } }
  };
  // The shoe line per direction: the row where the base's gown ends and only its shoes remain.
  const shoeLines = [];
  for (const direction of directions) shoeLines.push(await shoeLine(pngs['base.' + direction]));
  // The garments' frames, one per direction: each is cut from the garment's strip, snapped and recoloured as marked, fitted
  // into its box, and, for a bottom garment, cut off at the shoe line.
  // wornSouth holds each garment's south frame at its source's resolution, for its item icon.
  const wornSouth = {};
  for (const [name, item] of Object.entries(clothes)) for (let i = 0; i < 4; i++) {
    const base = item.from ? clothes[item.from] : item;
    let p = await cell(item.from ?? name, i, 4);
    if (item.snapAlpha) p = await snapAlpha(p);
    if (item.recolour) p = await recolour(p, item.recolour);
    let box = (typeof base.boxes === 'string' ? clothes[base.boxes].boxes : base.boxes)[i];
    if (!Array.isArray(box)) {
      const g = await bounds(p);
      const w = box.w ?? Math.round(box.h * g.width / g.height), h = box.h ?? Math.round(box.w * g.height / g.width);
      box = [Math.round(box.cx - w / 2), box.top ?? box.bottom - h, w, h];
    }
    const extra = { anchor: [64, 152], slot: item.slot, direction: directions[i] };
    // A bottom garment ends at the shoe line, and what it erases of the gown ends there too, so that the shoes stay whole.
    if (base.eraseUnder) {
      const [x, y, w, h] = base.eraseUnder[i];
      extra.eraseUnder = [[x, y, w, Math.min(h, shoeLines[i] - y)]];
    }
    let art = await fitted(p, box);
    if (item.slot === 'bottom') art = await hemAt(art, shoeLines[i]);
    await save(name + '.' + directions[i], art, 'clothing/' + name + '-' + directions[i], extra);
    if (directions[i] === 'south') wornSouth[name] = await wornAtSource(p, box, item.slot === 'bottom' ? shoeLines[i] : null);
  }
  // A feet garment replaces the base's shoes by erasing them before it is drawn.
  // It erases them across their width, from the lowest row that any top or bottom garment reaches downwards, so that the
  // shoes don't show around a boot, and no tunic hem is cut.
  for (let i = 0; i < 4; i++) {
    let below = shoeLines[i];
    for (const [name, item] of Object.entries(clothes)) {
      if (item.slot !== 'top' && item.slot !== 'bottom') continue;
      const b = await bounds(pngs[name + '.' + directions[i]]);
      below = Math.max(below, b.top + b.height);
    }
    const shoes = await bounds(await sharp(pngs['base.' + directions[i]]).extract({ left: 0, top: below, width: W, height: H - below }).png().toBuffer());
    for (const [name, item] of Object.entries(clothes)) {
      if (item.slot === 'feet') assets[name + '.' + directions[i]].eraseUnder = [[shoes.left, below, shoes.width, H - below]];
    }
  }
  // The garments' item icons, each showing the garment alone as it is worn, facing the camera, without the base character.
  // An icon is the garment's south frame, with all its processing (fitting, shoe-line cut, recolouring and alpha snapping),
  // made at its source's resolution and then scaled down, so that a small garment's icon is as sharp as a large one's.
  // The hands layer, which is drawn over the worn garment, isn't cut out of the icon, so the icon shows the whole garment.
  // The icon is trimmed to the garment and centred in a square (icons/<name>.webp, which the web client serves), for the
  // inventory, the other item lists and the map's ground stacks.
  for (const name of Object.keys(clothes)) {
    await save('icon.' + name, await squareIcon(wornSouth[name]), 'icons/' + name, { group: 'icons' });
  }
  // The other items' icons: the harvested produce, and a seed packet per crop that shows that crop's produce.
  // Each is generated as an icon of its own (source/<name>.webp) by Codex's image generator, so its near-opaque body is
  // snapped to fully opaque.
  for (const name of iconItems) {
    const p = await snapAlpha(await fs.readFile(sourceFile(name)));
    await save('icon.' + name, await squareIcon(p), 'icons/' + name, { group: 'icons' });
  }
  // The crops, which stand on a tilled-soil tile, and are about a tile wide when ripe.
  // Each source is one plant, framed tightly, so the sprite is the source's trimmed bounds, scaled.
  // The near-opaque body is snapped to fully opaque both before and after scaling.
  for (const [crop, stage, w, h] of crops) {
    // The sprout is shared by every crop, so it has no crop name.
    const name = crop ? crop + '-' + stage : stage;
    const p = await fs.readFile(sourceFile('crop-' + name));
    const trimmed = await snapAlpha(await sharp(p).extract(await bounds(p)).png().toBuffer());
    const scaled = await snapAlpha(await sharp(trimmed).resize(w, h, { fit: 'inside' }).png().toBuffer());
    const sprite = await sharp(scaled).extend({ top: 2, bottom: 2, left: 2, right: 2, background: transparent }).png().toBuffer();
    const m = await sharp(sprite).metadata();
    const extra = crop ? { group: 'crops', crop, stage } : { group: 'crops', stage };
    await save('crop.' + name, sprite, 'props/crop-' + name, { ...extra, anchor: [Math.round(m.width / 2), m.height - 3], blocked: false, footprint: [1, 1] });
  }
  // The obstacles drawn as one sprite over a footprint of several tiles (bigProps), each from a source of its own.
  // The sources are from Codex's image generator, so their near-opaque body is snapped to fully opaque before and after
  // scaling.
  // The anchor is the sprite's base centre, which the client puts at the middle of the footprint's bottom row.
  for (const [name, w, h, footprint] of bigProps) {
    const p = await fs.readFile(sourceFile(name));
    const trimmed = await snapAlpha(await sharp(p).extract(await bounds(p)).png().toBuffer());
    const scaled = await snapAlpha(await sharp(trimmed).resize(w, h, { fit: 'inside', kernel: 'lanczos3' }).png().toBuffer());
    const sprite = await sharp(scaled).extend({ top: 2, bottom: 2, left: 2, right: 2, background: transparent }).png().toBuffer();
    const m = await sharp(sprite).metadata();
    await save('prop.' + name, sprite, 'props/' + name, { anchor: [Math.round(m.width / 2), m.height - 3], blocked: true, footprint });
  }
  await fs.writeFile(path.join(root, 'manifest.json'), JSON.stringify({ tileSize: 64, characterFrame: [W, H], characterAnchor: [64, 152], directions, layerOrder: ['base', 'top', 'bottom', 'feet', 'hands', 'head'], assets }, null, 2) + '\n');
  await previews();
  console.log(JSON.stringify({ assets: Object.keys(assets).length, baseBoxes }));
}

/**
 * Composes the base character facing `direction` for the previews, wearing the garments in `outfit` in the order given,
 * with the hands over them.
 */
async function compositeCharacter(direction, outfit) {
  let result = pngs['base.' + direction];
  for (const name of outfit) {
    const a = assets[name + '.' + direction];
    if (a.eraseUnder) {
      const { data, info } = await sharp(result).ensureAlpha().raw().toBuffer({ resolveWithObject: true });
      for (const [x, y, w, h] of a.eraseUnder) for (let py = y; py < y + h; py++) for (let px = x; px < x + w; px++) data[(py * info.width + px) * 4 + 3] = 0;
      result = await sharp(data, { raw: info }).png().toBuffer();
    }
    result = await sharp(result).composite([{ input: pngs[name + '.' + direction] }]).png().toBuffer();
  }
  return sharp(result).composite([{ input: pngs['hands.' + direction] }]).png().toBuffer();
}

async function previews() {
  // The wardrobe preview (preview-wardrobe.png): one row per outfit, and one column per direction.
  // Each outfit lists its garments in layer order (top, bottom, feet, head), because compositeCharacter draws them in the
  // order given.
  // The first five rows wear only the first five garments of `clothes`, and the last four rows show all the others.
  const outfits = [[], ['straw-hat'], ['coral-tunic', 'rain-boots', 'blue-cap'], ['blue-overalls', 'rain-boots', 'straw-hat'], ['coral-tunic', 'blue-overalls', 'rain-boots', 'blue-cap'],
    ['plaid-shirt', 'work-trousers', 'leather-boots', 'wool-beanie'], ['sage-tunic', 'brown-overalls', 'mustard-boots', 'red-cap'],
    ['sky-tunic', 'work-trousers', 'mustard-boots', 'straw-hat'], ['plaid-shirt', 'brown-overalls', 'leather-boots', 'red-cap']];
  const layers = [];
  for (let row = 0; row < outfits.length; row++) for (let col = 0; col < 4; col++) {
    const p = await compositeCharacter(directions[col], outfits[row]);
    layers.push({ input: p, left: col * 144 + 16, top: row * 184 + 8 });
  }
  await canvas(592, outfits.length * 184 + 8, '#e9efdf').composite(layers).png().toFile(path.join(root, 'preview-wardrobe.png'));
  // The icon preview (preview-icons.png): the item icons in rows of ICONS_PER_ROW, each at full size, at the inventory's size
  // (48 px) and at the map's (24 px).
  const ICONS_PER_ROW = 10;
  const icons = Object.keys(assets).filter(id => assets[id].group === 'icons');
  const iconLayers = [];
  for (let i = 0; i < icons.length; i++) {
    const left = 8 + (i % ICONS_PER_ROW) * 104, top = Math.floor(i / ICONS_PER_ROW) * 200;
    iconLayers.push({ input: pngs[icons[i]], left, top: top + 8 });
    iconLayers.push({ input: await sharp(pngs[icons[i]]).resize(48, 48).png().toBuffer(), left: left + 24, top: top + 112 });
    iconLayers.push({ input: await sharp(pngs[icons[i]]).resize(24, 24).png().toBuffer(), left: left + 36, top: top + 168 });
  }
  const iconRows = Math.ceil(icons.length / ICONS_PER_ROW);
  await canvas(8 + Math.min(icons.length, ICONS_PER_ROW) * 104, iconRows * 200, '#e9efdf').composite(iconLayers).png().toFile(path.join(root, 'preview-icons.png'));
  // The terrain preview (preview-terrain.png): each terrain texture repeated 3 x 3, to show that it repeats seamlessly.
  const terrainLayers = [];
  for (let i = 0; i < 4; i++) for (let y = 0; y < 3; y++) for (let x = 0; x < 3; x++) {
    terrainLayers.push({ input: pngs['terrain.' + ['grass', 'dirt', 'soil', 'water'][i]], left: (i % 2) * 384 + x * 128, top: Math.floor(i / 2) * 384 + y * 128 });
  }
  await canvas(768, 768).composite(terrainLayers).png().toFile(path.join(root, 'preview-terrain.png'));
  // The scene preview (preview-scene.png): a field of 20 x 12 tiles with a path and a soil plot, some props and three
  // characters, at the 64 px reference tile.
  const scene = [];
  for (let y = 0; y < 12; y++) for (let x = 0; x < 20; x++) {
    const terrain = y === 2 ? 'dirt' : (x >= 3 && x < 13 && y >= 5 && y < 10 ? 'soil' : 'grass');
    scene.push({ input: await sharp(pngs['terrain.' + terrain]).resize(64, 64).png().toBuffer(), left: x * 64, top: y * 64 });
  }
  // A faint tile grid, drawn as a layer of its own, as the client draws one over its map: the ground tiles have no grid
  // baked in.
  const grid = Buffer.alloc(1280 * 768 * 4);
  for (let y = 0; y < 768; y++) for (let x = 0; x < 1280; x++) if (x % 64 === 0 || y % 64 === 0) {
    const offset = (y * 1280 + x) * 4;
    grid[offset] = 65; grid[offset + 1] = 93; grid[offset + 2] = 39; grid[offset + 3] = 45;
  }
  scene.push({ input: await sharp(grid, { raw: { width: 1280, height: 768, channels: 4 } }).png().toBuffer(), left: 0, top: 0 });
  const objects = [
    ['prop.deciduous-tree', 1120, 200], ['prop.pine-tree', 112, 590],
    ['prop.wildflowers', 1160, 450],
    ['prop.ownership-sign', 220, 340]
  ];
  for (const [id, x, y] of objects) {
    const a = assets[id];
    scene.push({ input: pngs[id], left: x - a.anchor[0], top: y - a.anchor[1] });
  }
  for (const [direction, outfit, x, y] of [
    ['south', [], 410, 290], ['west', ['coral-tunic', 'rain-boots', 'blue-cap'], 900, 280],
    ['east', ['blue-overalls', 'rain-boots', 'straw-hat'], 900, 540]
  ]) scene.push({ input: await compositeCharacter(direction, outfit), left: x - 64, top: y - 152 });
  await canvas(1280, 768).composite(scene).png().toFile(path.join(root, 'preview-scene.png'));
  // The crop preview (preview-crops.png): crops on tilled soil at the reference scale, each at its tile's ground centre, next
  // to a character.
  // The top row is grass, for the tall crops below it to stand up into.
  // The objects are drawn top row first, as the map's depth order draws them.
  const plot = [];
  for (let y = 0; y < 5; y++) for (let x = 0; x < 6; x++) {
    const terrain = x >= 1 && x < 4 && y >= 2 && y < 4 ? 'soil' : 'grass';
    plot.push({ input: await sharp(pngs['terrain.' + terrain]).resize(64, 64).png().toBuffer(), left: x * 64, top: y * 64 });
  }
  const plotObjects = [
    ['prop.grass-tuft', 5, 1],
    ['crop.carrot-ripe', 1, 2], ['crop.tomato-ripe', 2, 2], ['crop.pumpkin-ripe', 3, 2],
    ['crop.pumpkin-ripe', 1, 3], ['crop.carrot-ripe', 2, 3], ['crop.tomato-ripe', 3, 3],
    ['prop.wildflowers', 0, 4]
  ];
  for (const [id, tx, ty] of plotObjects) {
    const a = assets[id];
    plot.push({ input: pngs[id], left: Math.round((tx + 0.5) * 64) - a.anchor[0], top: Math.round((ty + 0.5) * 64) - a.anchor[1] });
  }
  plot.push({ input: await compositeCharacter('west', ['blue-overalls', 'rain-boots', 'straw-hat']), left: 4.5 * 64 - 64, top: 3.5 * 64 - 152 });
  await canvas(384, 320).composite(plot).png().toFile(path.join(root, 'preview-crops.png'));
  // The growth stage preview (preview-crop-stages.png): one row per crop, with its sprout, growing and ripe stages on soil,
  // then the growing stage again on grass for contrast, and a character for scale.
  // The top row is grass, for the first crop to stand up into.
  // The rows are drawn top row first, so a tall crop stands in front of the row above it, as on the map.
  const stages = [];
  for (let y = 0; y <= cropNames.length; y++) for (let x = 0; x < 5; x++) {
    stages.push({ input: await sharp(pngs['terrain.' + (x < 3 && y > 0 ? 'soil' : 'grass')]).resize(64, 64).png().toBuffer(), left: x * 64, top: y * 64 });
  }
  for (let y = 0; y < cropNames.length; y++) {
    const row = ['crop.sprout', 'crop.' + cropNames[y] + '-growing', 'crop.' + cropNames[y] + '-ripe', 'crop.' + cropNames[y] + '-growing'];
    for (let x = 0; x < row.length; x++) {
      const a = assets[row[x]];
      stages.push({ input: pngs[row[x]], left: Math.round((x + 0.5) * 64) - a.anchor[0], top: Math.round((y + 1.5) * 64) - a.anchor[1] });
    }
  }
  stages.push({ input: await compositeCharacter('south', []), left: 4.5 * 64 - 64, top: 3.5 * 64 - 152 });
  await canvas(320, (cropNames.length + 1) * 64).composite(stages).png().toFile(path.join(root, 'preview-crop-stages.png'));
  // The merchant preview (preview-merchant.png): the merchant on its footprint of 2 x 2 tiles (columns 2-3, rows 2-3), whose
  // ground is path, as the map draws it, with a faint tile grid.
  // One character stands on the tile beside the footprint's bottom row, facing the merchant, for scale.
  // Another stands on the tile diagonally in front of the merchant, facing away, and is drawn over it, as the map's depth
  // order draws it.
  const merchantLayers = [];
  for (let y = 0; y < 5; y++) for (let x = 0; x < 6; x++) {
    const terrain = x === 0 || ((x === 2 || x === 3) && (y === 2 || y === 3)) ? 'dirt' : 'grass';
    merchantLayers.push({ input: await sharp(pngs['terrain.' + terrain]).resize(64, 64).png().toBuffer(), left: x * 64, top: y * 64 });
  }
  const merchantGrid = Buffer.alloc(384 * 320 * 4);
  for (let y = 0; y < 320; y++) for (let x = 0; x < 384; x++) if (x % 64 === 0 || y % 64 === 0) {
    const offset = (y * 384 + x) * 4;
    merchantGrid[offset] = 65; merchantGrid[offset + 1] = 93; merchantGrid[offset + 2] = 39; merchantGrid[offset + 3] = 45;
  }
  merchantLayers.push({ input: await sharp(merchantGrid, { raw: { width: 384, height: 320, channels: 4 } }).png().toBuffer(), left: 0, top: 0 });
  const merchantArt = assets['prop.merchant'];
  merchantLayers.push({ input: pngs['prop.merchant'], left: 3 * 64 - merchantArt.anchor[0], top: Math.round(3.5 * 64) - merchantArt.anchor[1] });
  merchantLayers.push({ input: await compositeCharacter('west', ['plaid-shirt', 'work-trousers', 'leather-boots', 'straw-hat']), left: 4.5 * 64 - 64, top: 3.5 * 64 - 152 });
  merchantLayers.push({ input: await compositeCharacter('north', ['coral-tunic', 'blue-overalls', 'rain-boots', 'blue-cap']), left: 1.5 * 64 - 64, top: 4.5 * 64 - 152 });
  await canvas(384, 320).composite(merchantLayers).png().toFile(path.join(root, 'preview-merchant.png'));
}

main().catch(error => { console.error(error); process.exitCode = 1; });
