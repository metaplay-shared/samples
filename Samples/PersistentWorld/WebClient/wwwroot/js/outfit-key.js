// Reads an "outfit key", the form in which the client tells the scripts what a character wears (OutfitKeys.cs): each slot where a
// garment is worn, as slot=garment, from head to feet, joined with |, such as "head=straw-hat|feet=rain-boots". The slots and the
// garments are the art pack's ids. The empty string is the plain base character.

/**
 * Returns the outfit that an outfit key writes, as the art pack's composeCharacter takes it: each garment's art id by its slot,
 * such as { head: 'straw-hat', feet: 'rain-boots' }.
 */
export function parseOutfitKey(key) {
    const outfit = {};
    if (!key) return outfit;
    for (const pair of key.split('|')) {
        const at = pair.indexOf('=');
        if (at > 0) outfit[pair.slice(0, at)] = pair.slice(at + 1);
    }
    return outfit;
}
