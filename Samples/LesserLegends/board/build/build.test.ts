import { readFileSync } from 'node:fs';
import { join } from 'node:path';

import { expect, test } from 'vite-plus/test';

import { ISLANDS } from '../chart-ground.ts';
import { files, freshBuild, root } from './fresh-build.ts';

// The web client serves the board from its committed build in WebClient/wwwroot/board: the script, the packs baked from
// the models and from the Sea Chart's generator, the pictures and the preload script. Each is a file the build writes
// from the sources, so this builds them afresh and compares, file by file. A failure means the sources changed without
// `vp run build:board`, or the build is not reproducible.
const committed = join(root, 'WebClient/wwwroot/board');

// The build bakes the Sea Chart's ground for the islands it knows (ISLANDS). An island of the committed game config that
// it does not know would have every player's browser build the ground instead.
test('the chart knows every island of the game config', () => {
  const ids = readFileSync(join(root, 'GameConfigSource/Islands.csv'), 'utf8')
    .split(/\r?\n/)
    .slice(1)
    .map((row) => row.split(',')[0] ?? '')
    .filter((id) => id);
  expect(ids.length).toBeGreaterThan(0);
  expect(ids.filter((id) => !(id in ISLANDS))).toEqual([]);
});

test('the committed board build is what the sources build', { timeout: 120_000 }, async () => {
  const fresh = await freshBuild('vite.config.ts');
  const kept = files(committed);
  expect([...kept.keys()].sort(), 'run `vp run build:board`').toEqual([...fresh.keys()].sort());
  for (const [name, bytes] of fresh)
    expect(kept.get(name)?.equals(bytes), `${name}: run \`vp run build:board\``).toBe(true);
});
