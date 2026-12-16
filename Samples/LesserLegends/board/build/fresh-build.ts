import { mkdtempSync, readFileSync, readdirSync, rmSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join, relative } from 'node:path';
import { fileURLToPath } from 'node:url';

import { build } from 'vite-plus';

// What the stale-build tests share: a fresh build of a config, to compare with the committed one.
export const root = fileURLToPath(new URL('../..', import.meta.url));

/** Every file under dir, by its path from dir. */
export function files(dir: string): Map<string, Buffer> {
  const out = new Map<string, Buffer>();
  const walk = (d: string) => {
    for (const e of readdirSync(d, { withFileTypes: true }))
      if (e.isDirectory()) walk(join(d, e.name));
      else out.set(relative(dir, join(d, e.name)), readFileSync(join(d, e.name)));
  };
  walk(dir);
  return out;
}

/** Builds with the config (a file in the project root) into a temporary folder, and returns what it wrote. */
export async function freshBuild(config: string): Promise<Map<string, Buffer>> {
  const out = mkdtempSync(join(tmpdir(), 'fresh-build-'));
  try {
    await build({
      root,
      configFile: join(root, config),
      logLevel: 'silent',
      build: { outDir: out, emptyOutDir: true },
    });
    return files(out);
  } finally {
    rmSync(out, { recursive: true, force: true });
  }
}
