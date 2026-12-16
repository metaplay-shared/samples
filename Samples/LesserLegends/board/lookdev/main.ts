// Look test for the 3D board (board/scene.ts) with a fixed sample state instead of the running game:
// Evadne is on turn, the hexes she can reach are marked, and a guard is an attack target.
// Keys: I ink outlines, T halftone light, F sample attack, M sample move, G sample wave, P sample ping. URL:
// ?ink=0&tone=0&hover=q,r&at=x,z,distance[,pitch]&still=3&speed=0.2&plain&heal&signals (the partner's pointer, and a ping)
import { createBoard } from '../scene.ts';
import { hexDist, key, neighborsOf, parseKey } from '../hex.ts';
import type { Board } from '../scene.ts';
import type {
  BoardState,
  Figure,
  FigureSide,
  Fx,
  Hex,
  Highlight,
  TerrainCell,
  TerrainType,
} from '../types.ts';

declare global {
  interface Window {
    /** The board, for scripts that drive or measure it. */
    lookBoard: Board;
  }
}

// The sample island, in the game's map format: '.' paving, '#' ruin, 'T' olive trees, '~' shallow water,
// '1' and '2' the hero starts, 'g' and 'a' where a guard and a slinger stand.
const MAPROWS = [
  '               ',
  '   ..##...T.   ',
  '  1......T..a  ',
  ' ...~~.......  ',
  '  .......##.g  ',
  ' .##....#....  ',
  ' .#.......~~.. ',
  '  2....T.....  ',
  '  ...##....a.  ',
  '   ..g.....T   ',
  '               ',
];
const TYPES: Partial<Record<string, TerrainType>> = { '#': 'Rock', T: 'Tree', '~': 'Water' };
const terrain: TerrainCell[] = [];
const starts: (Hex & { ch: string })[] = [];
MAPROWS.forEach((row, r) =>
  Array.from(row).forEach((ch, column) => {
    if (ch === ' ') return;
    const q = column - Math.floor(r / 2);
    const spawn = /[12ga]/.test(ch);
    terrain.push({ q, r, type: TYPES[ch] ?? 'Floor', spawn });
    if (spawn) starts.push({ q, r, ch });
  }),
);
const typeAt = new Map(terrain.map((c) => [key(c.q, c.r), c.type]));

const params = new URLSearchParams(location.search);
const options = {
  ink: params.get('ink') !== '0',
  tone: params.get('tone') !== '0',
};

const ART: Partial<Record<string, [FigureSide, string, number]>> = {
  1: ['hero', 'thessa', 10],
  2: ['hero', 'evadne', 8],
  g: ['enemy', 'guard', 6],
  a: ['enemy', 'slinger', 5],
};
const figs = starts.map(({ q, r, ch }, id): Figure => {
  const [side, art, maxHp] = ART[ch]!;
  return { id, side, art, q, r, hp: maxHp, maxHp, alive: true, aura: art === 'evadne' };
});
const evadne = figs.find((f) => f.art === 'evadne')!;
const target = figs
  .filter((f) => f.art === 'guard')
  .sort((a, b) => hexDist(a, evadne) - hexDist(b, evadne))[0]!;
target.hp = 3;

// Hexes Evadne can reach with Move 3: water costs two.
const reached = new Set([key(evadne.q, evadne.r)]);
let frontier: Hex[] = [evadne];
for (let step = 0; step < 3; step++) {
  const next: Hex[] = [];
  for (const c of frontier)
    for (const n of neighborsOf(c.q, c.r)) {
      const type = typeAt.get(key(n.q, n.r));
      if (
        !type ||
        type === 'Rock' ||
        type === 'Tree' ||
        reached.has(key(n.q, n.r)) ||
        figs.some((f) => f.q === n.q && f.r === n.r)
      )
        continue;
      if (type === 'Water' && step === 2) continue;
      reached.add(key(n.q, n.r));
      next.push(n);
    }
  frontier = next;
}
const state: BoardState & { fx: Fx[] } = {
  figs,
  controlledId: evadne.id,
  highlights: [
    ...[...reached]
      .filter((k) => k !== key(evadne.q, evadne.r))
      .map((k): Highlight => ({ ...parseKey(k), kind: 'move' })),
    { q: target.q, r: target.r, kind: 'attack' },
    ...(params.has('heal')
      ? figs
          .filter((f) => f.art === 'thessa')
          .map((f): Highlight => ({ q: f.q, r: f.r, kind: 'heal' }))
      : []),
  ],
  fx: [],
};

const board = await createBoard(document.getElementById('scene')!, {
  terrain,
  getState: () => state,
  ink: options.ink,
  tone: options.tone,
  at: params.has('at')
    ? (params.get('at')!.split(',').map(Number) as [number, number, number, number?])
    : undefined,
  still: params.has('still') ? Number(params.get('still') || 3) : undefined,
  speed: params.has('speed') ? Number(params.get('speed')) : undefined,
  adaptive: !params.has('still') && !params.has('plain'),
  bloom: params.get('bloom') !== '0',
  msaa: params.has('msaa') ? Number(params.get('msaa')) : undefined,
});
if (params.has('hover')) {
  const hex = parseKey(params.get('hover')!);
  board.hover(hex.q, hex.r);
}

const plate = document.getElementById('plate')!;
plate.hidden = params.has('plain');
let perf = '';
function label() {
  const on = (v: boolean) => (v ? '<b>ON</b>' : 'off');
  plate.innerHTML = `LESSER LEGENDS · 3D LOOK TEST<br><kbd>I</kbd> ink outline ${on(options.ink)} &nbsp; <kbd>T</kbd> halftone light ${on(options.tone)} &nbsp; <kbd>F</kbd> sample attack &nbsp; <kbd>M</kbd> sample move &nbsp; <kbd>G</kbd> sample wave &nbsp; <kbd>P</kbd> sample ping<br>${perf}`;
}
label();
addEventListener('keydown', (e) => {
  const k = e.key.toLowerCase();
  if (k === 'i') options.ink = !options.ink;
  else if (k === 't') options.tone = !options.tone;
  else return;
  board.setOptions(options);
  label();
});
let last = 0;
setInterval(() => {
  perf = `${board.stats.frames - last} fps · ${board.stats.calls} draw calls · ${Math.round(board.stats.triangles / 1000)}k triangles · render scale ${Math.round(board.stats.scale * 100)}%`;
  last = board.stats.frames;
  label();
}, 1000);
// F plays a sample ranged attack from Evadne on the target, with the same state changes the web client makes.
let fxId = 0;
function attack() {
  const from = { q: evadne.q, r: evadne.r },
    to = { q: target.q, r: target.r };
  // Lean toward the target: 0.14 hexes for a ranged attack.
  const dq = to.q - from.q,
    dr = to.r - from.r,
    length = Math.sqrt(dq * dq + dq * dr + dr * dr);
  evadne.lunge = { q: (dq / length) * 0.14, r: (dr / length) * 0.14 };
  state.fx.push({ id: ++fxId, type: 'proj', from, to });
  setTimeout(() => {
    evadne.lunge = null;
    target.hp = Math.max(0, target.hp - 1);
    target.hitFlash = true;
    state.shakeTick = fxId;
    state.fx.push(
      { id: ++fxId, type: 'slash', at: to },
      {
        id: ++fxId,
        type: 'float',
        at: { q: to.q + 0.1, r: to.r - 0.2 },
        txt: '-1',
        cls: 'dmg',
      },
    );
    setTimeout(() => (target.hitFlash = false), 160);
    if (!target.hp) target.alive = false;
  }, 230);
}
addEventListener('keydown', (e) => e.key.toLowerCase() === 'f' && attack());
// M hops Evadne to the reachable hex on her left and back, to review the hop, the flip and the landing.
const home = { q: evadne.q, r: evadne.r };
addEventListener('keydown', (e) => {
  if (e.key.toLowerCase() !== 'm') return;
  const away = evadne.q === home.q && evadne.r === home.r;
  const to = away
    ? neighborsOf(home.q, home.r)
        .filter((n) => reached.has(key(n.q, n.r)))
        .sort((a, b) => a.q + a.r / 2 - (b.q + b.r / 2))[0]
    : home;
  if (to) Object.assign(evadne, { q: to.q, r: to.r });
});
window.lookBoard = board;
// P pings the target as the partner, Thessa, would: the web client sends the same effect for a ping from either player.
// ?signals also rests the partner's pointer on the hex beside the target, pings the target, and pings an empty hex in
// Evadne's color, as the player's own ping. The board shows the mark and the pin; the word's speech balloon is the
// web client's (WebClient/scripts/speech.ts), so it does not show here.
function ping(at: Hex = target, txt = 'Attack!', who = 'thessa') {
  const fig = figs.find((f) => f.art === who)?.id ?? 0;
  state.fx.push({ id: ++fxId, type: 'ping', at: { q: at.q, r: at.r }, txt, who, fig });
}
addEventListener('keydown', (e) => e.key.toLowerCase() === 'p' && ping());
if (params.has('signals')) {
  const floor = (n: Hex) =>
    typeAt.get(key(n.q, n.r)) === 'Floor' && !figs.some((f) => f.q === n.q && f.r === n.r);
  const beside = neighborsOf(target.q, target.r).find(floor);
  if (beside) state.pointer = { ...beside, who: 'thessa' };
  ping();
  const empty = [...reached]
    .map(parseKey)
    .find((n) => floor(n) && hexDist(n, evadne) === 2 && hexDist(n, target) > 2);
  if (empty) ping(empty, 'Here!', 'evadne');
}
// G takes the enemies off the board and drops them back in one by one, as a wave arrives in the web client. Not D: the
// board pans the camera with it.
let nextId = figs.length;
addEventListener('keydown', (e) => {
  if (e.key.toLowerCase() !== 'g') return;
  const enemies = figs.filter((f) => f.side === 'enemy');
  for (const f of enemies) figs.splice(figs.indexOf(f), 1);
  enemies.forEach((f, i) =>
    setTimeout(
      () => {
        // A new id makes a new piece, as a spawned enemy is.
        Object.assign(f, { id: nextId++, drop: true, alive: true, hp: f.maxHp, hitFlash: false });
        figs.push(f);
        // The web client's spawn beat (BattlePresenter), shorter than DROP_S, so the falls overlap. ?speed slows the
        // falls, so it slows the beat with them.
      },
      (i * 320) / (Number(params.get('speed')) || 1),
    ),
  );
});
