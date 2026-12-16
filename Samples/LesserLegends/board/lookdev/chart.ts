// Look test for the sea chart (board/chart.ts) with sample states instead of the running game. Labels are drawn by a
// plain DOM overlay from chart.labels(), more simply than the web client's overlay (chart-bridge.js) draws them.
// URL: ?ships=300 (that many ships, with half as many battles), ?still=3 (one fixed pose), ?renderer=lite, ?fps=1, ?onDemand=0 (lite in motion; add ?fps=0 for the display's rate),
// ?inset=left,right,top,bottom (shows the covered panels), ?at=x,z,distance[,pitch] (close-up), ?labels=0, ?plain,
// ?live=0 (no sample events), ?fx=0.4 (effects at that age in a still picture). Keys: N a ship sails in, X a ship sails off, S a ship starts searching, K a kill,
// F a ship in port starts a battle on the Agora, E the newest battle is won with a tier, L it is lost, B the boss
// arrives.
import { createSeaChart } from '../chart.ts';
import { pageRenderConfig } from '../stage.ts';
import type {
  ChartBattle,
  ChartIsland,
  ChartPartyMember,
  ChartShip,
  ChartState,
  SeaChart,
} from '../chart-types.ts';
import type { ChartTier } from '../protocol.ts';

declare global {
  interface Window {
    /** The chart, for scripts that measure it. */
    lookChart: SeaChart;
    /** How long the chart took to make: to its promise, and to its first frame drawn, in ms. */
    lookCreate: { resolvedMs: number; firstFrameMs?: number };
  }
}

const params = new URLSearchParams(location.search);
const ISLANDS: ChartIsland[] = [
  { id: 'agora', name: 'Agora of Lost Urns', level: 1, locked: false },
  { id: 'stair', name: 'The Drowned Stair', level: 1, locked: false },
  { id: 'court', name: 'Court of King Braggas', level: 3, locked: true },
];
const HEROES = ['thessa', 'evadne'];
const NAMES = [
  'Ione',
  'Kallias',
  'Melitta',
  'Dion',
  'Phaedra',
  'Lysandros',
  'Theano',
  'Nikias',
  'Xanthe',
  'Brasidas',
  'Korinna',
  'Agathon',
  'Eudora',
  'Hippon',
  'Myrrhine',
  'Timon',
];
const TIERS: ChartTier[] = ['None', 'Footnote', 'Song', 'Legend'];
// A seeded random sequence, so each sample is the same every time.
let seed = 7;
const rand = () => {
  seed = (seed * 16807) % 2147483647;
  return (seed - 1) / 2147483646;
};
const pick = <T>(list: readonly T[]): T => list[Math.floor(rand() * list.length)]!;
let shipNo = 0,
  battleNo = 0;
const newShip = (over: Partial<ChartShip> = {}): ChartShip => {
  const n = shipNo++;
  return {
    id: `p${String(n).padStart(4, '0')}`,
    name: `${NAMES[n % NAMES.length]}${n >= NAMES.length ? ` ${Math.floor(n / NAMES.length) + 1}` : ''}`,
    hero: pick(HEROES),
    level: 1 + Math.floor(rand() * 9),
    state: 'port',
    battle: null,
    searchLeft: null,
    searchWait: null,
    pennant: rand() < 0.3 ? pick(['Footnote', 'Song', 'Legend'] as const) : null,
    ...over,
  };
};
const member = (ship: ChartShip): ChartPartyMember => ({
  name: ship.name,
  hero: ship.hero,
  sidekick: false,
  ship: ship.id,
});
const sidekick = (hero: string): ChartPartyMember => ({
  name: hero === 'thessa' ? 'Thessa' : 'Evadne',
  hero,
  sidekick: true,
  ship: null,
});
function newBattle(
  island: string,
  party: ChartPartyMember[],
  over: Partial<ChartBattle> = {},
): ChartBattle {
  const b: ChartBattle = {
    id: `b${String(battleNo++).padStart(4, '0')}`,
    island,
    round: 1,
    score: 0,
    kills: 0,
    tier: 'None',
    down: party.map(() => false),
    boss: false,
    ended: false,
    won: false,
    party,
    ...over,
  };
  for (const m of party) {
    const s = ships.find((x) => x.id === m.ship);
    if (s) Object.assign(s, { state: 'battle', battle: b.id, searchLeft: null, searchWait: null });
  }
  return b;
}

let ships: ChartShip[] = [],
  battles: ChartBattle[] = [],
  me: string | null = null;
const count = params.has('ships') ? Number(params.get('ships')) : 0;
if (count) {
  // Many players: a third of the battles have two players, the rest a player and a sidekick.
  for (let i = 0; i < count; i++) ships.push(newShip());
  const nb = Math.floor(count / 2),
    two = Math.floor(nb / 3);
  let k = 0;
  for (let i = 0; i < nb && k < ships.length; i++) {
    const a = ships[k++]!;
    const party =
      i < two && k < ships.length
        ? [member(a), member(ships[k++]!)]
        : [member(a), sidekick(a.hero === 'thessa' ? 'evadne' : 'thessa')];
    const round = 1 + Math.floor(rand() * 9);
    const score = Math.floor(rand() * 260);
    battles.push(
      newBattle(ISLANDS[i % 3]!.id, party, {
        round,
        score,
        kills: Math.floor(score / 12),
        tier: score >= 220 ? 'Legend' : score >= 130 ? 'Song' : score >= 60 ? 'Footnote' : 'None',
        boss: round >= 7,
        down: party.map(() => rand() < 0.1),
      }),
    );
  }
  for (const s of ships.slice(k, k + Math.floor((ships.length - k) / 5)))
    Object.assign(s, { state: 'searching', searchLeft: Math.floor(rand() * 20), searchWait: 20 });
  me = ships[ships.length - 1]!.id;
} else {
  // A quiet afternoon: a dozen ships in port, three waiting for a partner, five battles.
  for (let i = 0; i < 12; i++) ships.push(newShip());
  for (const [i, left] of [
    [12, 16],
    [13, 9],
    [14, 3],
  ] as const)
    ships.push(
      newShip({ state: 'searching', searchLeft: left, searchWait: 20, hero: HEROES[i % 2]! }),
    );
  for (let i = 0; i < 6; i++) ships.push(newShip());
  me = ships[0]!.id;
  const s = (i: number) => ships[15 + i]!;
  battles.push(
    newBattle('agora', [member(s(0)), member(s(1))], {
      round: 3,
      score: 72,
      kills: 5,
      tier: 'Footnote',
    }),
  );
  battles.push(
    newBattle('agora', [member(s(2)), sidekick('evadne')], { round: 1, score: 10, kills: 1 }),
  );
  battles.push(
    newBattle('stair', [member(s(3)), sidekick('thessa')], {
      round: 9,
      score: 182,
      kills: 14,
      tier: 'Song',
      ended: true,
      won: true,
    }),
  );
  battles.push(
    newBattle('court', [member(s(4)), member(s(5))], {
      round: 7,
      score: 140,
      kills: 11,
      tier: 'Song',
      boss: true,
      down: [false, true],
    }),
  );
  battles.push(
    newBattle(
      'court',
      [{ name: 'Gone', hero: 'thessa', sidekick: false, ship: null }, sidekick('evadne')],
      { round: 4, score: 90, kills: 7, tier: 'Footnote' },
    ),
  );
}

let state: ChartState;
const bump = () =>
  (state = {
    me,
    islands: ISLANDS,
    ships: ships.map((s) => ({ ...s })),
    battles: battles.map((b) => ({ ...b, down: [...b.down], party: [...b.party] })),
  });
bump();

const insetArg = params.get('inset')?.split(',').map(Number);
const inset = insetArg
  ? { left: insetArg[0], right: insetArg[1], top: insetArg[2], bottom: insetArg[3] }
  : undefined;
if (inset)
  for (const [side, size] of Object.entries(inset)) {
    if (!size) continue;
    const d = Object.assign(document.createElement('div'), { className: 'panel' });
    Object.assign(
      d.style,
      side === 'left' || side === 'right'
        ? { [side]: 0, top: 0, bottom: 0, width: `${size}px` }
        : { [side]: 0, left: 0, right: 0, height: `${size}px` },
    );
    document.body.append(d);
  }

const plate = document.getElementById('plate')!;
plate.hidden = params.has('plain');
// The features `?renderer=` picks, as the web client's chart takes them (chart-bridge.js), with its still moment when
// it draws on demand. ?still, ?fps and ?onDemand override.
const features = pageRenderConfig().chart;
const onDemand = params.has('onDemand') ? params.get('onDemand') !== '0' : features.onDemand;
// The one-off cost of making the chart: from the call to its promise, and to its first frame drawn.
const created = performance.now();
const chart = await createSeaChart({
  ...features,
  getState: () => state,
  onPick: (kind, id) => console.warn('pick', kind, id),
  // As the web client picks: islands only (chart-bridge.js).
  pickable: ['island'],
  onHover: (kind, id) => (plate.dataset.hover = kind ? `${kind} ${id}` : ''),
  onDemand,
  still: params.has('still') ? Number(params.get('still') || 3) : onDemand ? 3 : undefined,
  fps: params.has('fps') ? Number(params.get('fps')) : features.fps,
  at: params.has('at')
    ? (params.get('at')!.split(',').map(Number) as [number, number, number, number?])
    : undefined,
  fxAge: params.has('fx') ? Number(params.get('fx') || 0.4) : undefined,
  gpuTimer: true,
  // Measurements are of the full render scale.
  adaptive: false,
});
chart.show(document.getElementById('scene')!, inset);
window.lookCreate = { resolvedMs: performance.now() - created };
(function firstFrame() {
  if (chart.stats.frames > 0) window.lookCreate.firstFrameMs = performance.now() - created;
  else requestAnimationFrame(firstFrame);
})();
// ?fx=age: every battle takes down an enemy and the first one ends, so a still picture shows the effects at that age.
if (params.has('fx')) {
  for (const b of battles) b.kills += 1;
  const b = battles.find((x) => !x.ended);
  if (b) Object.assign(b, { ended: true, won: true, tier: 'Legend' });
  bump();
}
window.lookChart = chart;

// The DOM overlay: ship names and battle banners at the chart's label anchors.
const layer = document.getElementById('labels')!;
const shown = new Map<string, HTMLDivElement>();
function drawLabels() {
  requestAnimationFrame(drawLabels);
  if (params.get('labels') === '0') return;
  const ship = new Map(state.ships.map((s) => [s.id, s]));
  const battle = new Map(state.battles.map((b) => [b.id, b]));
  const keep = new Set<string>();
  // With hundreds of ships only the player's own name is shown, as an overlay would thin them out.
  const crowd = state.ships.length > 40;
  for (const l of chart.labels()) {
    if (!l.visible || (crowd && l.kind === 'ship' && l.id !== state.me)) continue;
    const key = `${l.kind}:${l.id}`;
    keep.add(key);
    let el = shown.get(key);
    if (!el) {
      el = Object.assign(document.createElement('div'), { className: `lbl ${l.kind}` });
      layer.append(el);
      shown.set(key, el);
    }
    if (l.kind === 'ship') {
      el.textContent = ship.get(l.id)?.name ?? l.id;
      el.classList.toggle('me', l.id === state.me);
    } else if (l.kind === 'battle') {
      const b = battle.get(l.id);
      // One symbol and no words, as the client's badge (chart-bridge.js, SYMBOLS), here as a plain character.
      el.textContent = !b ? '?' : !b.ended ? (b.boss ? '♛' : '⚔') : b.won ? '★' : '⚑';
    }
    el.style.left = `${l.x}px`;
    el.style.top = `${l.y}px`;
  }
  for (const [key, el] of shown)
    if (!keep.has(key)) {
      el.remove();
      shown.delete(key);
    }
}
drawLabels();

// Sample events, so the chart's motion can be reviewed: ships come and go, wait for partners and sail to battles.
const act = {
  n: () => ships.push(newShip()),
  x: () => {
    const s = ships.find((x) => x.state === 'port' && x.id !== me);
    if (s) ships = ships.filter((x) => x !== s);
  },
  s: () => {
    const s = ships.find((x) => x.state === 'port' && x.id !== me);
    if (s) Object.assign(s, { state: 'searching', searchLeft: 20, searchWait: 20 });
  },
  k: () => {
    const b: ChartBattle | undefined = pick(battles.filter((x) => !x.ended) ?? []);
    if (b)
      Object.assign(b, {
        kills: b.kills + 1,
        score: b.score + 14,
        round: Math.min(9, b.round + (rand() < 0.4 ? 1 : 0)),
      });
  },
  f: () => {
    const s = ships.find((x) => x.state === 'port' && x.id !== me);
    if (s)
      battles.push(
        newBattle('agora', [member(s), sidekick(s.hero === 'thessa' ? 'evadne' : 'thessa')]),
      );
  },
  // The newest running battle ends, or with `oldest` the oldest, won with the tier given or a random one, or lost.
  e: (
    tier: ChartTier = TIERS[1 + Math.floor(rand() * 3)]!,
    { oldest = false, won = true } = {},
  ) => {
    const b = oldest ? battles.find((x) => !x.ended) : battles.findLast((x) => !x.ended);
    if (!b) return;
    Object.assign(b, { ended: true, won, tier });
    setTimeout(() => {
      battles = battles.filter((x) => x !== b);
      for (const s of ships)
        if (s.battle === b.id) Object.assign(s, { state: 'port', battle: null });
      bump();
    }, 5000);
  },
  l: () => act.e('None', { won: false }),
  b: () => {
    const b = battles.find((x) => !x.ended && !x.boss);
    if (b) b.boss = true;
  },
};
const actions: Partial<Record<string, () => void>> = act;
addEventListener('keydown', (e) => {
  const f = actions[e.key.toLowerCase()];
  if (f) {
    f();
    bump();
  }
});
if (params.get('live') !== '0' && !params.has('still')) {
  // Every second the countdowns run; a ship whose wait runs out sails to a battle with a sidekick.
  setInterval(() => {
    for (const s of ships)
      if (s.state === 'searching' && (s.searchLeft = (s.searchLeft ?? 0) - 1) <= 0)
        battles.push(
          newBattle(pick(ISLANDS).id, [
            member(s),
            sidekick(s.hero === 'thessa' ? 'evadne' : 'thessa'),
          ]),
        );
    bump();
  }, 1000);
  let tick = 0;
  setInterval(() => {
    const steps = ['k', 'n', 's', 'k', 'x', 'e', 'b', 'k'] as const;
    // The sample events end the oldest battle, so the battles the page starts with end too.
    const step = steps[tick++ % steps.length]!;
    if (step === 'e') act.e(undefined, { oldest: true });
    else act[step]();
    bump();
  }, 2200);
}

let last = 0;
setInterval(() => {
  const st = chart.stats;
  plate.innerHTML = `LESSER LEGENDS · SEA CHART LOOK TEST<br>${state.ships.length} ships · ${state.battles.length} battles · ${plate.dataset.hover ?? ''}<br>
    ${st.frames - last} fps · ${st.calls} draw calls · ${Math.round(st.triangles / 1000)}k triangles · ${st.ms.toFixed(2)} ms script per frame<br>
    <kbd>N</kbd> sail in <kbd>X</kbd> sail off <kbd>S</kbd> search <kbd>K</kbd> kill <kbd>F</kbd> fight <kbd>E</kbd> win <kbd>L</kbd> lose <kbd>B</kbd> boss`;
  last = st.frames;
}, 1000);
