// Draws the picture of the player's character in the wardrobe sheet and on the home screen: the art pack's base character,
// dressed with the pack's own composeCharacter, facing south, and scaled to fit a canvas at the screen's device pixel ratio.
// The art pack is loaded once, on the first preview, and shared by every preview after it.
// If loading fails, the next preview tries again.

import { loadClearingArt, composeCharacter } from '../Assets/Art/Clearing/draw.mjs';
import { parseOutfitKey } from './outfit-key.js';

const ART_URL = 'Assets/Art/Clearing/';

let artLoad = null;

function loadArt() {
    if (!artLoad) {
        artLoad = loadClearingArt(ART_URL).catch(error => {
            artLoad = null; // Try again on the next preview.
            throw error;
        });
    }
    return artLoad;
}

/**
 * Draws the character on the canvas, wearing the garments that outfitKey writes (outfit-key.js; an empty string for none).
 * For tests, the canvas publishes data-art="loaded" and the outfit key it was asked to draw as data-drawn.
 * If the pack didn't load, the canvas publishes data-art="failed" instead, and nothing is drawn.
 * Without a canvas (the sheet closed before the call reached here), nothing is drawn either.
 */
export async function drawPreview(canvas, outfitKey) {
    if (!canvas) return;
    let art;
    try {
        art = await loadArt();
    } catch (error) {
        console.error('[wardrobe-preview] The art pack did not load.', error);
        canvas.dataset.art = 'failed';
        return;
    }
    canvas.dataset.art = 'loaded';

    const outfit = parseOutfitKey(outfitKey);
    let image;
    try {
        image = composeCharacter(art, 'south', outfit);
    } catch (error) {
        // composeCharacter throws for a garment that the pack doesn't have.
        console.warn('[wardrobe-preview] Could not dress the character; drawing the base.', error);
        image = composeCharacter(art, 'south', {});
    }

    const dpr = window.devicePixelRatio || 1;
    const width = Math.max(1, Math.round((canvas.clientWidth || image.width) * dpr));
    const height = Math.max(1, Math.round((canvas.clientHeight || image.height) * dpr));
    if (canvas.width !== width) canvas.width = width;
    if (canvas.height !== height) canvas.height = height;
    const ctx = canvas.getContext('2d');
    ctx.clearRect(0, 0, width, height);
    const scale = Math.min(width / image.width, height / image.height);
    const w = image.width * scale, h = image.height * scale;
    ctx.imageSmoothingEnabled = true;
    ctx.drawImage(image, (width - w) / 2, (height - h) / 2, w, h);
    canvas.dataset.drawn = outfitKey || '';
}
