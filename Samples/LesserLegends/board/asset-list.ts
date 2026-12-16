// What the board's views load, grouped by when they are needed, so that each view downloads only its own art. The
// build packs each group's models into one file (board/build/packs.ts).
export const MODEL_PACKS: Record<string, readonly string[]> = {
  // The Sea Chart on the home screen.
  'chart-models': [
    'skiff',
    'flagship',
    'oliveS',
    'ruinAS',
    'ruinBS',
    'urnS',
    'tuftS',
    'searockS',
    'villaA',
    'villaB',
    'villaC',
    'villaD',
    'villaE',
    'villaF',
    'windmill',
    'cypress',
    'chapel',
    'lighthouse',
    'well',
    'throne',
  ],
  // The battle board.
  'board-models': [
    'tileA',
    'tileB',
    'ruinA',
    'ruinB',
    'urn',
    'olive',
    'tuft',
    'boat',
    'searock',
    'cloudA',
    'cloudB',
  ],
};
// The Sea Chart's ground, baked from chart-ground.ts.
export const GROUND_PACK = 'chart-ground';
// The standee pictures (board/standees/) that the home screen shows: the heroes, on the chart's ships and in the hero
// showcases, and the guard on King Braggas's flagships, which only the chart shows. The rest are for battles.
export const HERO_ART: readonly string[] = ['thessa', 'evadne'];
export const HOME_ART = [...HERO_ART, 'guard'];
