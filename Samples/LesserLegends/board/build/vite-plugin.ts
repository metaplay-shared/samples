// The Vite plugin that gives the board its packs (packs.ts) and the web client its preload script.
//
// The board imports the packs' URLs from 'virtual:board-packs'. In the build each pack is written next to board.js as
// assets/<name>-<hash>.bin, and preload.js beside it. On the look test's dev server they are built on first request
// and again after a change to any of their sources.
import { type Plugin, type Rolldown, type ViteDevServer, normalizePath } from 'vite-plus';
import { GROUND_PACK, HERO_ART, HOME_ART } from '../asset-list.ts';
import { PACKS, buildPack } from './packs.ts';

const ID = 'virtual:board-packs';
const RESOLVED = `\0${ID}`;
const DEV_PATH = '/@board-packs/';

/**
 * The preload script: a classic script that index.html runs as soon as it is parsed, so the home screen's art and the
 * board's script download while .NET starts. It adds links rather than fetching, so the browser hands each file to the
 * request the board makes for it later. ?chart=off leaves out what only the Sea Chart uses.
 */
function preloadScript(script: string, chart: string[], home: string[]): string {
  const list = (files: string[]) => JSON.stringify(files);
  return `// Written by board/build/vite-plugin.ts. Starts the download of the home screen's 3D views while .NET starts.
(() => {
  const base = document.currentScript.src;
  const add = (rel, file) => {
    const link = Object.assign(document.createElement('link'), { rel, href: new URL(file, base).href });
    if (rel === 'preload') Object.assign(link, { as: 'fetch', crossOrigin: 'anonymous' });
    link.setAttribute('fetchpriority', 'low');
    document.head.append(link);
  };
  add('modulepreload', ${JSON.stringify(script)});
  for (const file of ${list(home)}) add('preload', file);
  if (new URLSearchParams(location.search).get('chart') !== 'off')
    for (const file of ${list(chart)}) add('preload', file);
})();
`;
}

/** The board's packs and the web client's preload script, for vite.config.ts. */
export function boardAssets(): Plugin {
  let server: ViteDevServer | null = null;
  // The dev server's packs, by name, until a source changes. It builds each with the sources as they are now, not as
  // they were when it started.
  const built = new Map<string, Promise<Uint8Array>>();
  // The build's reference to each pack's file, by name.
  const refs = new Map<string, string>();
  return {
    name: 'board-assets',
    resolveId: (id) => (id === ID ? RESOLVED : null),
    async load(id) {
      if (id !== RESOLVED) return null;
      if (server)
        return `export default ${JSON.stringify(Object.fromEntries(PACKS.map((n) => [n, `${DEV_PATH}${n}.bin`])))};`;
      const urls = PACKS.map((n) => {
        const ref = this.emitFile({ type: 'asset', name: `${n}.bin`, source: buildPack(n) });
        refs.set(n, ref);
        return `${JSON.stringify(n)}: import.meta.ROLLUP_FILE_URL_${ref}`;
      });
      return `export default { ${urls.join(', ')} };`;
    },
    generateBundle(_, bundle) {
      const entry = Object.values(bundle).find(
        (f): f is Rolldown.OutputChunk => f.type === 'chunk' && f.isEntry,
      );
      const picture = (art: string) => {
        const file = Object.values(bundle).find(
          (f) => f.type === 'asset' && f.originalFileNames?.includes(`board/standees/${art}.webp`),
        );
        if (!file) throw new Error(`The home screen’s picture ${art} is not in the build`);
        return file.fileName;
      };
      const chart = [
        ...HOME_ART.filter((a) => !HERO_ART.includes(a)).map(picture),
        ...['chart-models', GROUND_PACK].map((n) => this.getFileName(refs.get(n)!)),
      ];
      this.emitFile({
        type: 'asset',
        fileName: 'preload.js',
        source: preloadScript(entry!.fileName, chart, HERO_ART.map(picture)),
      });
    },
    configureServer(s) {
      server = s;
      // Any file under board/ that changes, appears or goes may change a pack: build them again when next asked for. A
      // model is not a module, so the page is reloaded for it here. The watcher gives native paths, which on Windows
      // have backslashes.
      s.watcher.on('all', (_, path) => {
        const file = normalizePath(path);
        if (!file.includes('/board/') || file.includes('/board/lookdev/')) return;
        built.clear();
        if (file.endsWith('.bin')) s.ws.send({ type: 'full-reload' });
      });
      s.middlewares.use(DEV_PATH, async (req, res, next) => {
        const name = req.url?.slice(1).replace(/\.bin$/, '');
        if (!name || !PACKS.includes(name)) return next();
        try {
          if (!built.has(name))
            built.set(
              name,
              s.ssrLoadModule('/board/build/packs.ts').then((m): Uint8Array => m.buildPack(name)),
            );
          const pack = await built.get(name);
          res.setHeader('Content-Type', 'application/octet-stream');
          res.setHeader('Cache-Control', 'no-cache');
          res.end(pack);
        } catch (e) {
          built.delete(name);
          next(e);
        }
      });
    },
  };
}
