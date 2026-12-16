// Modules the board's Vite plugin makes (build/vite-plugin.ts).
declare module 'virtual:board-packs' {
  /** Each pack's URL, by its name. */
  const urls: Record<string, string>;
  export default urls;
}
