import { readdirSync } from 'node:fs';
import { fileURLToPath, URL } from 'node:url';

import { defineConfig } from 'vite-plus';

// Builds the web client's own scripts, WebClient/scripts/*.ts, each to the file of the same name in WebClient/wwwroot/
// that index.html, the Razor components and the store app load (`vp run build:scripts`). Each stays one ES module of its
// own: what it imports from the others and from the board (./board/board.js) is left as an import of the served file,
// so no script takes in another's code, and the build makes no shared chunk for the page to download.
const scriptsDir = fileURLToPath(new URL('./WebClient/scripts/', import.meta.url));

/** The scripts the build writes, by name: every module in WebClient/scripts but the tests and the type declarations. */
export const scriptNames = readdirSync(scriptsDir)
  .filter((f) => f.endsWith('.ts') && !f.endsWith('.test.ts') && !f.endsWith('.d.ts'))
  .map((f) => f.slice(0, -'.ts'.length));

/** What a script may import: another script or the board's bundle, each by its served name, next to it. */
const served = new Set([...scriptNames.map((name) => `./${name}.js`), './board/board.js']);

export default defineConfig({
  build: {
    outDir: 'WebClient/wwwroot',
    // The scripts share their folder with the rest of the web client's files.
    emptyOutDir: false,
    copyPublicDir: false,
    // The page loads the scripts as they are, with no preload links or polyfill.
    modulePreload: false,
    reportCompressedSize: false,
    rollupOptions: {
      input: Object.fromEntries(scriptNames.map((name) => [name, `${scriptsDir}${name}.ts`])),
      // A relative import stays an import of the served file. Any other path fails the build: the page has no such file.
      external: (id, importer) => {
        if (!id.startsWith('.')) return false;
        if (!served.has(id))
          throw new Error(`${importer} imports ${id}, which the page does not serve`);
        return true;
      },
      preserveEntrySignatures: 'strict',
      output: { entryFileNames: '[name].js' },
    },
  },
});
