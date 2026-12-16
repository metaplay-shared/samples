import { readFileSync, readdirSync } from 'node:fs';
import { join } from 'node:path';

import { expect, test } from 'vite-plus/test';

import { freshBuild, root } from '../../board/build/fresh-build.ts';
import { scriptNames } from '../../vite.scripts.config.ts';

// The web client serves its scripts from their committed build in WebClient/wwwroot, one file per script in
// WebClient/scripts. This builds them afresh and compares, file by file. A failure means the sources changed without
// `vp run build:scripts`, or the build is not reproducible.
const committed = join(root, 'WebClient/wwwroot');

test('the committed scripts are what the sources build', { timeout: 60_000 }, async () => {
  const fresh = await freshBuild('vite.scripts.config.ts');
  // One file per script and nothing else: no chunk shared between them for the page to download. The scripts are the
  // only .js files next to index.html, so one there with no source is a script removed without its build.
  const names = scriptNames.map((name) => `${name}.js`).sort();
  expect([...fresh.keys()].sort()).toEqual(names);
  expect(
    readdirSync(committed)
      .filter((f) => f.endsWith('.js'))
      .sort(),
    'a built script whose source is gone: delete it from WebClient/wwwroot',
  ).toEqual(names);
  for (const [name, bytes] of fresh)
    expect(
      readFileSync(join(committed, name)).equals(bytes),
      `${name}: run \`vp run build:scripts\``,
    ).toBe(true);
});
