# Clearing art pack

The game's visuals are deliberately simple: characters have standing poses only, with no walking animation.

Importable WebP assets. Smooth illustrated art, a shared genderless character, clothes as the only character variation, sparse meadow obstacles, and unfenced allotments. To look at the art, [generate the previews](#previews).

## Contents

| Asset | Files | Use |
| --- | --- | --- |
| Grass, dirt, tilled soil, water | `terrain/*.webp` | Four opaque 128 × 128 repeating textures; draw each at one logical tile |
| Trees, boulder, cliff, flowers, tuft, sign | `props/*.webp` | Seven transparent sprites with ground-contact anchors |
| Big tree | `props/big-tree.webp` | A big prop: one obstacle drawn as a single sprite over a 2 × 2 tile `footprint`, anchored at the base centre, which the client puts at the middle of the footprint's bottom edge. From Codex's generator |
| Ripe carrot, tomato, pumpkin, pink flower | `props/crop-*-ripe.webp` | Four transparent crop sprites, about a tile (64px) wide plus gutters and up to 96px tall, anchored at the base centre; draw one on a tilled-soil tile. Manifest ids `crop.<crop>-<stage>`, `group: "crops"` |
| Crop growth stages | `props/crop-sprout.webp`, `props/crop-*-growing.webp` | A sprout shared by every crop (36px wide, id `crop.sprout`, no `crop` field) and a middle stage per crop (48–56px wide, `crop.<crop>-growing`). Same `crops` group and base-centre anchor as the ripe sprites; growth runs sprout → growing → ripe |
| Merchant | `props/merchant.webp` | The market booth with the merchant behind its counter, one transparent sprite from Codex's generator (id `prop.merchant`). It is drawn once over the merchant's footprint of 2 × 2 tiles (`footprint` [2, 2]), anchored at the base centre of its front, which goes at the middle of the footprint's bottom row as a prop over several tiles does: fitted inside 128 × 208 px (2 tiles wide, as wide as the footprint; the current art is 128 × 203, plus gutters). The merchant is the shared character in an apron and a green feathered hat, so it reads as a shopkeeper rather than a player |
| Base character | `characters/base-*.webp` | South, west, east, north standing views, each 128 × 176 |
| Hands foreground | `characters/hands-*.webp` | Restores hands above equipped sleeves and overalls |
| Straw hat, blue cap, coral tunic, blue overalls, rain boots | `clothing/*.webp` | Five interchangeable garments, each in four directions, on the same 128 × 176 canvas |
| Wool beanie, plaid shirt, work trousers, leather boots | `clothing/*.webp` | Four garments, one per slot, from Codex's generator; same canvas and anchor |
| Red cap, sage tunic, sky tunic, brown overalls, mustard boots | `clothing/*.webp` | Recolours of the blue cap, coral tunic (two), blue overalls and rain boots, made by `pack.cjs` from their sources, so they sit exactly where the originals do |
| Item icons | `icons/*.webp` | 96 × 96 transparent icons, id `icon.<name>`, `group: "icons"`, for inventories and other item lists, and ground items on the map. One per garment: the garment as worn, facing the camera (see **Garment icons** below), trimmed to the garment and centred. One per harvested produce (carrot, tomato, pumpkin, pink flower), the picked vegetable, or a tied bunch of the flowers, on its own so that it never looks planted, and one per seed (`carrot-seeds`, ...): a seed packet showing its crop's produce, with a band in its own colour. These eight are generated as icons, trimmed and centred the same way |
| Manifest | `manifest.json` | The one hundred and eight sprites by id: each one's `file`, size, placement anchor, slot, occlusion data and footprint |
| Drawing helper | `draw.mjs` | Browser loader and clothing composition |
| Sources | `source/*.webp` | Thirty-four generator outputs, downscaled by `ingest.cjs` (see [Sources](#sources)), which `pack.cjs` makes everything else from |

Every sprite is its own lossless WebP file, which the web client loads as it is, and every foreground one has actual transparent alpha. The black shown by some image viewers is not baked into the images. The base always includes its cream gown and brown shoes. The visible body, head and face never change between outfits.

## Coordinate contract

- One logical tile is **64 × 64** at the pack's reference scale. At a 32px phone tile, draw sprites at scale 0.5.
- Character canvases are **128 × 176**, all anchored at **(64, 152)**, the feet contact point. Never independently trim or center a garment.
- Place a character at a tile center with `groundX = (tileX + 0.5) * tileSize` and the equivalent Y. Sort characters and props by this ground Y.
- Direction order is **south, west, east, north**. Only standing frames are included; walk-cycle animation is not supplied.
- Draw **base → top → bottom → feet → hands → head**. A garment's `eraseUnder` rectangles clear what lies under it before it is drawn: a bottom garment's the gown/tunic hem under trousers, and a feet garment's the base's shoes, which it replaces. Apply these to an isolated character canvas, never to the world surface. Removing the garment restores the complete base.
- **Shoe line.** In each direction, the row where the base's gown ends and only its shoes remain (y 135 for the current base, which `pack.cjs` measures from the base rather than restating). Bottom garments end there, with a hem outline in their own colour, so trousers stop at the top of the shoes and a feet garment, drawn over them, overlaps only their hem rather than a whole trouser leg. A bottom garment's `eraseUnder` stops at the shoe line, so the shoes stay whole. A feet garment's starts below the lowest row any top or bottom garment reaches, across the base shoes' width.
- **Garment icons.** A garment's icon always looks the same as the garment does when worn, facing the camera. It is the garment's south frame, made the way its packed frame is (fitted into the same box, with the shoe-line cut, recolours and alpha snapping) but at its source's resolution, then scaled down, so that no icon is ever scaled up and a small garment's (boots) is as sharp as a large one's. It is the whole garment: what the hands layer hides of it on the character (the sleeve ends of tops, the overalls' bib edge) stays in the icon. It shows only the garment, never the base.
- Prop `blocked` and `footprint` values are suggested placement metadata. Game layout/config remains authoritative for collisions. Place cliffs along the clearing's outer boundary and interior trees/rocks sparsely.
- Terrain textures have no baked grid. Draw optional grid lines once in the renderer. Soil meets grass directly; there are no allotment fences.
- Texture edges are made repeat-safe by mirrored quadrants of the original generated texture. This is suitable for tile repetition; terrain transition/shoreline autotiles are not included.
- Use normal linear image smoothing. Prop and crop sprites include a two-pixel transparent gutter on each side; for mipmapped GPU rendering, pack them with edge extrusion.

## Browser use

Serve this directory as static files, for example at `/Assets/Art/Clearing/`, which is where the web client serves it: `manifest.json`,
`draw.mjs` and the sprite folders (`terrain/`, `props/`, `characters/`, `clothing/`, `icons/`). `loadClearingArt` reads the
manifest and loads every image it names up front, in parallel, so that drawing never waits on a fetch; it fails as a whole if
any of them doesn't load, and the client then draws plain shapes. Each sprite is drawn from its own image.

The web client draws the crops from it. Each row of the game config's Crops sheet names its crop's art in its `Art` column
(`carrot` for `crop.carrot-growing` and `crop.carrot-ripe`), and the client draws it as `crop.<art>-sprout` if the pack has
one, else the shared `crop.sprout`; then `crop.<art>-growing`, smaller in the earlier growing stage; then `crop.<art>-ripe`.
A crop gets a sprout of its own by adding that sprite to the pack. The crops stand in ground-Y depth order with the props
and characters. The config build's tests (`GameConfigBuildTests`) check that every crop's art has its growing and ripe sprites here.

```js
import { loadClearingArt, composeCharacter } from '/Assets/Art/Clearing/draw.mjs';

const art = await loadClearingArt('/Assets/Art/Clearing/');
const farmer = composeCharacter(art, 'south', {
  head: 'straw-hat', bottom: 'blue-overalls', feet: 'rain-boots'
});
// Cache composed canvases by direction + equipped items; rebuild only when those change.
// Draw the character at half scale with its feet (manifest.characterAnchor) at (48, 80).
const [ax, ay] = art.manifest.characterAnchor;
ctx.drawImage(farmer, 48 - ax * 0.5, 80 - ay * 0.5, farmer.width * 0.5, farmer.height * 0.5);
```

It draws the merchant as `prop.merchant`, once over the merchant's 2 × 2 footprint and standing on its bottom row in the same ground-Y depth order, so a character
in front of the merchant covers it and one behind it is covered; without that sprite, it draws the merchant in plain shapes. The config build's tests (`GameConfigBuildTests`) check
that the pack has every prop sprite the map renderer names.

Other engines can use the sprite files with the metadata in `manifest.json`. File paths are relative to this directory.

The web client also serves `icons/`, and draws an item with the icon its Items row names in its `IconArt` column
(`straw-hat` for `icon.straw-hat`): as `icons/<name>.webp` in the page, and from the same image on the map. Items without one
keep their emoji. The config build's tests (`GameConfigBuildTests`) check that the pack has every icon the config names.

## Previews

`pack.cjs` writes a set of preview images next to it on every run, for looking at the art and checking a change to it.
They are not committed (`.gitignore` lists them), so generate them: with Node.js installed, run `npm install` once in this
directory (it installs `sharp`, the one dependency, into `node_modules/`), then `node pack.cjs`. The run also rewrites the
packed outputs, identically when the sources and `pack.cjs` are unchanged.

| Preview | Shows |
| --- | --- |
| `preview-scene.png` | A scene assembled from the actual assets: terrain, props, characters in outfits |
| `preview-wardrobe.png` | Clothing combinations on the base character, all four directions |
| `preview-icons.png` | The item icons, full size and at 48 and 24 px |
| `preview-crops.png` | Ripe crops on tilled soil next to a character |
| `preview-crop-stages.png` | Each crop's growth stages, sprout → growing → ripe |
| `preview-merchant.png` | The merchant on its 2 × 2 footprint, a character beside it and one diagonally in front |
| `preview-terrain.png` | Each terrain texture repeated 3 × 3 |

## Sources

`source/` holds what `pack.cjs` reads: the generator's outputs, downscaled and stored as WebP. The raw outputs (about
1254 px square, or 2172 × 724 for a strip of four directions, 1–1.5 MB each as PNG) are transient and not committed. A
new or revised image goes in with `ingest.cjs`, and then `pack.cjs` remakes everything from it:

```sh
node ingest.cjs <kind> <raw.png> <name>   # writes source/<name>.webp
node pack.cjs
```

On a merge conflict in what `pack.cjs` makes, such as the sprites or `manifest.json`, rerun it on the merged sources rather
than merging its output.

`ingest.cjs` scales the raw output down, with lanczos3 and its alpha kept, to its kind's longest side: 2.5 to 4.5 times
what `pack.cjs` takes from it, so that a sprite or icon made bigger in `pack.cjs` is still scaled down, never up. For a kind
whose near-opaque body `pack.cjs` snaps to opaque (alpha 240–254 from the generator), it snaps it the same way, before
and after scaling. It stores high-quality lossy WebP (quality 90, lossless alpha), except for the character strips, which
are lossless so that their edges and alignment stay exactly as generated. A raw output already within its kind's size is
stored at its own size.

| Kind | Sources | Longest side | Format | Why that size |
| --- | --- | --- | --- | --- |
| `terrain` | `grass`, `dirt`, `soil`, `water` | 256 | lossy | Scaled to a 64px quadrant of the 128px repeating tile |
| `crop` | `crop-*` | 384 | lossy | Fitted inside at most 64 × 96 (a tile wide); the plant fills most of its frame |
| `icon` | produce and seed packets | 384 | lossy | Fitted inside the 88 px within a 96px icon |
| `sprite` | `big-tree`, `merchant` | 512 | lossy | Fitted inside 200 × 200 (the tree) or 128 × 208 (the merchant) |
| `props` | `props`, a 4 × 2 sheet | raw size | lossy | Each cell is fitted at up to about a third of its size (the cliff and the trees), so it keeps little more than twice |
| `strip` | `base`, the garments | raw size | lossless | Fitted into boxes on the shared character canvas, and a garment's icon is made from its south cell at the source's resolution, where the boots are only about twice their icon's size |

Each source as stored, and what `pack.cjs` makes from it. Sprite sizes include the 2px transparent gutter on each side; the
recoloured garments (`red-cap`, `sage-tunic`, `sky-tunic`, `brown-overalls`, `mustard-boots`) are made from the
`blue-cap`, `coral-tunic`, `blue-overalls` and `rain-boots` strips.

| Source | Kind | Stored size | File | `pack.cjs` makes |
| --- | --- | --- | --- | --- |
| `base` | strip | 2172 × 724 | 391 KB | `base.*` and `hands.*`, four 128 × 176 frames each |
| `big-tree` | sprite | 512 × 512 | 37 KB | `prop.big-tree` 204 × 201 sprite |
| `blue-cap` | strip | 2172 × 724 | 164 KB | `blue-cap.*`, four 128 × 176 frames; `icon.blue-cap` 96 × 96 |
| `blue-overalls` | strip | 2172 × 724 | 391 KB | `blue-overalls.*`, four 128 × 176 frames; `icon.blue-overalls` 96 × 96 |
| `carrot-seeds` | icon | 384 × 384 | 28 KB | `icon.carrot-seeds` 96 × 96 icon |
| `carrot` | icon | 384 × 384 | 20 KB | `icon.carrot` 96 × 96 icon |
| `coral-tunic` | strip | 2172 × 724 | 183 KB | `coral-tunic.*`, four 128 × 176 frames; `icon.coral-tunic` 96 × 96 |
| `crop-carrot-growing` | crop | 384 × 384 | 28 KB | `crop.carrot-growing` 52 × 56 sprite |
| `crop-carrot-ripe` | crop | 384 × 384 | 29 KB | `crop.carrot-ripe` 68 × 58 sprite |
| `crop-pink-flower-growing` | crop | 352 × 384 | 31 KB | `crop.pink-flower-growing` 60 × 69 sprite |
| `crop-pink-flower-ripe` | crop | 288 × 384 | 31 KB | `crop.pink-flower-ripe` 68 × 84 sprite |
| `crop-pumpkin-growing` | crop | 384 × 384 | 27 KB | `crop.pumpkin-growing` 60 × 51 sprite |
| `crop-pumpkin-ripe` | crop | 384 × 384 | 29 KB | `crop.pumpkin-ripe` 68 × 64 sprite |
| `crop-sprout` | crop | 384 × 384 | 16 KB | `crop.sprout` 40 × 27 sprite |
| `crop-tomato-growing` | crop | 384 × 384 | 35 KB | `crop.tomato-growing` 60 × 72 sprite |
| `crop-tomato-ripe` | crop | 288 × 384 | 33 KB | `crop.tomato-ripe` 68 × 94 sprite |
| `dirt` | terrain | 256 × 256 | 4 KB | `terrain.dirt` 128 × 128 tile |
| `grass` | terrain | 256 × 256 | 8 KB | `terrain.grass` 128 × 128 tile |
| `leather-boots` | strip | 2172 × 724 | 160 KB | `leather-boots.*`, four 128 × 176 frames; `icon.leather-boots` 96 × 96 |
| `pink-flower-seeds` | icon | 384 × 384 | 28 KB | `icon.pink-flower-seeds` 96 × 96 icon |
| `pink-flower` | icon | 384 × 384 | 29 KB | `icon.pink-flower` 96 × 96 icon |
| `plaid-shirt` | strip | 2172 × 724 | 268 KB | `plaid-shirt.*`, four 128 × 176 frames; `icon.plaid-shirt` 96 × 96 |
| `props` | props | 1774 × 887 | 171 KB | Seven prop sprites from its eight cells (the game uses no small rock), deciduous-tree 116 × 128, pine-tree 104 × 141, boulder 88 × 63, cliff 132 × 125, wildflowers 34 × 31, grass-tuft 28 × 21, ownership-sign 50 × 56 |
| `pumpkin-seeds` | icon | 384 × 384 | 27 KB | `icon.pumpkin-seeds` 96 × 96 icon |
| `pumpkin` | icon | 384 × 384 | 20 KB | `icon.pumpkin` 96 × 96 icon |
| `rain-boots` | strip | 2172 × 724 | 125 KB | `rain-boots.*`, four 128 × 176 frames; `icon.rain-boots` 96 × 96 |
| `soil` | terrain | 256 × 256 | 8 KB | `terrain.soil` 128 × 128 tile |
| `straw-hat` | strip | 2172 × 724 | 254 KB | `straw-hat.*`, four 128 × 176 frames; `icon.straw-hat` 96 × 96 |
| `tomato-seeds` | icon | 384 × 384 | 25 KB | `icon.tomato-seeds` 96 × 96 icon |
| `tomato` | icon | 384 × 384 | 16 KB | `icon.tomato` 96 × 96 icon |
| `merchant` | sprite | 384 × 512 | 36 KB | `prop.merchant` 132 × 207 sprite |
| `water` | terrain | 256 × 256 | 9 KB | `terrain.water` 128 × 128 tile |
| `wool-beanie` | strip | 2172 × 724 | 177 KB | `wool-beanie.*`, four 128 × 176 frames; `icon.wool-beanie` 96 × 96 |
| `work-trousers` | strip | 2172 × 724 | 236 KB | `work-trousers.*`, four 128 × 176 frames; `icon.work-trousers` 96 × 96 |

## Repack and provenance

All the artwork was generated with the image generator built into OpenAI's Codex. The crops, the wool beanie, plaid shirt, work trousers and leather boots, the produce and seed icons, the merchant, the big tree and the pink flower were generated through its CLI, with `codex exec`. `pack.cjs` slices, sizes and aligns the generated pieces, extracts the base's foreground hands, prepares repeating texture edges, makes each garment's item icon from its worn south frame, trims and centres the other item icons, snaps the Codex sprites' near-opaque bodies (alpha 240–254 from the generator) to fully opaque, recolours garments, and writes a lossless WebP per sprite, the manifest and the previews. It does not redraw the artwork, and it never changes the sources.

With Node.js and the dependency from `package.json` installed (`npm install`), run `node pack.cjs` in this directory. This regenerates derived files only, and the same sources always give byte-identical output.
