// The world map: a canvas renderer with its own camera.
// Blazor creates one with createWorldMap() (WorldMapRenderer.cs), and then pushes it the layout and whatever else changes:
// the characters, the ground items, the crops, the allotment owners, the speech bubbles and the destination mark.
// The renderer calls back into .NET when a tile is tapped, and when the camera starts or stops following the player's
// character.
// While the camera follows the player's character, it also keeps the character visible above a sheet that is open over
// the lower part of the map (see coverFraming).
// Everything here is presentation: the renderer has no access to the game model, and draws only what .NET pushes to it.
//
// Coordinates are in tiles.
// (x, y) is the top-left corner of tile (x, y), and y grows downwards.
// A character standing on a tile is at the tile's centre, (x + 0.5, y + 0.5).
// The art pack draws a tile at 64 px, so a sprite is drawn at a scale of tilePx / 64.

import { loadClearingArt, composeCharacter } from '../Assets/Art/Clearing/draw.mjs';
import { parseOutfitKey } from './outfit-key.js';

const ART_URL = 'Assets/Art/Clearing/';

// The most composed character images kept for drawing, one per outfit and facing.
// When the cache is full, the oldest image is evicted.
const CHARACTER_CACHE_MAX = 256;

// The terrain kinds, numbered as .NET sends them (WorldMapTerrain in WorldMapRenderer.cs).
const T_GRASS = 0, T_PATH = 1, T_OBSTACLE = 2, T_WATER = 3, T_SOIL = 4, T_MERCHANT = 5;

// The facings, numbered as .NET sends them (MapFacing), which is the art pack's order of directions.
const DIRECTIONS = ['south', 'west', 'east', 'north'];

// The zoom limits and the starting zoom, in CSS pixels per tile.
// They don't depend on the size of the map or of the view.
// The farthest zoom is the farthest at which characters and signs are still recognisable: about 30 tiles across a 390 px
// wide phone.
// The normal zoom, which the map starts at, shows about 11 tiles across the same phone.
// A map smaller than the view is drawn with the background around it (COLOR_OUTSIDE, see clampCamera).
const TILE_PX_FARTHEST = 13;
const TILE_PX_NORMAL = 36;
const TILE_PX_NEAREST = 56;

// The tap slop, in CSS px: a press that moves at most this far is a tap, and one that moves farther is a drag.
const TAP_SLOP_PX = 8;

// How long the camera's eased moves take: a quick pan button moving the view, and the view framing the player's character
// for a sheet that opens, closes or changes size (see coverFraming).
const PAN_ANIMATION_MS = 350;

// The elements that cover parts of the view, which the camera frames the player's character around (see coverFraming):
// - a sheet open over the lower part of the map (every panel is a .bottom-sheet, see app.css);
// - the bar across the top of the view, which is the first element in the top slot (WorldMapView.razor).
const SHEET_SELECTOR = '.bottom-sheet';
const TOP_SLOT_SELECTOR = '.world-map-top';


// Where a prop touches the ground, as a fraction of a tile down from the top of its row.
// It is the tile's centre, which is where the art pack's anchors place sprites, and also where characters stand.
const PROP_GROUND = 0.5;

// The art pack's sprite of the merchant: the merchant behind the counter of a market booth.
// It is drawn once over the merchant's whole footprint, like a prop over several tiles.
// If the pack has no such sprite, the merchant is drawn with plain shapes instead (drawMerchant).
const MERCHANT_SPRITE = 'prop.merchant';

// How much darker the ground under a prop, such as a boulder or a big tree, is drawn than the open ground around it, so that
// blocked tiles read as blocked.
// The value is the opacity of a black fill over the ground's texture; the prop itself is drawn over it at its own brightness.
// An obstacle tile that no prop covers isn't shaded: it has a ground colour of its own (COLOR_MOUNTAIN).
const OBSTACLE_GROUND_SHADE = 0.15;

// How far outside the view, in tiles, a character still counts as on screen, because a tall sprite or its name tag can
// reach into the view from there.
const VIEW_MARGIN = 3;

// Ground items ("stacks"): the size of a stack's icon as a fraction of a tile, when the stack is alone on its tile and when
// it shares it, and how many places one tile has for stacks.
// When a tile has more stacks than places, the last place stands for the rest, and its badge says how many they are
// (see itemPlaces).
const ITEM_SIZE_ALONE = 0.62;
const ITEM_SIZE_SHARED = 0.44;
const ITEM_PLACES = 4;
// On the tile where the player's own character stands still, the stacks lie at the front corners of the tile, below the
// character's feet, so that the character doesn't hide them.
// These are the icon sizes there, alone and shared, and the number of places.
const ITEM_SIZE_BESIDE = 0.5;
const ITEM_SIZE_BESIDE_SHARED = 0.46;
const ITEM_PLACES_BESIDE = 2;
// A tap counts as a tap on a stack if it lands within this many times the icon's radius from the icon's centre.
// Anywhere else on the tile, it is a tap on the tile.
const ITEM_TAP_REACH = 1.1;
// Icons are drawn onto cached canvases at a few sizes only, each about 19% larger than the one before (4 steps per doubling),
// and scaled to the size wanted when drawn.
// So zooming doesn't make a new canvas for every size it passes through.
// The cache holds at most ITEM_IMAGE_CACHE_LIMIT canvases; when it is full, it is emptied before the next one is added.
const ITEM_IMAGE_STEPS_PER_DOUBLING = 4;
const ITEM_IMAGE_CACHE_LIMIT = 128;
const ITEM_FONT = '"Apple Color Emoji", "Segoe UI Emoji", "Noto Color Emoji", system-ui, sans-serif';

// The scale of a crop's growing sprite in each growing stage after the first, relative to the art pack's own size.
// The first stage is drawn as a sprout instead, and stages past the end of this list use its last value.
const CROP_GROWING_SIZES = [0.85, 1];

// Characters standing still on the same tile are spread out over it, so that each of them can be seen, and their name tags
// are stacked above them.
// A character counts as standing on a tile when it isn't walking, and is drawn within STAND_REACH tiles of the tile's centre
// along both axes.
// SPREAD_PLACES are the places on a shared tile, as offsets in tiles from its centre:
// - The first place is the centre. It goes to the player's own character, or, if they aren't on the tile, to the first
//   character by id.
// - The other places go round behind the first, to its sides and back, so that the first character stays in front, and
//   the ground items at the tile's front corners stay clear.
// - With more characters than places, the places round the centre are used again.
// A character eases into its place and back out by exponential smoothing, with SPREAD_EASE_MS as the time constant.
const STAND_REACH = 0.12;
const SPREAD_PLACES = [[0, 0], [0.34, -0.1], [-0.34, -0.1], [0.19, -0.26], [-0.19, -0.26], [0, -0.36]];
const SPREAD_EASE_MS = 70;
// At most this many name tags are stacked over one tile.
// With more characters than that, the last tag shows how many more there are instead of a name.
const TAG_STACK_MAX = 5;

// Speech bubbles over characters who just said something in chat.
// A bubble's text is at most BUBBLE_MAX_WIDTH CSS px wide, which is about 40% of a phone held upright, so two bubbles side
// by side still fit.
// It has at most BUBBLE_MAX_LINES lines, and the last line ends in an ellipsis when the text is longer.
// Like name tags, bubbles are the same size at every zoom.
const BUBBLE_MAX_WIDTH = 150;
const BUBBLE_MAX_LINES = 2;
const BUBBLE_FONT_PX = 12;
const BUBBLE_LINE_PX = 15;
const BUBBLE_PAD_X = 7;
const BUBBLE_PAD_Y = 5;
const BUBBLE_TAIL_PX = 5;
const BUBBLE_FONT = `500 ${BUBBLE_FONT_PX}px system-ui, sans-serif`;

// The colours of what the art pack doesn't draw.
// The ground of the obstacle tiles that no prop covers, which are the wooded mountainside around the clearing.
const COLOR_MOUNTAIN = '#56703f';
// The background, wherever the view reaches past the map's edges.
// That is around a map smaller than the view, and below the map while a sheet is open over it (see clampCamera).
const COLOR_OUTSIDE = '#4a6236';
const COLOR_SOIL_EDGE = 'rgba(52, 30, 12, 0.55)';
const COLOR_GRID = 'rgba(40, 70, 20, 0.10)';
// The player's own allotment has a warm tint over its soil and a bright edge, so that it stands out from everyone else's.
const COLOR_OWN_TINT = 'rgba(255, 228, 130, 0.18)';
const COLOR_OWN_EDGE = 'rgba(255, 214, 92, 0.95)';
// Someone else's allotment has a pale edge, so that a taken allotment shows as taken, even with its sign out of view.
const COLOR_OTHERS_EDGE = 'rgba(255, 250, 238, 0.8)';

export function createWorldMap(host, canvas, dotnet) {
    return new WorldMap(host, canvas, dotnet);
}

class WorldMap {
    constructor(host, canvas, dotnet) {
        this.host = host;
        this.canvas = canvas;
        this.ctx = canvas.getContext('2d');
        this.dotnet = dotnet;
        this.disposed = false;

        this.layout = null;          // { width, height, terrain: Int8Array, allotment: Array of labels or null, ground: Int8Array }
        this.props = [];             // the props (see setLayout), each with how it was last drawn
        this.propsByRow = new Map(); // the bottom row of a prop's footprint -> the props whose footprint ends there
        this.propCover = new Map();  // tile index (y * width + x) -> the prop whose footprint covers it
        this.lastPropsDrawn = '';    // how the props were drawn in the last frame, as last published
        this.merchant = null;        // { x, y, width, height, drawn }: the merchant's footprint (see setLayout), and how often the last frame drew it
        this.art = null;             // the art pack once loaded
        this.patterns = null;        // ground kind -> CanvasPattern (see createPatterns)
        this.characterCache = new Map(); // direction + outfit -> { image: composed canvas, top: its first opaque row }
        this.tagWidths = new Map();      // name + device pixel ratio -> name tag text width in device px

        this.characters = new Map(); // id -> character state (see setCharacters)
        this.sharedTiles = [];       // tiles in view that several characters stand on (see updateSpread)
        this.lastSpreadAt = 0;
        this.destination = null;     // { x, y } tile, or null
        this.groundItems = new Map(); // tile index (y * width + x) -> stacks on it, in the order pushed (see setGroundItems)
        this.groundItemList = [];     // every stack, as pushed
        this.itemImages = new Map();  // icon + size in device px -> the icon drawn on its own canvas
        this.allotmentOwners = [];    // the allotments that have an owner, as pushed (see setAllotmentOwners)
        this.ownedAllotments = new Map(); // allotment label -> its owner entry
        this.signs = new Map();       // tile index (y * width + x) -> the owner entry whose sign stands there
        this.crops = new Map();       // tile index (y * width + x) -> the crop growing there (see setCrops)
        this.cropList = [];           // every crop, as pushed
        this.cropGrowingStages = 1;   // how many stages a crop grows in before it is ripe, as pushed with the crops
        this.chatBubbles = [];        // speech bubbles, lowest order first (see setChatBubbles)

        // The camera: the tile position at the centre of the view, and the zoom.
        this.cx = 0;
        this.cy = 0;
        this.tilePx = TILE_PX_NORMAL;
        this.following = true;
        this.cameraAnimation = null; // { fromX, fromY, startAt, target: () => {x, y} }

        // The camera's current framing around what covers the view (see coverFraming).
        // It eases to the framing that the cover asks for whenever the cover changes.
        this.followLiftPx = 0;       // how far above the view's centre the followed character is kept, in CSS px
        this.belowMapPx = 0;         // how far past the map's bottom edge the view may reach, in CSS px
        this.framingAnimation = null; // { fromLift, fromBelow, startAt }
        this.sheet = null;           // the sheet open over the view, or null
        this.bar = null;             // the bar across the top of the view, or null
        this.sheetTop = null;        // the sheet's top, in CSS px from the view's top, or null with no sheet open
        this.barBottom = 0;          // the bar's bottom, in CSS px from the view's top

        this.cssWidth = 0;
        this.cssHeight = 0;
        this.dpr = 1;

        this.pointers = new Map();   // pointerId -> { x, y }
        this.gesture = null;         // { startX, startY, moved, multi }

        this.frameRequested = false;
        this.lastAttributes = '';

        this.onPointerDown = this.onPointerDown.bind(this);
        this.onPointerMove = this.onPointerMove.bind(this);
        this.onPointerUp = this.onPointerUp.bind(this);
        this.onWheel = this.onWheel.bind(this);
        this.frame = this.frame.bind(this);

        canvas.addEventListener('pointerdown', this.onPointerDown);
        canvas.addEventListener('pointermove', this.onPointerMove);
        canvas.addEventListener('pointerup', this.onPointerUp);
        canvas.addEventListener('pointercancel', this.onPointerUp);
        canvas.addEventListener('lostpointercapture', this.onPointerUp);
        canvas.addEventListener('wheel', this.onWheel, { passive: false });

        this.resizeObserver = new ResizeObserver(() => this.resize());
        this.resizeObserver.observe(host);
        this.dprQuery = null;
        this.onDprChange = () => this.resize();
        this.resize();

        // A sheet opening or closing adds or removes elements over the map, which the mutation observer sees.
        // A sheet or the bar changing size is a resize, which the resize observer sees.
        this.coverResizeObserver = new ResizeObserver(() => this.measureCover());
        this.coverMutationObserver = new MutationObserver(() => this.findCover());
        this.coverMutationObserver.observe(host, { childList: true, subtree: true });
        this.findCover();

        host.dataset.art = 'loading';
        host.dataset.destination = '';
        loadClearingArt(ART_URL).then(
            art => {
                if (this.disposed) return;
                this.art = art;
                this.patterns = createPatterns(this.ctx, art);
                host.dataset.art = 'loaded';
                this.publishCrops();
                this.publishProps();
                this.publishMerchant();
                this.invalidate();
            },
            error => {
                console.error('[world-map] The art pack did not load; drawing plain shapes instead.', error);
                if (this.disposed) return;
                host.dataset.art = 'failed';
                this.publishMerchant();
                this.invalidate();
            });
    }

    // --- Called from .NET --------------------------------------------------------------------------------

    /**
     * Sets the map's layout.
     * terrain and allotments have one entry per tile, row by row.
     * allotments has the label of the tile's allotment, or null for a tile that isn't on one.
     * The "props" are obstacles drawn as one sprite over their footprint of tiles, such as a boulder or a big tree:
     * - propNumbers holds [x, y, width, height] per prop: the top-left tile of its footprint, and its size in tiles.
     * - propArts holds each prop's art, which is drawn with the pack's prop.<art> sprite.
     * The tiles under a prop are obstacles in terrain, and they are drawn as plain rocks when the pack has no sprite for the prop.
     * An obstacle tile that no prop covers is drawn as the wooded mountainside (see drawProp).
     * merchantNumbers is the merchant's footprint, [x, y, width, height], whose tiles are the merchant in terrain.
     * The merchant is drawn once over the whole footprint.
     * The view starts centred on the player's character if it has been pushed, and on the middle of the map otherwise.
     */
    setLayout(width, height, terrain, allotments, propNumbers = [], propArts = [], merchantNumbers = null) {
        // The tiles of one allotment share one string for its label, which keeps comparing tiles' allotments and looking up their
        // owners cheap while drawing.
        const labels = new Map();
        const allotment = allotments.map(label => {
            if (label === null) return null;
            if (!labels.has(label)) labels.set(label, label);
            return labels.get(label);
        });
        this.layout = {
            width,
            height,
            terrain: Int8Array.from(terrain),
            allotment,
        };
        this.props = [];
        this.propsByRow = new Map();
        this.propCover = new Map();
        for (let i = 0; i < propArts.length; i++) {
            const prop = {
                x: propNumbers[i * 4], y: propNumbers[i * 4 + 1], width: propNumbers[i * 4 + 2], height: propNumbers[i * 4 + 3],
                art: propArts[i], drawn: 0, tilesDrawn: 0,
            };
            this.props.push(prop);
            const bottom = prop.y + prop.height - 1;
            if (!this.propsByRow.has(bottom)) this.propsByRow.set(bottom, []);
            this.propsByRow.get(bottom).push(prop);
            for (let dy = 0; dy < prop.height; dy++) {
                for (let dx = 0; dx < prop.width; dx++) this.propCover.set((prop.y + dy) * width + prop.x + dx, prop);
            }
        }
        this.layout.ground = Int8Array.from(this.layout.terrain, (terrain, i) => groundOf(terrain, this.propCover.has(i)));
        this.lastPropsDrawn = '';
        this.publishProps();
        this.merchant = merchantNumbers
            ? { x: merchantNumbers[0], y: merchantNumbers[1], width: merchantNumbers[2], height: merchantNumbers[3], drawn: 0 }
            : null;
        this.indexGroundItems();
        this.indexSigns();
        this.indexCrops();
        this.publishMerchant();
        const local = this.localCharacter();
        this.cx = local ? local.drawX : width / 2;
        this.cy = local ? local.drawY : height / 2;
        this.clampCamera();
        this.invalidate();
    }

    /**
     * Sets every character to draw, replacing the previous list.
     * The arguments are parallel arrays, with one entry per character:
     * - ids and names are strings.
     * - numbers holds [x, y, facing, flags] per character. flags is a bit set: 1 = the local player, 2 = away, 4 = moving.
     * - outfits holds what each character wears, as an outfit key (outfit-key.js), or an empty string for the plain base character.
     */
    setCharacters(ids, names, numbers, outfits) {
        const next = new Map();
        let publishedChanged = ids.length !== this.characters.size;
        for (let i = 0; i < ids.length; i++) {
            const id = ids[i];
            const x = numbers[i * 4];
            const y = numbers[i * 4 + 1];
            const facing = DIRECTIONS[numbers[i * 4 + 2]] ?? 'south';
            const flags = numbers[i * 4 + 3];
            const outfitKey = outfits[i] || '';

            const c = this.characters.get(id) ?? { id, spreadX: 0, spreadY: 0 };
            c.drawX = x;
            c.drawY = y;
            c.name = names[i];
            c.facing = facing;
            c.isLocal = (flags & 1) !== 0;
            c.isAway = (flags & 2) !== 0;
            c.isMoving = (flags & 4) !== 0;
            if (c.outfitKey !== outfitKey) {
                c.outfitKey = outfitKey;
                c.outfit = parseOutfitKey(outfitKey);
            }
            const publishedKey = `${c.name}|${Math.floor(x)}|${Math.floor(y)}|${flags}|${c.outfitKey}`;
            if (c.publishedKey !== publishedKey) {
                c.publishedKey = publishedKey;
                publishedChanged = true;
            }
            next.set(id, c);
        }
        this.characters = next;
        if (publishedChanged) this.publishCharacters();
        this.invalidate();
    }

    /**
     * Sets every stack of items lying on the ground, replacing the previous ones.
     * .NET calls this only when something has changed.
     * The arguments are parallel arrays, with one entry per stack:
     * - ids and icons (emoji) are strings.
     * - iconArts holds each stack's icon in the art pack ("straw-hat" for icon.straw-hat), or "" to draw the emoji.
     * - numbers holds [x, y, count, flags] per stack. flags is a bit set:
     *   1 = highlighted, meaning that the player can pick the stack up from where they stand;
     *   2 = "beside", meaning that the stack is on the tile where the player's own character stands still, so it is drawn
     *   beside the character rather than under it.
     */
    setGroundItems(ids, icons, iconArts, numbers) {
        const list = [];
        for (let i = 0; i < ids.length; i++) {
            list.push({
                id: ids[i],
                icon: icons[i],
                iconArt: iconArts[i] || '',
                x: numbers[i * 4],
                y: numbers[i * 4 + 1],
                count: numbers[i * 4 + 2],
                highlighted: (numbers[i * 4 + 3] & 1) !== 0,
                beside: (numbers[i * 4 + 3] & 2) !== 0,
            });
        }
        this.groundItemList = list;
        this.indexGroundItems();
        this.publishGroundItems();
        this.invalidate();
    }

    /**
     * Sets every crop growing in the world, replacing the previous ones.
     * .NET calls this only when something has changed, which includes a crop reaching its next stage.
     * The arguments are parallel arrays, with one entry per crop:
     * - icons holds the icon of each crop's produce, which a ripe crop drawn with plain shapes shows.
     * - numbers holds [x, y, stage, flags] per crop. stage counts up from 0 while the crop grows. flags is a bit set:
     *   1 = ripe, 2 = on the player's own allotment, 4 = highlighted, meaning that the player can harvest the crop from where
     *   they stand.
     * - arts holds each crop's art in the pack ("carrot" for crop.carrot-ripe and its other stages), or an empty string for
     *   none.
     * growingStages is how many stages every crop grows in before it is ripe (CropGrowingStages in the game config's Global
     * values), so a growing crop's stage goes from 0 to growingStages - 1.
     */
    setCrops(icons, numbers, arts, growingStages) {
        const list = [];
        for (let i = 0; i < icons.length; i++) {
            const flags = numbers[i * 4 + 3];
            list.push({
                icon: icons[i],
                art: arts?.[i] || '',
                x: numbers[i * 4],
                y: numbers[i * 4 + 1],
                stage: numbers[i * 4 + 2],
                ripe: (flags & 1) !== 0,
                mine: (flags & 2) !== 0,
                highlighted: (flags & 4) !== 0,
            });
        }
        this.cropList = list;
        this.cropGrowingStages = growingStages;
        this.indexCrops();
        this.publishCrops();
        this.invalidate();
    }

    /** Indexes the crops by the tile they grow on, which is how they are drawn. */
    indexCrops() {
        this.crops = new Map();
        if (!this.layout) return;
        const { width, height } = this.layout;
        for (const crop of this.cropList) {
            if (crop.x < 0 || crop.y < 0 || crop.x >= width || crop.y >= height) continue;
            this.crops.set(crop.y * width + crop.x, crop);
        }
    }

    /**
     * Sets the allotments that have an owner, replacing the previous ones; vacant allotments aren't listed.
     * .NET calls this only when something has changed.
     * The arguments are parallel arrays, with one entry per allotment: its label, its owner's name, and whether it is the
     * player's own.
     */
    setAllotmentOwners(labels, names, mine) {
        const list = [];
        for (let i = 0; i < labels.length; i++)
            list.push({ label: labels[i], owner: names[i], mine: !!mine[i] });
        this.allotmentOwners = list;
        this.indexSigns();
        this.invalidate();
    }

    /**
     * Works out where each owned allotment's sign stands: on the leftmost tile of the allotment's lowest row.
     * For a rectangular allotment, that is its bottom-left corner.
     * Whatever the allotment's shape, that tile is at the front of the plot as the map is seen.
     */
    indexSigns() {
        this.ownedAllotments = new Map();
        this.signs = new Map();
        for (const owner of this.allotmentOwners) this.ownedAllotments.set(owner.label, owner);
        if (this.layout && this.ownedAllotments.size > 0) {
            const { allotment, width } = this.layout;
            const best = new Map(); // allotment label -> tile index of its sign so far
            for (let i = 0; i < allotment.length; i++) {
                if (!this.ownedAllotments.has(allotment[i])) continue;
                const current = best.get(allotment[i]);
                const y = Math.floor(i / width), x = i % width;
                if (current === undefined || y > Math.floor(current / width) || (y === Math.floor(current / width) && x < current % width))
                    best.set(allotment[i], i);
            }
            for (const [label, tile] of best) this.signs.set(tile, this.ownedAllotments.get(label));
        }
        this.publishAllotmentOwners();
    }

    /** Groups the stacks by the tile they lie on, which is how they are drawn and tapped. */
    indexGroundItems() {
        this.groundItems = new Map();
        if (!this.layout) return;
        const { width, height } = this.layout;
        for (const item of this.groundItemList) {
            if (item.x < 0 || item.y < 0 || item.x >= width || item.y >= height) continue;
            const key = item.y * width + item.x;
            let stacks = this.groundItems.get(key);
            if (!stacks) this.groundItems.set(key, stacks = []);
            stacks.push(item);
        }
    }

    /**
     * Sets the speech bubbles over characters, replacing the previous ones.
     * The arguments are parallel arrays, with one entry per bubble: the id of the character it is over, its text, and its
     * order. Where bubbles overlap, the one with the highest order is drawn on top.
     * Each bubble's text is laid out into lines only once: a bubble pushed again unchanged keeps the lines it has.
     */
    setChatBubbles(ids, texts, order) {
        const previous = new Map(this.chatBubbles.map(b => [b.order, b]));
        const list = [];
        for (let i = 0; i < ids.length; i++) {
            const kept = previous.get(order[i]);
            list.push(kept && kept.id === ids[i] && kept.text === texts[i]
                ? kept
                : { id: ids[i], text: texts[i], order: order[i], lines: this.bubbleLines(texts[i]) });
        }
        list.sort((a, b) => a.order - b.order);
        this.chatBubbles = list;
        this.publishChatBubbles();
        this.invalidate();
    }

    /** Marks a tile as where the player's character is heading, or clears the mark with null. */
    setDestination(x, y) {
        this.destination = x === null || x === undefined ? null : { x, y };
        this.host.dataset.destination = this.destination ? `${x},${y}` : '';
        this.invalidate();
    }

    /** Moves the view to centre on a tile position, and stops following the player's character. */
    panTo(x, y) {
        this.setFollowing(false);
        this.startCameraAnimation(() => ({ x, y }));
    }

    /** Moves the view back to the player's character, and follows it again. */
    followLocal() {
        this.setFollowing(true);
        this.startCameraAnimation(() => this.followTarget());
    }

    /**
     * Returns where the camera centres while it follows the player's character: followLiftPx below the character, so that
     * the character appears that far above the view's centre (see coverFraming).
     */
    followTarget() {
        const local = this.localCharacter();
        return local ? { x: local.drawX, y: local.drawY + this.followLiftPx / this.tilePx } : { x: this.cx, y: this.cy };
    }

    dispose() {
        this.disposed = true;
        this.resizeObserver.disconnect();
        this.coverResizeObserver.disconnect();
        this.coverMutationObserver.disconnect();
        this.canvas.removeEventListener('pointerdown', this.onPointerDown);
        this.canvas.removeEventListener('pointermove', this.onPointerMove);
        this.canvas.removeEventListener('pointerup', this.onPointerUp);
        this.canvas.removeEventListener('pointercancel', this.onPointerUp);
        this.canvas.removeEventListener('lostpointercapture', this.onPointerUp);
        this.canvas.removeEventListener('wheel', this.onWheel);
        this.dprQuery?.removeEventListener('change', this.onDprChange);
        this.itemImages.clear();
        this.characterCache.clear();
        this.dotnet = null;
    }

    // --- Camera ------------------------------------------------------------------------------------------

    setFollowing(following) {
        if (this.following === following) return;
        this.following = following;
        if (!following) this.cameraAnimation = null;
        this.invokeDotnet('OnFollowingChanged', following);
        this.invalidate();
    }

    startCameraAnimation(target) {
        this.cameraAnimation = { fromX: this.cx, fromY: this.cy, startAt: performance.now(), target };
        this.host.dataset.cameraEasing = 'true';
        this.invalidate();
    }

    /** Stops following the player's character, because the player moved the view themselves. */
    takeManualControl() {
        this.cameraAnimation = null;
        this.setFollowing(false);
    }

    zoomAt(screenX, screenY, factor) {
        const tilePx = clamp(this.tilePx * factor, TILE_PX_FARTHEST, TILE_PX_NEAREST);
        const worldX = this.cx + (screenX - this.cssWidth / 2) / this.tilePx;
        const worldY = this.cy + (screenY - this.cssHeight / 2) / this.tilePx;
        this.tilePx = tilePx;
        this.cx = worldX - (screenX - this.cssWidth / 2) / tilePx;
        this.cy = worldY - (screenY - this.cssHeight / 2) / tilePx;
        this.clampCamera();
        this.invalidate();
    }

    panBy(dx, dy) {
        this.cx -= dx / this.tilePx;
        this.cy -= dy / this.tilePx;
        this.clampCamera();
        this.invalidate();
    }

    /**
     * Clamps the camera's position to the map, axis by axis:
     * - Along an axis where the map is longer than the view, the view stays inside the map.
     * - Along an axis where the map is shorter, the map is centred in the view, with the background around it.
     * While a sheet is open (see coverFraming), the view may reach past the map's bottom edge by as much as the sheet covers.
     * So a map shorter than the part of the view above the sheet is centred in that part.
     */
    clampCamera() {
        if (!this.layout) return;
        this.cx = clampAxis(this.cx, this.cssWidth / 2 / this.tilePx, this.layout.width);
        this.cy = clampAxis(this.cy, this.cssHeight / 2 / this.tilePx, this.liftedHeight());
    }

    /** Returns the map's height in tiles, plus the room below the map that the view may show while a sheet is open. */
    liftedHeight() {
        return this.layout.height + this.belowMapPx / this.tilePx;
    }

    /**
     * Returns the "cover framing": how the camera frames the player's character around what covers the view.
     * It has two parts, both in CSS px:
     * - lift is how far above the view's centre the followed character is kept;
     * - below is how far past the map's bottom edge the view may reach.
     *
     * With a sheet open, lift keeps the followed character in the middle of the part of the view between the bar across the
     * top and the sheet's top.
     * below lets the view reach past the map's bottom edge by as much as the sheet covers, so that the character stays above
     * the sheet even near that edge, and the map's bottom edge comes up at most to the sheet's top.
     * With no sheet open, both are 0: the character is centred, and the view stays inside the map.
     *
     * Either way, a map shorter than the view, or than the part of the view above the sheet, is centred in it instead
     * (see clampCamera).
     * A view that isn't following the character stays where it is, as far inside the map as the framing lets it be.
     */
    coverFraming() {
        if (this.sheetTop === null) return { lift: 0, below: 0 };
        const top = this.barBottom < this.sheetTop ? this.barBottom : 0;
        return {
            lift: Math.max(0, this.cssHeight / 2 - (top + this.sheetTop) / 2),
            below: Math.max(0, this.cssHeight - this.sheetTop),
        };
    }

    /**
     * Finds the sheet open over the view and the bar across the view's top, watches them for changes of size, and measures
     * them.
     * This runs whenever elements are added to or removed from the map's host, as happens when a sheet opens or closes.
     */
    findCover() {
        if (this.disposed) return;
        let sheet = null, sheetTop = Infinity;
        for (const element of this.host.querySelectorAll(SHEET_SELECTOR)) {
            // Only one sheet is open at a time; if there were more, the character would be kept above the one that reaches
            // highest.
            // A sheet that isn't displayed (it has no offsetParent) counts as closed.
            const top = element.offsetParent ? offsetTopIn(element, this.host) : Infinity;
            if (top < sheetTop) {
                sheet = element;
                sheetTop = top;
            }
        }
        const bar = this.host.querySelector(TOP_SLOT_SELECTOR)?.firstElementChild ?? null;
        if (sheet !== this.sheet || bar !== this.bar) {
            this.sheet = sheet;
            this.bar = bar;
            this.coverResizeObserver.disconnect();
            if (sheet) this.coverResizeObserver.observe(sheet);
            if (bar) this.coverResizeObserver.observe(bar);
        }
        this.measureCover();
    }

    /**
     * Measures where the sheet and the bar are, and if that changes the framing (see coverFraming), eases the camera to it.
     * The positions come from the layout rather than from what is on screen, so a sheet that is sliding up as it opens is
     * measured where it will land.
     * With ease false, the camera takes the new framing at once.
     */
    measureCover(ease = true) {
        if (this.disposed) return;
        const sheetTop = this.sheet?.offsetParent ? offsetTopIn(this.sheet, this.host) : null;
        const barBottom = this.bar?.offsetParent ? offsetTopIn(this.bar, this.host) + this.bar.offsetHeight : 0;
        if (sheetTop === this.sheetTop && barBottom === this.barBottom) return;
        this.sheetTop = sheetTop;
        this.barBottom = barBottom;
        const framing = this.coverFraming();
        if (!this.framingAnimation && framing.lift === this.followLiftPx && framing.below === this.belowMapPx) return;
        if (ease) {
            this.framingAnimation = { fromLift: this.followLiftPx, fromBelow: this.belowMapPx, startAt: performance.now() };
            this.host.dataset.cameraEasing = 'true';
        } else {
            this.framingAnimation = null;
            ({ lift: this.followLiftPx, below: this.belowMapPx } = framing);
        }
        this.invalidate();
    }

    updateCamera(now) {
        // The framing goes first, because both following and the map's edges depend on it.
        const f = this.framingAnimation;
        if (f) {
            const eased = easeOut(f.startAt, now);
            const target = this.coverFraming();
            this.followLiftPx = f.fromLift + (target.lift - f.fromLift) * eased;
            this.belowMapPx = f.fromBelow + (target.below - f.fromBelow) * eased;
            if (eased >= 1) this.framingAnimation = null;
        }

        const local = this.localCharacter();
        if (this.cameraAnimation) {
            const a = this.cameraAnimation;
            const eased = easeOut(a.startAt, now);
            const target = this.clampedTarget(a.target());
            this.cx = a.fromX + (target.x - a.fromX) * eased;
            this.cy = a.fromY + (target.y - a.fromY) * eased;
            if (eased >= 1) this.cameraAnimation = null;
        } else if (this.following && local) {
            const target = this.followTarget();
            this.cx = target.x;
            this.cy = target.y;
        }
        this.clampCamera();
    }

    clampedTarget(target) {
        if (!this.layout) return target;
        return {
            x: clampAxis(target.x, this.cssWidth / 2 / this.tilePx, this.layout.width),
            y: clampAxis(target.y, this.cssHeight / 2 / this.tilePx, this.liftedHeight()),
        };
    }

    // --- Input -------------------------------------------------------------------------------------------

    localPoint(event) {
        const rect = this.canvas.getBoundingClientRect();
        return { x: event.clientX - rect.left, y: event.clientY - rect.top };
    }

    onPointerDown(event) {
        if (event.pointerType === 'mouse' && event.button !== 0) return;
        try {
            this.canvas.setPointerCapture(event.pointerId);
        } catch {
            // The pointer is already gone; its pointerup or pointercancel event removes it from the gesture.
        }
        const p = this.localPoint(event);
        this.pointers.set(event.pointerId, p);
        if (this.pointers.size === 1) {
            this.gesture = { startX: p.x, startY: p.y, moved: false, multi: false };
        } else if (this.gesture) {
            this.gesture.multi = true;
        }
    }

    onPointerMove(event) {
        const previous = this.pointers.get(event.pointerId);
        if (!previous || !this.gesture) return;
        const p = this.localPoint(event);

        if (this.pointers.size >= 2) {
            // A pinch zooms by the change in distance between the first two pointers, about their midpoint, and pans by the
            // midpoint's movement.
            // A third pointer only has its position recorded.
            const [a, b] = [...this.pointers.entries()].slice(0, 2);
            if (a[0] !== event.pointerId && b[0] !== event.pointerId) {
                this.pointers.set(event.pointerId, p);
                return;
            }
            const other = a[0] === event.pointerId ? b[1] : a[1];
            const oldMid = { x: (previous.x + other.x) / 2, y: (previous.y + other.y) / 2 };
            const newMid = { x: (p.x + other.x) / 2, y: (p.y + other.y) / 2 };
            const oldDistance = Math.hypot(previous.x - other.x, previous.y - other.y);
            const newDistance = Math.hypot(p.x - other.x, p.y - other.y);
            this.pointers.set(event.pointerId, p);
            this.takeManualControl();
            if (oldDistance > 0) this.zoomAt(newMid.x, newMid.y, newDistance / oldDistance);
            this.panBy(newMid.x - oldMid.x, newMid.y - oldMid.y);
            return;
        }

        this.pointers.set(event.pointerId, p);
        if (!this.gesture.moved && Math.hypot(p.x - this.gesture.startX, p.y - this.gesture.startY) > TAP_SLOP_PX) {
            this.gesture.moved = true;
            this.takeManualControl();
            // Also pan by the movement made within the tap slop, so that the map stays under the finger.
            this.panBy(p.x - this.gesture.startX, p.y - this.gesture.startY);
            return;
        }
        if (this.gesture.moved) this.panBy(p.x - previous.x, p.y - previous.y);
    }

    /**
     * Handles a pointer that was lifted, cancelled or lost.
     * When the last pointer goes, the gesture counts as a tap if it was a single pointer that didn't move past the tap slop,
     * and that was lifted rather than cancelled or lost.
     */
    onPointerUp(event) {
        if (!this.pointers.has(event.pointerId)) return;
        this.pointers.delete(event.pointerId);
        const gesture = this.gesture;
        if (this.pointers.size > 0) {
            // Down to one pointer after a pinch, the gesture carries on as a drag from where that pointer is now.
            // Its next move pans by its movement from its last recorded position, not by its distance from where the gesture
            // began.
            if (gesture && this.pointers.size === 1) gesture.moved = true;
            return;
        }
        this.gesture = null;
        if (!gesture || gesture.moved || gesture.multi || event.type !== 'pointerup') return;

        // A tap on the background outside the map does nothing.
        const p = this.localPoint(event);
        const tile = this.tileAt(p.x, p.y);
        if (tile) {
            const item = this.groundItemAt(tile, p.x, p.y);
            this.host.dataset.lastTap = `${tile.x},${tile.y}`;
            this.invokeDotnet('OnTileTappedFromMap', tile.x, tile.y, item ? item.id : null);
        }
    }

    onWheel(event) {
        event.preventDefault();
        // A pinch on a trackpad arrives as wheel events with ctrlKey set, in small steps, so they zoom more per unit of delta.
        const unit = event.deltaMode === 1 ? 16 : event.deltaMode === 2 ? this.cssHeight : 1;
        const delta = event.deltaY * unit;
        const factor = Math.exp(-delta * (event.ctrlKey ? 0.01 : 0.002));
        const p = this.localPoint(event);
        this.takeManualControl();
        this.zoomAt(p.x, p.y, factor);
    }

    /** Returns the tile under a point of the view, or null outside the map. */
    tileAt(screenX, screenY) {
        if (!this.layout) return null;
        const x = Math.floor(this.cx + (screenX - this.cssWidth / 2) / this.tilePx);
        const y = Math.floor(this.cy + (screenY - this.cssHeight / 2) / this.tilePx);
        if (x < 0 || y < 0 || x >= this.layout.width || y >= this.layout.height) return null;
        return { x, y };
    }

    /**
     * Returns the stack whose icon the tap landed on (the nearest one, where icons are close together), or null if the tap
     * is elsewhere on the tile or nothing lies there.
     */
    groundItemAt(tile, screenX, screenY) {
        const stacks = this.groundItems.get(tile.y * this.layout.width + tile.x);
        if (!stacks) return null;
        const worldX = this.cx + (screenX - this.cssWidth / 2) / this.tilePx;
        const worldY = this.cy + (screenY - this.cssHeight / 2) / this.tilePx;
        const reach = itemSize(stacks) / 2 * ITEM_TAP_REACH;
        let nearest = null, nearestDistance = reach;
        itemPlaces(stacks).forEach((place, i) => {
            const distance = Math.hypot(tile.x + place.x - worldX, tile.y + place.y - worldY);
            if (distance <= nearestDistance) {
                nearestDistance = distance;
                nearest = stacks[i];
            }
        });
        return nearest;
    }

    // --- Frame loop --------------------------------------------------------------------------------------

    /**
     * Requests a frame.
     * Frames are drawn only while something changes, so an idle map costs nothing.
     */
    invalidate() {
        if (this.frameRequested || this.disposed) return;
        this.frameRequested = true;
        requestAnimationFrame(this.frame);
    }

    frame(now) {
        this.frameRequested = false;
        if (this.disposed) return;

        // Only what is on screen keeps requesting frames.
        // A character walking outside the view doesn't; it is simply drawn where it has got to once it comes into view.
        let animating = false;
        this.updateCamera(now);
        if (this.cameraAnimation || this.framingAnimation) animating = true;
        const view = this.viewTiles(VIEW_MARGIN);
        for (const c of this.characters.values()) {
            if (inView(c, view) && c.isMoving) animating = true;
        }
        if (this.updateSpread(view, now)) animating = true;

        this.draw(now);
        this.publishAttributes();
        // For tests that check how characters are drawn from frame to frame (e.g. WebClient.Tests/WalkingTests.cs):
        // a function set as the host's frameProbe is called once per frame drawn, with the characters as drawn.
        this.host.frameProbe?.(now, this.characters);

        if (animating) this.invalidate();
    }

    /**
     * Spreads out the characters in view that stand still on the same tile, and eases every character in view towards its
     * place (see SPREAD_PLACES).
     * The place of a character that is walking, or alone on its tile, is where it actually is, so its offset eases back to 0.
     * The shared tiles go into sharedTiles, each with its characters in the order they take the places.
     * Returns whether any character is still on its way to its place.
     */
    updateSpread(view, now) {
        const dt = this.lastSpreadAt === 0 ? Infinity : now - this.lastSpreadAt;
        this.lastSpreadAt = now;

        let byTile = null;
        for (const c of this.characters.values()) {
            c.targetSpreadX = 0;
            c.targetSpreadY = 0;
            c.onSharedTile = false;
            if (c.isMoving || !inView(c, view)) continue;
            const tx = Math.floor(c.drawX), ty = Math.floor(c.drawY);
            if (Math.abs(c.drawX - tx - 0.5) > STAND_REACH || Math.abs(c.drawY - ty - 0.5) > STAND_REACH) continue;
            byTile ??= new Map();
            const key = `${tx},${ty}`;
            let tile = byTile.get(key);
            if (!tile) byTile.set(key, tile = { x: tx, y: ty, characters: [] });
            tile.characters.push(c);
        }

        this.sharedTiles = [];
        if (byTile) {
            for (const tile of byTile.values()) {
                if (tile.characters.length < 2) continue;
                tile.characters.sort((a, b) => (b.isLocal - a.isLocal) || compare(a.id, b.id));
                tile.characters.forEach((c, i) => {
                    const place = SPREAD_PLACES[i < SPREAD_PLACES.length ? i : 1 + (i - 1) % (SPREAD_PLACES.length - 1)];
                    c.targetSpreadX = place[0];
                    c.targetSpreadY = place[1];
                    c.onSharedTile = true;
                });
                this.sharedTiles.push(tile);
            }
            this.sharedTiles.sort((a, b) => a.y - b.y || a.x - b.x);
        }

        // Each frame moves a character a fraction of the remaining way to its place, and the fraction depends on the time
        // since the last frame, so that the pace doesn't depend on the frame rate.
        // On the first frame, everyone goes to their place at once.
        const k = dt === Infinity ? 1 : 1 - Math.exp(-dt / SPREAD_EASE_MS);
        let moving = false;
        for (const c of this.characters.values()) {
            if (!inView(c, view)) continue;
            c.spreadX += (c.targetSpreadX - c.spreadX) * k;
            c.spreadY += (c.targetSpreadY - c.spreadY) * k;
            if (Math.abs(c.targetSpreadX - c.spreadX) < 0.002 && Math.abs(c.targetSpreadY - c.spreadY) < 0.002) {
                c.spreadX = c.targetSpreadX;
                c.spreadY = c.targetSpreadY;
            } else {
                moving = true;
            }
        }
        return moving;
    }

    localCharacter() {
        for (const c of this.characters.values())
            if (c.isLocal) return c;
        return null;
    }

    /** Returns the tiles in view, as fractional bounds, widened by `margin` tiles on every side. */
    viewTiles(margin) {
        const halfW = this.cssWidth / 2 / this.tilePx;
        const halfH = this.cssHeight / 2 / this.tilePx;
        return { x0: this.cx - halfW - margin, x1: this.cx + halfW + margin, y0: this.cy - halfH - margin, y1: this.cy + halfH + margin };
    }

    resize() {
        const rect = this.host.getBoundingClientRect();
        this.cssWidth = Math.max(1, rect.width);
        this.cssHeight = Math.max(1, rect.height);
        this.dpr = window.devicePixelRatio || 1;
        // Moving the window to a screen with another pixel density changes the device pixel ratio without resizing anything,
        // so a media query listens for the ratio changing from its current value.
        this.dprQuery?.removeEventListener('change', this.onDprChange);
        this.dprQuery = window.matchMedia?.(`(resolution: ${this.dpr}dppx)`) ?? null;
        this.dprQuery?.addEventListener('change', this.onDprChange);
        this.canvas.width = Math.round(this.cssWidth * this.dpr);
        this.canvas.height = Math.round(this.cssHeight * this.dpr);
        this.canvas.style.width = `${this.cssWidth}px`;
        this.canvas.style.height = `${this.cssHeight}px`;
        // The framing around what covers the view takes the new size at once, as the view does, without easing.
        this.measureCover(false);
        if (!this.framingAnimation) ({ lift: this.followLiftPx, below: this.belowMapPx } = this.coverFraming());
        this.clampCamera();
        this.invalidate();
    }

    /**
     * Publishes the camera as data attributes on the host, for tests and tools: the tile position at the centre of the view,
     * the zoom (as tiles across, and as CSS pixels per tile), whether the view follows the player's character, and where that
     * character is drawn.
     * data-ready is "true" once there is a layout.
     * data-camera-easing is "true" while the camera is easing somewhere: to where a pan button sends it, or to the framing for
     * a sheet that opened, closed or changed size (see coverFraming).
     * It is set as soon as the easing starts, so that it is already set by the time a test sees a sheet open or close.
     */
    publishAttributes() {
        const easing = String(this.cameraAnimation !== null || this.framingAnimation !== null);
        if (this.host.dataset.cameraEasing !== easing) this.host.dataset.cameraEasing = easing;
        const local = this.localCharacter();
        const values = [
            this.cx.toFixed(2),
            this.cy.toFixed(2),
            (this.cssWidth / this.tilePx).toFixed(2),
            this.tilePx.toFixed(2),
            String(this.following),
            local ? local.drawX.toFixed(2) : '',
            local ? local.drawY.toFixed(2) : '',
        ];
        const d = this.host.dataset;
        const ready = this.layout ? 'true' : 'false';
        if (d.ready !== ready) d.ready = ready;
        const key = values.join(';');
        if (key === this.lastAttributes) return;
        this.lastAttributes = key;
        [d.centerX, d.centerY, d.tilesAcross, d.tilePx, d.following, d.localX, d.localY] = values;
    }

    /**
     * Publishes the characters as last pushed, as JSON in the host's data-characters, for tests and tools.
     * There is one entry per character, sorted by id, with its name, the tile it is on (where its feet are), how it is shown
     * (local, away, moving), and what it wears, as its outfit key (outfit-key.js), which is empty for none.
     * The JSON is rebuilt only on a push that changes one of those, which a walking character does a few times a second at
     * most.
     */
    publishCharacters() {
        const list = [...this.characters.values()]
            .map(c => ({ id: c.id, name: c.name, x: Math.floor(c.drawX), y: Math.floor(c.drawY), local: c.isLocal, away: c.isAway, moving: c.isMoving, outfit: c.outfitKey }))
            .sort((a, b) => compare(a.id, b.id));
        const json = JSON.stringify(list);
        if (this.host.dataset.characters !== json) this.host.dataset.characters = json;
    }

    /**
     * Publishes the ground items as last pushed, as JSON in the host's data-ground-items, for tests and tools.
     * There is one entry per stack, sorted by id, with its tile, its icon, its icon art (the art pack's icon that it is drawn
     * with once the pack has loaded, or "" for its emoji), its count, whether it is highlighted, and whether it is drawn
     * beside the player's character (on the character's tile).
     * The JSON is rebuilt only when the stacks change.
     */
    publishGroundItems() {
        const list = this.groundItemList
            .map(item => ({ id: item.id, x: item.x, y: item.y, icon: item.icon, iconArt: item.iconArt, count: item.count, highlighted: item.highlighted, beside: item.beside }))
            .sort((a, b) => compare(a.id, b.id));
        const json = JSON.stringify(list);
        if (this.host.dataset.groundItems !== json) this.host.dataset.groundItems = json;
    }

    /**
     * Publishes the owned allotments as last pushed, as JSON in the host's data-allotment-owners, for tests and tools.
     * There is one entry per allotment, sorted by label, with its owner's name, whether it is the player's own, and the tile
     * its sign stands on (x and y, or null before there is a layout).
     * The JSON is rebuilt only when the owners or the layout change.
     */
    publishAllotmentOwners() {
        const signTile = new Map();
        if (this.layout) {
            for (const [key, owner] of this.signs) signTile.set(owner.label, { x: key % this.layout.width, y: Math.floor(key / this.layout.width) });
        }
        const list = this.allotmentOwners
            .map(o => ({ label: o.label, owner: o.owner, mine: o.mine, x: signTile.get(o.label)?.x ?? null, y: signTile.get(o.label)?.y ?? null }))
            .sort((a, b) => compare(a.label, b.label));
        const json = JSON.stringify(list);
        if (this.host.dataset.allotmentOwners !== json) this.host.dataset.allotmentOwners = json;
    }

    /**
     * Publishes the crops as last pushed, as JSON in the host's data-crops, for tests and tools.
     * There is one entry per crop, sorted by tile (row, then column), with its stage, whether it is ripe, whether it is on the
     * player's own allotment, whether it is highlighted, its art, and the sprite it is drawn with (null while it is drawn
     * with plain shapes).
     * The JSON is rebuilt only when the crops change, and again once the art pack has loaded.
     */
    publishCrops() {
        const list = this.cropList
            .map(c => ({
                x: c.x, y: c.y, stage: c.stage, ripe: c.ripe, mine: c.mine, highlighted: c.highlighted,
                art: c.art, sprite: this.cropSprite(c)?.id ?? null,
            }))
            .sort((a, b) => a.y - b.y || a.x - b.x);
        const json = JSON.stringify(list);
        if (this.host.dataset.crops !== json) this.host.dataset.crops = json;
    }

    /**
     * Publishes the props, as JSON in the host's data-props, for tests and tools.
     * There is one entry per prop, in the layout's order, with:
     * - the top-left tile of its footprint, its size in tiles, and its art;
     * - the sprite it is drawn with once the pack has loaded, or null while its tiles are drawn one by one instead;
     * - how the last frame drew it: drawn is how many times its sprite was drawn (1 while it is in view, and 0 otherwise),
     *   and tilesDrawn is how many of its tiles were drawn one by one.
     * The JSON is rebuilt when the layout is set, once the pack has loaded, and after a frame that draws a prop differently
     * from the frame before.
     */
    publishProps() {
        const list = this.props.map(p => ({
            x: p.x, y: p.y, width: p.width, height: p.height, art: p.art, sprite: this.propSprite(p) ? 'prop.' + p.art : null,
            drawn: p.drawn, tilesDrawn: p.tilesDrawn,
        }));
        const json = JSON.stringify(list);
        if (this.host.dataset.props !== json) this.host.dataset.props = json;
    }

    /**
     * Returns the art pack's sprite for a prop, or undefined before the pack loads or when it has no sprite for the prop.
     */
    propSprite(prop) {
        return this.art?.manifest.assets['prop.' + prop.art];
    }

    /**
     * Publishes the merchant as JSON in the host's data-merchant, for tests and tools, or null before there is a layout.
     * It has the top-left tile of the merchant's footprint, its size in tiles, the sprite it is drawn with (null while it is
     * drawn with plain shapes), and drawn, how many times the last frame drew it (1 while it is in view, and 0 otherwise).
     * The JSON is rebuilt when the layout is set, once the art pack has loaded or failed to load, and after a frame that draws
     * the merchant a different number of times from the frame before.
     */
    publishMerchant() {
        const p = this.merchant;
        const merchant = p
            ? { x: p.x, y: p.y, width: p.width, height: p.height, sprite: this.art?.manifest.assets[MERCHANT_SPRITE] ? MERCHANT_SPRITE : null, drawn: p.drawn }
            : null;
        const json = JSON.stringify(merchant);
        if (this.host.dataset.merchant !== json) this.host.dataset.merchant = json;
    }

    /**
     * Publishes the speech bubbles as last pushed, as JSON in the host's data-chat-bubbles, for tests and tools.
     * There is one entry per bubble, lowest order first, with the character it is over, its order, its whole text, and the
     * lines it is drawn as.
     */
    publishChatBubbles() {
        const json = JSON.stringify(this.chatBubbles.map(b => ({ id: b.id, order: b.order, text: b.text, lines: b.lines })));
        if (this.host.dataset.chatBubbles !== json) this.host.dataset.chatBubbles = json;
    }

    invokeDotnet(method, ...args) {
        if (!this.dotnet) return;
        this.dotnet.invokeMethodAsync(method, ...args).catch(error => console.warn(`[world-map] ${method} failed`, error));
    }

    // --- Drawing -----------------------------------------------------------------------------------------

    draw(now) {
        const ctx = this.ctx;
        const dpr = this.dpr;
        ctx.setTransform(1, 0, 0, 1, 0, 0);
        ctx.fillStyle = COLOR_OUTSIDE;
        ctx.fillRect(0, 0, this.canvas.width, this.canvas.height);
        if (!this.layout) return;

        const tp = this.tilePx;
        // World (tiles) to device pixels: screen = (world - camera) * tilePx + half the view, all times dpr.
        const originX = (this.cssWidth / 2 - this.cx * tp) * dpr;
        const originY = (this.cssHeight / 2 - this.cy * tp) * dpr;
        const scale = tp * dpr;

        const layout = this.layout;
        const x0 = Math.max(0, Math.floor(this.cx - this.cssWidth / 2 / tp));
        const x1 = Math.min(layout.width - 1, Math.ceil(this.cx + this.cssWidth / 2 / tp));
        const y0 = Math.max(0, Math.floor(this.cy - this.cssHeight / 2 / tp));
        const y1 = Math.min(layout.height - 1, Math.ceil(this.cy + this.cssHeight / 2 / tp));

        // Snap tile edges to whole device pixels, so neighbouring tiles never leave a hairline between them.
        const edgeX = x => Math.round(originX + x * scale);
        const edgeY = y => Math.round(originY + y * scale);

        this.drawTerrain(ctx, x0, x1, y0, y1, edgeX, edgeY, originX, originY, scale);
        this.drawAllotmentEdges(ctx, x0, x1, y0, y1, edgeX, edgeY, scale);
        this.drawGrid(ctx, x0, x1, y0, y1, edgeX, edgeY, scale);
        this.drawDecorations(ctx, x0, x1, y0, y1, originX, originY, scale);
        this.drawDestination(ctx, originX, originY, scale, now);
        this.drawCropRings(ctx, x0, x1, y0, y1, originX, originY, scale);
        this.drawGroundItems(ctx, x0, x1, y0, y1, originX, originY, scale);
        this.drawUpright(ctx, x0, x1, y0, y1, originX, originY, scale, now);
    }

    /**
     * Draws the ground in runs of the same ground kind along each row, filled with the pack's repeating textures, or with plain
     * colours before the pack has loaded.
     * Then it shades the ground under the props darker (OBSTACLE_GROUND_SHADE).
     */
    drawTerrain(ctx, x0, x1, y0, y1, edgeX, edgeY, originX, originY, scale) {
        const layout = this.layout;
        const patterns = this.patterns;
        if (patterns) {
            // A texture is a 128 px square that covers one tile, and the textures are anchored to the map's origin, so that the
            // runs join seamlessly.
            const matrix = new DOMMatrix().translate(originX, originY).scale(scale / 128);
            for (const pattern of Object.values(patterns)) pattern.setTransform(matrix);
        }

        for (let y = y0; y <= y1; y++) {
            const top = edgeY(y), bottom = edgeY(y + 1);
            let runStart = x0;
            let runGround = layout.ground[y * layout.width + x0];
            for (let x = x0 + 1; x <= x1 + 1; x++) {
                const ground = x <= x1 ? layout.ground[y * layout.width + x] : -1;
                if (ground === runGround) continue;
                ctx.fillStyle = groundFill(runGround, patterns);
                ctx.fillRect(edgeX(runStart), top, edgeX(x) - edgeX(runStart), bottom - top);
                runStart = x;
                runGround = ground;
            }
        }

        // Shade the ground under the props, in runs along each row.
        ctx.fillStyle = `rgba(0, 0, 0, ${OBSTACLE_GROUND_SHADE})`;
        for (let y = y0; y <= y1; y++) {
            const top = edgeY(y), bottom = edgeY(y + 1);
            let runStart = -1;
            for (let x = x0; x <= x1 + 1; x++) {
                const underProp = x <= x1 && this.propCover.has(y * layout.width + x);
                if (underProp && runStart < 0) runStart = x;
                else if (!underProp && runStart >= 0) {
                    ctx.fillRect(edgeX(runStart), top, edgeX(x) - edgeX(runStart), bottom - top);
                    runStart = -1;
                }
            }
        }
    }

    /**
     * Draws the allotments' edges: a line wherever an allotment tile meets a tile that isn't part of the same allotment.
     * A vacant allotment's edge is a thin dark line.
     * An owned allotment's edge is a thicker line: bright for the player's own allotment, which is also tinted, and pale for
     * someone else's.
     */
    drawAllotmentEdges(ctx, x0, x1, y0, y1, edgeX, edgeY, scale) {
        const layout = this.layout;
        const width = Math.max(1, Math.round(scale * 0.06));
        const ownWidth = Math.max(2, Math.round(scale * 0.09));
        const inAllotment = (x, y, label) =>
            x >= 0 && y >= 0 && x < layout.width && y < layout.height && layout.allotment[y * layout.width + x] === label;
        for (let y = y0; y <= y1; y++) {
            for (let x = x0; x <= x1; x++) {
                const label = layout.allotment[y * layout.width + x];
                if (label === null) continue;
                const l = edgeX(x), r = edgeX(x + 1), t = edgeY(y), b = edgeY(y + 1);
                const owner = this.ownedAllotments.get(label);
                const mine = owner?.mine === true;
                if (mine) {
                    ctx.fillStyle = COLOR_OWN_TINT;
                    ctx.fillRect(l, t, r - l, b - t);
                }
                const w = owner ? ownWidth : width;
                ctx.fillStyle = mine ? COLOR_OWN_EDGE : owner ? COLOR_OTHERS_EDGE : COLOR_SOIL_EDGE;
                if (!inAllotment(x, y - 1, label)) ctx.fillRect(l, t, r - l, w);
                if (!inAllotment(x, y + 1, label)) ctx.fillRect(l, b - w, r - l, w);
                if (!inAllotment(x - 1, y, label)) ctx.fillRect(l, t, w, b - t);
                if (!inAllotment(x + 1, y, label)) ctx.fillRect(r - w, t, w, b - t);
            }
        }
    }

    /** Draws faint tile lines, which fade as the view zooms out past the normal zoom, down to 35% of their full opacity. */
    drawGrid(ctx, x0, x1, y0, y1, edgeX, edgeY, scale) {
        const alpha = clamp((this.tilePx - TILE_PX_FARTHEST) / (TILE_PX_NORMAL - TILE_PX_FARTHEST), 0.35, 1);
        ctx.globalAlpha = alpha;
        ctx.fillStyle = COLOR_GRID;
        const top = edgeY(y0), bottom = edgeY(y1 + 1), left = edgeX(x0), right = edgeX(x1 + 1);
        for (let x = x0; x <= x1 + 1; x++) ctx.fillRect(edgeX(x), top, 1, bottom - top);
        for (let y = y0; y <= y1 + 1; y++) ctx.fillRect(left, edgeY(y), right - left, 1);
        ctx.globalAlpha = 1;
    }

    drawDestination(ctx, originX, originY, scale, now) {
        if (!this.destination) return;
        const x = originX + (this.destination.x + 0.5) * scale;
        const y = originY + (this.destination.y + 0.5) * scale;
        const pulse = 0.85 + 0.15 * Math.sin(now / 180);
        ctx.strokeStyle = 'rgba(255, 253, 246, 0.95)';
        ctx.lineWidth = Math.max(2, scale * 0.07);
        ctx.beginPath();
        ctx.ellipse(x, y, scale * 0.34 * pulse, scale * 0.2 * pulse, 0, 0, Math.PI * 2);
        ctx.stroke();
    }

    /**
     * Draws tufts and wildflowers scattered on the grass, placed by a hash of each tile, so that they don't move between
     * frames.
     * They lie flat, so everything else is drawn over them.
     */
    drawDecorations(ctx, x0, x1, y0, y1, originX, originY, scale) {
        if (!this.art) return;
        const layout = this.layout;
        const s = scale / 64;
        for (let y = y0; y <= y1; y++) {
            for (let x = x0; x <= x1; x++) {
                if (layout.terrain[y * layout.width + x] !== T_GRASS) continue;
                const h = hash(x, y);
                const gx = originX + (x + 0.5) * scale;
                const gy = originY + (y + 0.6) * scale;
                if (h < 0.05) this.sprite(ctx, 'prop.grass-tuft', gx + (hash(y, x) - 0.5) * scale * 0.5, gy, s, null);
                else if (h > 0.985) this.sprite(ctx, 'prop.wildflowers', gx, gy, s, null);
            }
        }
    }

    /**
     * Draws a soft ring on the ground under each visible crop that the player can harvest from where they stand.
     * The ring is nearly as wide as the tile, so that it shows around a ripe crop, which is about a tile wide.
     * The crops themselves stand up from the ground, so they are drawn later, with everything else that does (see drawCrop).
     */
    drawCropRings(ctx, x0, x1, y0, y1, originX, originY, scale) {
        if (this.crops.size === 0) return;
        const width = this.layout.width;
        for (let y = y0; y <= y1; y++) {
            for (let x = x0; x <= x1; x++) {
                const crop = this.crops.get(y * width + x);
                if (!crop?.highlighted) continue;
                const gx = originX + (x + 0.5) * scale;
                const gy = originY + (y + PROP_GROUND) * scale;
                ctx.fillStyle = 'rgba(255, 250, 205, 0.4)';
                ctx.strokeStyle = 'rgba(63, 143, 79, 0.85)';
                ctx.lineWidth = Math.max(1.5 * this.dpr, scale * 0.05);
                ctx.beginPath();
                ctx.ellipse(gx, gy, scale * 0.48, scale * 0.26, 0, 0, Math.PI * 2);
                ctx.fill();
                ctx.stroke();
            }
        }
    }

    /**
     * Returns the sprite a crop is drawn with and the scale to draw it at, or null if the crop is to be drawn with plain
     * shapes: before the art pack loads, or when there is no sprite for it.
     * - In its first growing stage, a crop is drawn as its own sprout if the pack has one, and otherwise as the sprout that
     *   every crop shares.
     * - In its later growing stages, it is drawn as its growing sprite, scaled up to full size over the stages
     *   (CROP_GROWING_SIZES).
     * - Once ripe, it is drawn as its ripe sprite.
     */
    cropSprite(crop) {
        const assets = this.art?.manifest.assets;
        if (!assets || !crop.art) return null;
        let id = `crop.${crop.art}-ripe`, size = 1;
        if (!crop.ripe && crop.stage <= 0) {
            id = assets[`crop.${crop.art}-sprout`] ? `crop.${crop.art}-sprout` : 'crop.sprout';
        } else if (!crop.ripe) {
            id = `crop.${crop.art}-growing`;
            size = CROP_GROWING_SIZES[Math.min(crop.stage, CROP_GROWING_SIZES.length) - 1];
        }
        return assets[id] ? { id, size } : null;
    }

    /** Draws a crop standing on its tile like a prop: as its sprite from the art pack, or with plain shapes without one. */
    drawCrop(ctx, crop, originX, originY, scale) {
        const gx = originX + (crop.x + 0.5) * scale;
        const gy = originY + (crop.y + PROP_GROUND) * scale;
        const sprite = this.cropSprite(crop);
        if (sprite) this.sprite(ctx, sprite.id, gx, gy, sprite.size * scale / 64, null);
        else this.drawCropShapes(ctx, crop, gx, gy, scale);
    }

    /**
     * Draws a crop that has no sprite with plain shapes: a mound of dug soil, and a plant that grows taller and leafier with
     * each stage.
     * A ripe crop has its produce's icon on it, and a warm glow behind it.
     */
    drawCropShapes(ctx, crop, cx, groundY, s) {
        const dpr = this.dpr;
        // How far the crop has grown: from 1 / (cropGrowingStages + 1) when it is just planted, to 1 when it is ripe.
        const growth = crop.ripe ? 1 : clamp((crop.stage + 1) / (this.cropGrowingStages + 1), 0, 1);

        if (crop.ripe) {
            const glow = ctx.createRadialGradient(cx, groundY - s * 0.2, 0, cx, groundY - s * 0.2, s * 0.5);
            glow.addColorStop(0, 'rgba(255, 236, 140, 0.75)');
            glow.addColorStop(1, 'rgba(255, 236, 140, 0)');
            ctx.fillStyle = glow;
            ctx.fillRect(cx - s * 0.5, groundY - s * 0.7, s, s);
        }

        // The mound of soil the seed went into.
        ctx.fillStyle = 'rgba(58, 34, 14, 0.75)';
        ctx.beginPath();
        ctx.ellipse(cx, groundY, s * 0.28, s * 0.1, 0, 0, Math.PI * 2);
        ctx.fill();

        // The stem, and pairs of leaves up it: one pair when the crop is just planted, and more as it grows.
        const height = s * (0.1 + 0.32 * growth);
        const leafPairs = crop.ripe ? 3 : crop.stage + 1;
        ctx.strokeStyle = '#3f7d2c';
        ctx.lineWidth = Math.max(dpr, s * 0.04);
        ctx.lineCap = 'round';
        ctx.beginPath();
        ctx.moveTo(cx, groundY);
        ctx.lineTo(cx, groundY - height);
        ctx.stroke();
        ctx.fillStyle = crop.ripe ? '#4f9a33' : '#62b043';
        for (let i = 0; i < leafPairs; i++) {
            const along = (i + 1) / (leafPairs + 0.5);
            const ly = groundY - height * along;
            const size = s * (0.08 + 0.07 * growth) * (1 - i * 0.12);
            for (const side of [-1, 1]) {
                ctx.beginPath();
                ctx.ellipse(cx + side * size * 0.9, ly, size, size * 0.45, side * -0.5, 0, Math.PI * 2);
                ctx.fill();
            }
        }

        if (crop.ripe) {
            const size = s * 0.5;
            const image = this.itemIcon(crop.icon, size);
            const drawn = image.width * size / image.iconPx;
            ctx.drawImage(image, cx - drawn / 2, groundY - height - drawn * 0.35, drawn, drawn);
        }
    }

    /**
     * Draws the stacks of items lying on the visible tiles.
     * Each stack is an icon, with a count badge when it holds more than one item.
     * Several stacks on one tile are set apart (see itemPlaces), and the stacks that the player can pick up from where they
     * stand have a highlight under them.
     * The stacks lie flat, so obstacles and characters are drawn over them.
     */
    drawGroundItems(ctx, x0, x1, y0, y1, originX, originY, scale) {
        if (this.groundItems.size === 0) return;
        const width = this.layout.width;
        for (let y = y0; y <= y1; y++) {
            for (let x = x0; x <= x1; x++) {
                const stacks = this.groundItems.get(y * width + x);
                if (!stacks) continue;
                const size = itemSize(stacks) * scale;
                itemPlaces(stacks).forEach((place, i) =>
                    this.drawGroundItem(ctx, stacks[i], originX + (x + place.x) * scale, originY + (y + place.y) * scale, size, place.more, place.badgeLeft));
            }
        }
    }

    drawGroundItem(ctx, item, cx, cy, size, more, badgeLeft) {
        const dpr = this.dpr;
        if (item.highlighted) {
            ctx.fillStyle = 'rgba(255, 250, 205, 0.55)';
            ctx.strokeStyle = 'rgba(63, 143, 79, 0.95)';
            ctx.lineWidth = Math.max(1.5 * dpr, size * 0.07);
            roundRect(ctx, cx - size * 0.62, cy - size * 0.62, size * 1.24, size * 1.24, size * 0.28);
            ctx.fill();
            ctx.setLineDash([size * 0.18, size * 0.12]);
            ctx.stroke();
            ctx.setLineDash([]);
        }
        // A soft shadow, so that the icon reads as lying on the ground.
        ctx.fillStyle = 'rgba(30, 40, 10, 0.22)';
        ctx.beginPath();
        ctx.ellipse(cx, cy + size * 0.36, size * 0.4, size * 0.13, 0, 0, Math.PI * 2);
        ctx.fill();

        const image = this.itemIcon(item.icon, size, item.iconArt);
        const drawn = image.width * size / image.iconPx;
        ctx.drawImage(image, cx - drawn / 2, cy - drawn / 2, drawn, drawn);

        const label = more > 0 ? `+${more}` : item.count > 1 ? String(item.count) : '';
        if (!label) return;
        const fontPx = Math.max(8 * dpr, Math.min(11 * dpr, size * 0.42));
        ctx.font = `700 ${fontPx}px system-ui, sans-serif`;
        ctx.textAlign = 'center';
        ctx.textBaseline = 'middle';
        const w = Math.max(fontPx * 1.3, ctx.measureText(label).width + fontPx * 0.6);
        const h = fontPx * 1.3;
        // The count badge goes on a top corner of the icon, so that it covers as little of the icon, and of the character,
        // as it can.
        // For the stack at the front left of the player's tile (badgeLeft), it goes on the left corner, away from the
        // character.
        const bx = badgeLeft ? cx - size * 0.46 : cx + size * 0.46;
        const by = cy - size * 0.42;
        ctx.fillStyle = 'rgba(255, 253, 246, 0.96)';
        ctx.strokeStyle = 'rgba(70, 58, 24, 0.35)';
        ctx.lineWidth = dpr;
        roundRect(ctx, bx - w / 2, by - h / 2, w, h, h / 2);
        ctx.fill();
        ctx.stroke();
        ctx.fillStyle = '#2b2a1f';
        ctx.fillText(label, bx, by + 0.5 * dpr);
    }

    /**
     * Returns an item's icon drawn on a canvas of its own, from the cache (see ITEM_IMAGE_STEPS_PER_DOUBLING).
     * The canvas is drawn at the nearest of a few sizes at or above the size wanted, and its iconPx is the size it was drawn
     * for.
     * If art names an icon in the art pack (icon.<art>) and the pack has loaded, the canvas holds that icon's image from the
     * pack, scaled down once here rather than on every frame.
     * Otherwise, and also for an icon the pack doesn't have, it holds the icon's text, an emoji.
     */
    itemIcon(icon, size, art = '') {
        const step = Math.ceil(Math.log2(Math.max(4, size)) * ITEM_IMAGE_STEPS_PER_DOUBLING);
        const px = Math.round(Math.pow(2, step / ITEM_IMAGE_STEPS_PER_DOUBLING));
        const asset = art ? this.art?.manifest.assets[`icon.${art}`] : null;
        const key = asset ? `art:${art}|${px}` : `${icon}|${px}`;
        let image = this.itemImages.get(key);
        if (!image) {
            if (this.itemImages.size >= ITEM_IMAGE_CACHE_LIMIT) this.itemImages.clear();
            image = document.createElement('canvas');
            image.iconPx = px;
            image.width = image.height = Math.ceil(px * 1.25);
            const c = image.getContext('2d');
            if (asset) {
                // The art fills the same square that an emoji of this size takes up: about 1.1 × px, centred.
                const drawn = px * 1.1, at = (image.width - drawn) / 2;
                c.imageSmoothingQuality = 'high';
                c.drawImage(this.art.images[`icon.${art}`], at, at, drawn, drawn);
            } else {
                c.font = `${Math.round(px * 0.9)}px ${ITEM_FONT}`;
                c.textAlign = 'center';
                c.textBaseline = 'middle';
                c.fillStyle = '#2b2a1f';
                c.fillText(icon || '?', image.width / 2, image.height / 2 + px * 0.05);
            }
            this.itemImages.set(key, image);
        }
        return image;
    }

    /**
     * Draws everything that stands up from the ground (obstacles, the merchant, signs, crops and characters) in depth order:
     * by where each thing touches the ground, so that nearer things are drawn over farther ones.
     * Tall sprites reach up into the rows above them, so up to 3 rows below the view are drawn too.
     * Characters more than VIEW_MARGIN tiles outside the view are skipped.
     * The name tags and the speech bubbles are drawn last, over everything else.
     */
    drawUpright(ctx, x0, x1, y0, y1, originX, originY, scale, now) {
        const layout = this.layout;
        const view = this.viewTiles(VIEW_MARGIN);
        // The characters in view, sorted by where their feet are drawn, which includes their offset on a shared tile.
        const characters = [...this.characters.values()]
            .filter(c => inView(c, view))
            .sort((a, b) => (a.drawY + a.spreadY) - (b.drawY + b.spreadY) || compare(a.id, b.id));
        let next = 0;
        const rowFrom = y0;
        const rowTo = Math.min(layout.height - 1, y1 + 3);
        const colFrom = Math.max(0, x0 - 1);
        const colTo = Math.min(layout.width - 1, x1 + 1);

        for (const prop of this.props) {
            prop.drawn = 0;
            prop.tilesDrawn = 0;
        }
        const merchant = this.merchant;
        const merchantDrawnBefore = merchant?.drawn;
        if (merchant) merchant.drawn = 0;
        for (let y = rowFrom; y <= rowTo; y++) {
            // The characters whose feet are above this row's props stand behind them, so they are drawn first.
            while (next < characters.length && characters[next].drawY + characters[next].spreadY < y + PROP_GROUND) {
                this.drawCharacter(ctx, characters[next], originX, originY, scale, now);
                next++;
            }
            // A prop over several tiles stands on the bottom row of its footprint, so it is drawn with that row, before the row's
            // one-tile things (drawProp), which stand in front of its edges.
            for (const prop of this.propsByRow.get(y) ?? []) {
                if (isOneTile(prop)) continue;
                if (prop.x + prop.width - 1 >= colFrom && prop.x <= colTo) this.drawPropSprite(ctx, prop, originX, originY, scale);
            }
            // So is the merchant.
            if (merchant && merchant.y + merchant.height - 1 === y && merchant.x + merchant.width - 1 >= colFrom && merchant.x <= colTo) {
                this.drawMerchantOnce(ctx, merchant, originX, originY, scale);
            }
            for (let x = colFrom; x <= colTo; x++) {
                this.drawProp(ctx, x, y, originX, originY, scale);
                if (this.signs.has(y * layout.width + x)) this.drawSign(ctx, x, y, originX, originY, scale);
                // A crop on a sign's tile stands in front of the sign, so that it can still be seen.
                const crop = this.crops.get(y * layout.width + x);
                if (crop) this.drawCrop(ctx, crop, originX, originY, scale);
            }
        }
        while (next < characters.length) {
            this.drawCharacter(ctx, characters[next], originX, originY, scale, now);
            next++;
        }
        const propsDrawn = this.props.map(p => `${p.drawn},${p.tilesDrawn}`).join(';');
        if (propsDrawn !== this.lastPropsDrawn) {
            this.lastPropsDrawn = propsDrawn;
            this.publishProps();
        }
        if (merchant && merchant.drawn !== merchantDrawnBefore) this.publishMerchant();
        // The name tags go over everything, so that a character behind a tree can still be found.
        // The tags of the characters on a shared tile are stacked, one above the other.
        // The owners' names on the allotment signs go first, so that a character's tag is drawn over a sign's.
        ctx.font = `600 ${11 * this.dpr}px system-ui, sans-serif`;
        ctx.textAlign = 'center';
        ctx.textBaseline = 'middle';
        this.drawSignTags(ctx, colFrom, colTo, rowFrom, rowTo, originX, originY, scale);
        for (const c of characters) {
            if (c.onSharedTile) continue;
            const g = this.characterGround(c, originX, originY, scale, now);
            // tagTop is where a speech bubble over the character goes: above its name tag, or above its head if it has no name.
            c.tagTop = this.headTop(c, g.y, scale) - 3 * this.dpr;
            if (!c.name) continue;
            const { w, h } = this.tagSize(ctx, c.name);
            c.tagTop -= h;
            this.drawTag(ctx, c.name, g.x, c.tagTop, w, h, c.isLocal ? 'local' : 'other', c.isAway);
        }
        const published = [];
        for (const tile of this.sharedTiles) published.push(this.drawSharedTileTags(ctx, tile, originX, originY, scale, now));
        this.publishSharedTiles(published);
        // The speech bubbles go over the name tags, in order, so that the one with the highest order (normally the newest)
        // is on top where they overlap.
        this.drawChatBubbles(ctx, characters, originX, originY, scale, now);
    }

    /**
     * Draws the speech bubbles over the characters in view (see setChatBubbles).
     * Each bubble is centred over its character, above its name tag, or above the whole stack of tags on a shared tile, and
     * kept inside the view.
     * They are drawn in order, so that the one with the highest order is on top.
     */
    drawChatBubbles(ctx, characters, originX, originY, scale, now) {
        if (this.chatBubbles.length === 0) return;
        const dpr = this.dpr;
        const inView = new Map(characters.map(c => [c.id, c]));
        ctx.font = `500 ${BUBBLE_FONT_PX * dpr}px system-ui, sans-serif`;
        ctx.textAlign = 'center';
        ctx.textBaseline = 'middle';
        ctx.lineWidth = dpr;
        for (const b of this.chatBubbles) {
            const c = inView.get(b.id);
            if (!c || c.tagTop === undefined || b.lines.length === 0) continue;
            const x = this.characterGround(c, originX, originY, scale, now).x;
            let textWidth = 0;
            for (const line of b.lines) textWidth = Math.max(textWidth, ctx.measureText(line).width);
            const w = textWidth + 2 * BUBBLE_PAD_X * dpr;
            const h = (b.lines.length * BUBBLE_LINE_PX + 2 * BUBBLE_PAD_Y) * dpr;
            const bottom = c.tagTop - (2 + BUBBLE_TAIL_PX) * dpr;
            const top = bottom - h;
            const left = clamp(x - w / 2, 2 * dpr, this.canvas.width - w - 2 * dpr);
            const tailX = clamp(x, left + 10 * dpr, left + w - 10 * dpr);
            const tail = BUBBLE_TAIL_PX * dpr;

            ctx.globalAlpha = c.isAway ? 0.7 : 1;
            ctx.fillStyle = 'rgba(255, 255, 255, 0.97)';
            ctx.strokeStyle = 'rgba(70, 58, 24, 0.35)';
            roundRect(ctx, left, top, w, h, 8 * dpr);
            ctx.fill();
            ctx.stroke();
            ctx.beginPath();
            ctx.moveTo(tailX - tail, bottom - dpr);
            ctx.lineTo(tailX, bottom + tail);
            ctx.lineTo(tailX + tail, bottom - dpr);
            ctx.closePath();
            ctx.fill();
            ctx.beginPath();
            ctx.moveTo(tailX - tail, bottom);
            ctx.lineTo(tailX, bottom + tail);
            ctx.lineTo(tailX + tail, bottom);
            ctx.stroke();

            ctx.fillStyle = '#2b2a1f';
            b.lines.forEach((line, i) =>
                ctx.fillText(line, left + w / 2, top + (BUBBLE_PAD_Y + BUBBLE_LINE_PX * (i + 0.5)) * dpr + 0.5 * dpr));
            ctx.globalAlpha = 1;
        }
    }

    /**
     * Lays a bubble's text out in lines of at most BUBBLE_MAX_WIDTH CSS px.
     * Lines break between words, and a word too long for a line breaks between its characters (grapheme clusters).
     * There are at most BUBBLE_MAX_LINES lines, and the last one ends in an ellipsis when the text doesn't fit.
     * The text is measured in CSS px, so the layout holds at any device pixel ratio.
     */
    bubbleLines(text) {
        const ctx = this.ctx;
        ctx.save();
        ctx.setTransform(1, 0, 0, 1, 0, 0);
        ctx.font = BUBBLE_FONT;
        const fits = s => ctx.measureText(s).width <= BUBBLE_MAX_WIDTH;

        // The words, and the pieces of the words too long for a line, each with whether a space goes before it.
        const pieces = [];
        for (const word of text.split(' ')) {
            if (!word) continue;
            if (fits(word)) {
                pieces.push({ s: word, space: true });
                continue;
            }
            let part = '';
            let first = true;
            for (const g of graphemes(word)) {
                if (part && !fits(part + g)) {
                    pieces.push({ s: part, space: first });
                    part = '';
                    first = false;
                }
                part += g;
            }
            if (part) pieces.push({ s: part, space: first });
        }

        const lines = [];
        let line = '';
        for (const p of pieces) {
            const candidate = line === '' ? p.s : line + (p.space ? ' ' : '') + p.s;
            if (line === '' || fits(candidate)) {
                line = candidate;
            } else {
                lines.push(line);
                line = p.s;
            }
        }
        if (line) lines.push(line);

        const shown = lines.slice(0, BUBBLE_MAX_LINES);
        if (lines.length > BUBBLE_MAX_LINES) {
            const last = graphemes(shown[shown.length - 1]);
            while (last.length > 0 && !fits(last.join('') + '…')) last.pop();
            shown[shown.length - 1] = last.join('').trimEnd() + '…';
        }
        ctx.restore();
        return shown;
    }

    /**
     * Draws a prop (see setLayout) as one sprite over its footprint.
     * The sprite's base is centred across the footprint's width, on the ground line of the footprint's bottom row, where that
     * row's props stand (PROP_GROUND).
     * Without the sprite, drawProp draws the prop's tiles one by one, as plain rocks.
     */
    drawPropSprite(ctx, prop, originX, originY, scale) {
        if (!this.propSprite(prop)) return;
        const gx = originX + (prop.x + prop.width / 2) * scale;
        const gy = originY + (prop.y + prop.height - 1 + PROP_GROUND) * scale;
        this.sprite(ctx, 'prop.' + prop.art, gx, gy, scale / 64, null);
        prop.drawn++;
    }

    /**
     * Draws the merchant (see setLayout) once over its footprint, as a prop over several tiles is drawn.
     * The sprite's base is centred across the footprint's width, on the ground line of the footprint's bottom row
     * (PROP_GROUND).
     * Without the sprite, the merchant is drawn with plain shapes about as wide as the footprint.
     */
    drawMerchantOnce(ctx, merchant, originX, originY, scale) {
        const gx = originX + (merchant.x + merchant.width / 2) * scale;
        const gy = originY + (merchant.y + merchant.height - 1 + PROP_GROUND) * scale;
        this.sprite(ctx, MERCHANT_SPRITE, gx, gy, scale / 64, () => drawMerchant(ctx, gx, gy, scale * 0.75 * merchant.width));
        merchant.drawn++;
    }

    /**
     * Draws what stands up from one tile on its own, in its row's left-to-right order: a one-tile prop such as a boulder, a plain
     * rock on each tile of a prop that has no sprite, and a tree or a crag on every obstacle tile that no prop covers.
     */
    drawProp(ctx, x, y, originX, originY, scale) {
        const layout = this.layout;
        const gx = originX + (x + 0.5) * scale;
        const gy = originY + (y + PROP_GROUND) * scale;
        const covering = this.propCover.get(y * layout.width + x);
        if (covering) {
            if (this.propSprite(covering)) {
                // A one-tile prop, such as a boulder, is drawn here, in order with the other one-tile things.
                // A bigger one is drawn once over its whole footprint, before its bottom row's one-tile things (drawUpright).
                if (isOneTile(covering)) this.drawPropSprite(ctx, covering, originX, originY, scale);
                return;
            }
            covering.tilesDrawn++;
            fallbackRock(ctx, gx, gy, scale);
            return;
        }
        const terrain = layout.terrain[y * layout.width + x];
        const h = hash(x, y);
        const s = scale / 64;

        switch (terrain) {
            case T_OBSTACLE: {
                // An obstacle that no prop covers is part of the forest-covered slopes around the clearing: a tree or a crag on
                // every tile, so that no blocked tile looks bare, varied by a hash of the tile's position.
                const id = h < 0.55 ? 'prop.pine-tree' : h < 0.8 ? 'prop.deciduous-tree' : 'prop.cliff';
                this.sprite(ctx, id, gx + (hash(y, x) - 0.5) * scale * 0.3, gy, s * 0.9,
                    () => fallbackTree(ctx, gx, gy, scale));
                break;
            }
        }
    }

    /** Draws the sign on an owned allotment's front tile (see indexSigns), standing on the tile like a prop. */
    drawSign(ctx, x, y, originX, originY, scale) {
        const gx = originX + (x + 0.5) * scale;
        const gy = originY + (y + PROP_GROUND) * scale;
        this.sprite(ctx, 'prop.ownership-sign', gx, gy, scale / 64, () => fallbackSign(ctx, gx, gy, scale));
    }

    /** Returns where the top of a sign is drawn, for a sign on a tile whose ground line is at groundY. */
    signTop(groundY, scale) {
        const asset = this.art?.manifest.assets['prop.ownership-sign'];
        return asset ? groundY - (asset.anchor?.[1] ?? asset.height) * (scale / 64) : groundY - scale * 0.8;
    }

    /**
     * Draws the owner's name over each sign in view.
     * The player's own name is in the accent colour, as on their character's name tag.
     */
    drawSignTags(ctx, colFrom, colTo, rowFrom, rowTo, originX, originY, scale) {
        if (this.signs.size === 0) return;
        const width = this.layout.width;
        for (const [key, owner] of this.signs) {
            const x = key % width, y = Math.floor(key / width);
            if (x < colFrom || x > colTo || y < rowFrom || y > rowTo || !owner.owner) continue;
            const gx = originX + (x + 0.5) * scale;
            const top = this.signTop(originY + (y + PROP_GROUND) * scale, scale);
            const { w, h } = this.tagSize(ctx, owner.owner);
            this.drawTag(ctx, owner.owner, gx, top - 2 * this.dpr - h, w, h, owner.mine ? 'local' : 'other', false);
        }
    }

    /**
     * Draws the art pack's sprite `id` with its anchor at (groundX, groundY).
     * Before the pack loads, or if the pack has no such sprite, it calls `fallback` instead, if there is one.
     */
    sprite(ctx, id, groundX, groundY, scale, fallback) {
        const asset = this.art?.manifest.assets[id];
        if (!asset) {
            fallback?.();
            return;
        }
        const [ax, ay] = asset.anchor ?? [0, 0];
        ctx.drawImage(this.art.images[id], groundX - ax * scale, groundY - ay * scale, asset.width * scale, asset.height * scale);
    }

    /**
     * Returns the character composed in its outfit and facing, and the first row of it that isn't transparent, from the cache.
     * Returns null before the art pack loads.
     */
    characterImage(c) {
        if (!this.art) return null;
        const key = `${c.facing}|${c.outfitKey}`;
        let composed = this.characterCache.get(key);
        if (!composed) {
            let image;
            try {
                image = composeCharacter(this.art, c.facing, c.outfit);
            } catch (error) {
                // composeCharacter throws for a garment that the pack doesn't have.
                console.warn('[world-map] Could not dress a character; drawing the base.', error);
                image = composeCharacter(this.art, c.facing, {});
            }
            composed = { image, top: firstOpaqueRow(image) };
            // The cache has one entry per outfit and facing seen, which is usually few.
            // Its bound keeps a long session with many changes of clothes from holding on to every combination it ever drew.
            // The oldest entry is evicted first, as a Map keeps insertion order.
            if (this.characterCache.size >= CHARACTER_CACHE_MAX) this.characterCache.delete(this.characterCache.keys().next().value);
            this.characterCache.set(key, composed);
        }
        return composed;
    }

    characterGround(c, originX, originY, scale, now) {
        const bob = c.isMoving ? Math.abs(Math.sin(now / 110)) * 0.08 : 0;
        const x = c.drawX + c.spreadX, y = c.drawY + c.spreadY;
        return { x: originX + x * scale, y: originY + (y - bob) * scale, footY: originY + y * scale };
    }

    drawCharacter(ctx, c, originX, originY, scale, now) {
        const g = this.characterGround(c, originX, originY, scale, now);
        ctx.globalAlpha = c.isAway ? 0.45 : 1;

        // A soft shadow; the player's own character also stands on a pale ring.
        ctx.fillStyle = 'rgba(30, 40, 10, 0.25)';
        ctx.beginPath();
        ctx.ellipse(g.x, g.footY, scale * 0.28, scale * 0.12, 0, 0, Math.PI * 2);
        ctx.fill();
        if (c.isLocal) {
            ctx.strokeStyle = 'rgba(255, 253, 246, 0.95)';
            ctx.lineWidth = Math.max(1.5, scale * 0.05);
            ctx.beginPath();
            ctx.ellipse(g.x, g.footY, scale * 0.36, scale * 0.17, 0, 0, Math.PI * 2);
            ctx.stroke();
        }

        const composed = this.characterImage(c);
        if (composed) {
            const image = composed.image;
            const [ax, ay] = this.art.manifest.characterAnchor;
            const s = scale / 64;
            ctx.drawImage(image, g.x - ax * s, g.y - ay * s, image.width * s, image.height * s);
        } else {
            fallbackCharacter(ctx, g.x, g.y, scale, c.isLocal);
        }
        ctx.globalAlpha = 1;
    }

    /**
     * Draws the name tags of the characters on a shared tile.
     * The tags are stacked upwards from just above the highest head among the characters, in the order the characters take
     * their places, so the player's own tag is nearest the heads.
     * Each tag is centred over its character.
     * With more than TAG_STACK_MAX characters, the last tag says how many more there are.
     * Returns the tile as it is published for tests (see publishSharedTiles).
     */
    drawSharedTileTags(ctx, tile, originX, originY, scale, now) {
        const dpr = this.dpr;
        const centreX = originX + (tile.x + 0.5) * scale;
        const centreY = originY + (tile.y + 0.5) * scale;
        const shown = tile.characters.length > TAG_STACK_MAX ? tile.characters.slice(0, TAG_STACK_MAX - 1) : tile.characters;
        const more = tile.characters.length - shown.length;

        let top = Infinity;
        for (const c of tile.characters) top = Math.min(top, this.headTop(c, this.characterGround(c, originX, originY, scale, now).y, scale));
        let y = top - 3 * dpr;
        const tags = [];
        const place = (label, x, style, away) => {
            const { w, h } = this.tagSize(ctx, label);
            y -= h;
            this.drawTag(ctx, label, x, y, w, h, style, away);
            tags.push({ label, x: round1((x - w / 2 - centreX) / dpr), y: round1((y - centreY) / dpr), w: round1(w / dpr), h: round1(h / dpr) });
            y -= 2 * dpr;
        };
        for (const c of shown) {
            if (c.name) place(c.name, this.characterGround(c, originX, originY, scale, now).x, c.isLocal ? 'local' : 'other', c.isAway);
        }
        if (more > 0) place(`+${more}`, centreX, 'more', false);
        // A speech bubble over any of these characters goes above the whole stack, so that it covers none of their names.
        for (const c of tile.characters) c.tagTop = y + 2 * dpr;

        return {
            x: tile.x,
            y: tile.y,
            characters: tile.characters.map(c => ({ id: c.id, dx: round2(c.targetSpreadX), dy: round2(c.targetSpreadY) })),
            tags,
        };
    }

    /** Returns a name tag's size in device px, for a label in the tag font, which must be set on ctx. */
    tagSize(ctx, label) {
        const dpr = this.dpr;
        const widthKey = `${label}|${dpr}`;
        let textWidth = this.tagWidths.get(widthKey);
        if (textWidth === undefined) {
            textWidth = ctx.measureText(label).width;
            this.tagWidths.set(widthKey, textWidth);
        }
        return { w: textWidth + 12 * dpr, h: 17 * dpr };
    }

    /**
     * Returns where the top of the character is drawn, a hat included, for its feet at groundY.
     * Without the art pack, it is the top of the stand-in shape.
     */
    headTop(c, groundY, scale) {
        const composed = this.characterImage(c);
        return composed
            ? groundY - (this.art.manifest.characterAnchor[1] - composed.top) * (scale / 64)
            : groundY - scale * 1.6;
    }

    /**
     * Draws a name tag centred on x, with its top at y.
     * The player's own tag is in the accent colour, and a tag that counts more characters is in a muted one.
     */
    drawTag(ctx, label, x, y, w, h, style, away) {
        const dpr = this.dpr;
        ctx.globalAlpha = away ? 0.55 : 1;
        ctx.fillStyle = style === 'local' ? '#2f6b3f' : style === 'more' ? 'rgba(236, 229, 206, 0.95)' : 'rgba(255, 253, 246, 0.95)';
        ctx.strokeStyle = style === 'local' ? '#24542f' : 'rgba(70, 58, 24, 0.25)';
        ctx.lineWidth = dpr;
        roundRect(ctx, x - w / 2, y, w, h, h / 2);
        ctx.fill();
        ctx.stroke();
        ctx.fillStyle = style === 'local' ? '#ffffff' : style === 'more' ? '#5b5640' : '#2b2a1f';
        ctx.fillText(label, x, y + h / 2 + 0.5 * dpr);
        ctx.globalAlpha = 1;
    }

    /**
     * Publishes the tiles in view that several characters stand still on, as JSON in the host's data-shared-tiles, for tests
     * and tools.
     * There is one entry per tile, sorted by row and then column, with:
     * - its x and y;
     * - its characters, in the order they take their places, each with its offset (dx, dy) in tiles from the tile's centre
     *   once in place;
     * - the name tags stacked over it, from the bottom up, each with its label and its rectangle (x, y, w, h) in CSS px from
     *   the tile's centre on screen.
     * The attribute is written only when the JSON changes.
     */
    publishSharedTiles(tiles) {
        const json = JSON.stringify(tiles);
        if (this.host.dataset.sharedTiles !== json) this.host.dataset.sharedTiles = json;
    }
}

// --- Helpers -----------------------------------------------------------------------------------------------

/**
 * Returns where the stacks on one tile lie, as fractions of the tile from its top-left corner, with one entry per place, in
 * the order the stacks were pushed.
 * One stack lies in the middle, two side by side, three in a triangle, and four in a square.
 * With more than four, the fourth place stands for the rest, and its `more` says how many stacks it stands for.
 *
 * On the tile where the player's own character stands still (the stacks are marked "beside"), the stacks lie at the front
 * of the tile instead, below the character's feet and off to the side, where the character doesn't hide them.
 * One stack lies at the front right, and two at the front corners; with more than two, the second place stands for the rest.
 * The stack at the front left has its count badge on its left (badgeLeft), away from the character.
 */
function itemPlaces(stacks) {
    if (stacks[0].beside) {
        if (stacks.length === 1) return [{ x: 0.8, y: 0.82, more: 0 }];
        const places = [{ x: 0.2, y: 0.82, more: 0, badgeLeft: true }, { x: 0.8, y: 0.82, more: 0 }];
        if (stacks.length > ITEM_PLACES_BESIDE) places[ITEM_PLACES_BESIDE - 1].more = stacks.length - (ITEM_PLACES_BESIDE - 1);
        return places;
    }
    switch (stacks.length) {
        case 1: return [{ x: 0.5, y: 0.5, more: 0 }];
        case 2: return [{ x: 0.27, y: 0.5, more: 0 }, { x: 0.73, y: 0.5, more: 0 }];
        case 3: return [{ x: 0.27, y: 0.3, more: 0 }, { x: 0.73, y: 0.3, more: 0 }, { x: 0.5, y: 0.72, more: 0 }];
        default: {
            const places = [{ x: 0.27, y: 0.28, more: 0 }, { x: 0.73, y: 0.28, more: 0 }, { x: 0.27, y: 0.72, more: 0 }, { x: 0.73, y: 0.72, more: 0 }];
            if (stacks.length > ITEM_PLACES) places[ITEM_PLACES - 1].more = stacks.length - (ITEM_PLACES - 1);
            return places;
        }
    }
}

/** Returns the size of each icon on a tile with these stacks, as a fraction of a tile. */
function itemSize(stacks) {
    if (stacks[0].beside) return stacks.length === 1 ? ITEM_SIZE_BESIDE : ITEM_SIZE_BESIDE_SHARED;
    return stacks.length === 1 ? ITEM_SIZE_ALONE : ITEM_SIZE_SHARED;
}

function inView(c, view) {
    return c.drawX >= view.x0 && c.drawX <= view.x1 && c.drawY >= view.y0 && c.drawY <= view.y1;
}

/** Returns the first row of a canvas that has a pixel more than faintly opaque (alpha above 16), or 0 if there is none. */
function firstOpaqueRow(canvas) {
    const { width, height } = canvas;
    const data = canvas.getContext('2d').getImageData(0, 0, width, height).data;
    for (let y = 0; y < height; y++)
        for (let x = 0; x < width; x++)
            if (data[(y * width + x) * 4 + 3] > 16) return y;
    return 0;
}

/**
 * Returns the ground kind that a tile is drawn on, from its terrain kind and whether a prop covers it.
 * A prop stands on grass, and the merchant stands on the path.
 * An obstacle tile that no prop covers has a ground of its own, the mountainside's (COLOR_MOUNTAIN).
 */
function groundOf(terrain, underProp) {
    switch (terrain) {
        case T_PATH: case T_MERCHANT: return T_PATH;
        case T_WATER: return T_WATER;
        case T_SOIL: return T_SOIL;
        case T_OBSTACLE: return underProp ? T_GRASS : T_OBSTACLE;
        default: return T_GRASS;
    }
}

function groundFill(ground, patterns) {
    if (ground === T_OBSTACLE) return COLOR_MOUNTAIN;
    if (patterns && patterns[ground]) return patterns[ground];
    switch (ground) {
        case T_PATH: return '#e9bd6c';
        case T_WATER: return '#63c7d8';
        case T_SOIL: return '#7a4a26';
        default: return '#93cf45';
    }
}

/** Creates a repeating pattern for each ground texture in the pack, from the texture's image. */
function createPatterns(ctx, art) {
    const patterns = {};
    const textures = { [T_GRASS]: 'terrain.grass', [T_PATH]: 'terrain.dirt', [T_WATER]: 'terrain.water', [T_SOIL]: 'terrain.soil' };
    for (const [ground, id] of Object.entries(textures)) {
        if (!art.manifest.assets[id]) continue;
        patterns[ground] = ctx.createPattern(art.images[id], 'repeat');
    }
    return patterns;
}

/**
 * Draws the merchant with plain shapes, for when the art pack has no sprite for it: a stall with a striped awning, whose
 * counter is 1.3 x scale wide, standing on (gx, groundY).
 */
function drawMerchant(ctx, gx, groundY, scale) {
    const w = scale * 1.3;
    const counterH = scale * 0.5;
    const postH = scale * 1.2;
    const left = gx - w / 2;
    ctx.fillStyle = 'rgba(30, 40, 10, 0.25)';
    ctx.beginPath();
    ctx.ellipse(gx, groundY, w * 0.55, scale * 0.15, 0, 0, Math.PI * 2);
    ctx.fill();
    // Posts and counter.
    ctx.fillStyle = '#7b4f2a';
    ctx.fillRect(left + w * 0.04, groundY - postH, scale * 0.08, postH);
    ctx.fillRect(left + w * 0.96 - scale * 0.08, groundY - postH, scale * 0.08, postH);
    ctx.fillStyle = '#a8703d';
    ctx.fillRect(left, groundY - counterH, w, counterH);
    ctx.fillStyle = '#8a5a30';
    ctx.fillRect(left, groundY - counterH, w, scale * 0.08);
    // The awning: cream and red stripes.
    const awningTop = groundY - postH - scale * 0.3;
    const stripes = 6;
    for (let i = 0; i < stripes; i++) {
        ctx.fillStyle = i % 2 === 0 ? '#f6ecd6' : '#c9483c';
        ctx.fillRect(left - scale * 0.08 + i * (w + scale * 0.16) / stripes, awningTop, (w + scale * 0.16) / stripes + 0.5, scale * 0.34);
    }
}

function fallbackSign(ctx, gx, gy, scale) {
    ctx.fillStyle = '#7b4f2a';
    ctx.fillRect(gx - scale * 0.04, gy - scale * 0.6, scale * 0.08, scale * 0.6);
    ctx.fillStyle = '#b07a45';
    ctx.fillRect(gx - scale * 0.32, gy - scale * 0.8, scale * 0.64, scale * 0.32);
}

/** Returns whether a prop's footprint is a single tile, as a boulder's is. */
function isOneTile(prop) {
    return prop.width === 1 && prop.height === 1;
}

function fallbackRock(ctx, gx, gy, scale) {
    ctx.fillStyle = '#8c8f93';
    ctx.beginPath();
    ctx.ellipse(gx, gy, scale * 0.4, scale * 0.3, 0, 0, Math.PI * 2);
    ctx.fill();
}

function fallbackTree(ctx, gx, gy, scale) {
    ctx.fillStyle = '#2f5a2a';
    ctx.beginPath();
    ctx.moveTo(gx, gy - scale * 1.2);
    ctx.lineTo(gx + scale * 0.45, gy + scale * 0.3);
    ctx.lineTo(gx - scale * 0.45, gy + scale * 0.3);
    ctx.closePath();
    ctx.fill();
}

function fallbackCharacter(ctx, gx, gy, scale, isLocal) {
    ctx.fillStyle = isLocal ? '#2f6b3f' : '#f6ecd6';
    ctx.strokeStyle = '#2b2a1f';
    ctx.lineWidth = Math.max(1, scale * 0.03);
    ctx.beginPath();
    ctx.ellipse(gx, gy - scale * 0.5, scale * 0.25, scale * 0.45, 0, 0, Math.PI * 2);
    ctx.fill();
    ctx.stroke();
    ctx.beginPath();
    ctx.arc(gx, gy - scale * 1.25, scale * 0.28, 0, Math.PI * 2);
    ctx.fill();
    ctx.stroke();
}

/**
 * Splits a text into the characters a reader sees (grapheme clusters), so that an emoji built of several code points stays
 * whole.
 * In a browser without Intl.Segmenter, it splits the text into code points instead.
 */
const graphemeSegmenter = typeof Intl !== 'undefined' && Intl.Segmenter ? new Intl.Segmenter(undefined, { granularity: 'grapheme' }) : null;
function graphemes(text) {
    return graphemeSegmenter ? Array.from(graphemeSegmenter.segment(text), s => s.segment) : Array.from(text);
}

function roundRect(ctx, x, y, w, h, r) {
    ctx.beginPath();
    ctx.moveTo(x + r, y);
    ctx.arcTo(x + w, y, x + w, y + h, r);
    ctx.arcTo(x + w, y + h, x, y + h, r);
    ctx.arcTo(x, y + h, x, y, r);
    ctx.arcTo(x, y, x + w, y, r);
    ctx.closePath();
}

/** Returns a stable pseudo-random number in [0, 1) for a tile, so that decoration never changes between frames. */
function hash(x, y) {
    let h = (x * 374761393 + y * 668265263) | 0;
    h = Math.imul(h ^ (h >>> 13), 1274126177);
    h ^= h >>> 16;
    return (h >>> 0) / 4294967296;
}

function clamp(value, min, max) {
    return Math.min(max, Math.max(min, value));
}

/**
 * Returns the view's centre along one axis, keeping a view of half-size `half` inside [0, length].
 * If the view is at least as long as that, the view is centred on it instead.
 */
function clampAxis(centre, half, length) {
    if (half * 2 >= length) return length / 2;
    return clamp(centre, half, length - half);
}

/**
 * Returns how far an eased camera move that began at `startAt` has got at `now`, from 0 to 1.
 * It is a cubic ease-out over PAN_ANIMATION_MS: quick at first, then settling.
 */
function easeOut(startAt, now) {
    const t = clamp((now - startAt) / PAN_ANIMATION_MS, 0, 1);
    return 1 - Math.pow(1 - t, 3);
}

/**
 * Returns where an element's top is laid out, in CSS px from the top of `ancestor`, which must be positioned.
 * It is the sum of the offsets up to the ancestor, which leave out transforms, such as a sheet's slide as it opens.
 */
function offsetTopIn(element, ancestor) {
    let top = 0;
    for (let e = element; e && e !== ancestor; e = e.offsetParent) top += e.offsetTop;
    return top;
}

function round1(value) {
    return Math.round(value * 10) / 10;
}

function round2(value) {
    return Math.round(value * 100) / 100;
}

function compare(a, b) {
    return a < b ? -1 : a > b ? 1 : 0;
}
