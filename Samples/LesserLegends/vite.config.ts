import { fileURLToPath, URL } from 'node:url';

import { defineConfig } from 'vite-plus';
import { boardAssets } from './board/build/vite-plugin.ts';

// Builds the 3D board for the web client, which is Blazor and loads it as a script: board.js, its art and the script that
// preloads the home screen's (board/build/vite-plugin.ts).
// Everything outside the board and the web client's scripts is the Metaplay project, which keeps its own formatting and
// tests.
const notBoard = [
  'Backend/**',
  'GameConfigSource/**',
  'SharedCode/**',
  // All of the web client but its own scripts, which build like the board (vite.scripts.config.ts).
  'WebClient/*',
  '!WebClient/scripts/',
  'WebClientBase/**',
  'WebClient.Tests/**',
  'mobile/**',
  'tools/**',
  'docs/**',
  '*.md',
  '*.yaml',
  '*.toml',
  'global.json',
];

// https://viteplus.dev/config/
export default defineConfig({
  // The board's assets are found next to board.js, wherever the web client is served from.
  base: './',
  plugins: [boardAssets()],
  build: {
    outDir: 'WebClient/wwwroot/board',
    emptyOutDir: true,
    copyPublicDir: false,
    // Pictures and packs stay files of their own, never inlined into the script.
    assetsInlineLimit: 0,
    modulePreload: { polyfill: false },
    minify: true,
    reportCompressedSize: false,
    // board.js is three.js and the board, about 700 kB minified, in one file on purpose.
    chunkSizeWarningLimit: 1000,
    rollupOptions: {
      // One ES module that the web client's bridges import by its fixed name, board/board.js. Everything it loads is
      // named by its content's hash, so a browser can keep it until it changes.
      input: { board: fileURLToPath(new URL('./board/scene.ts', import.meta.url)) },
      preserveEntrySignatures: 'strict',
      output: {
        entryFileNames: '[name].js',
        chunkFileNames: 'assets/[name]-[hash].js',
        assetFileNames: 'assets/[name]-[hash][extname]',
      },
    },
  },
  // The unit tests of the board and of the web client's scripts. Everything else has its own test projects.
  test: {
    include: ['board/**/*.test.ts', 'WebClient/scripts/**/*.test.ts'],
  },
  fmt: {
    // The board's contract is written by a C# test, as the client's JSON (board/protocol.test.ts).
    ignorePatterns: [...notBoard, 'board/protocol-contract.gen.ts'],
    singleQuote: true,
    semi: true,
  },
  lint: {
    ignorePatterns: notBoard,
    options: { typeAware: true, typeCheck: true },
    jsPlugins: [{ name: 'vite-plus', specifier: 'vite-plus/oxlint-plugin' }],
    rules: {
      'vite-plus/prefer-vite-plus-imports': 'error',
      'no-console': ['error', { allow: ['warn', 'error'] }],
      'typescript/no-explicit-any': 'off',
      'no-non-null-assertion': 'off',
    },
  },
  staged: {
    '{board/**/*.{js,ts,html},WebClient/scripts/**/*.ts,vite.config.ts,vite.scripts.config.ts,tsconfig.json,package.json}':
      'vp check --fix',
  },
});
