# /// script
# requires-python = ">=3.11"
# dependencies = ["playwright"]
# ///
"""Record the game as takes of 60 fps frames for tools/video/assemble.py: uv run tools/video/capture.py

tools/video/README.md describes the takes, how they are recorded, and the options."""
import argparse
import asyncio
import base64
import json
import math
import os
import shutil
import subprocess
import sys
import time
import urllib.request
from pathlib import Path

from playwright.async_api import async_playwright

ROOT = Path(__file__).resolve().parent.parent.parent
sys.path.insert(0, str(ROOT))
import run_e2e  # noqa: E402
import serve  # noqa: E402

FPS = 60
# The pointer's pace: every glide and hold in the scenes lasts this many times its stated seconds.
PACE = 1.5
DT = 1000 / FPS
W, H = 1920, 1080
# Device pixels per CSS pixel. Frames are this many times 1920×1080, so assemble.py can zoom in on a part of the
# screen and still have a pixel for every pixel of the video.
SCALE = 1.5

# The server options the take needs: the pages' clocks fall many minutes behind the server's, a turn has no deadline to
# miss meanwhile, the battle plays the same every take, and a search waits for a partner far longer than the capture
# takes between the two players' presses, so the sidekick never takes the partner's seat.
SERVER_ENV = {
    'Metaplay_Player__ClientTimeMaxBehind': '02:00:00',
    'Metaplay_Battle__TurnDuration': '00:00:00',
    'Metaplay_Battle__FixedSeed': '1',
    'Metaplay_Matchmaking__FillWait': '00:05:00',
}

# How the bots that fill the Sea Chart play (Backend/BotClient/BotPlayOptions.cs). The pages run about five times
# slower than the wall clock while the bots run on it, so the bots take four times a person's time over a decision and
# stay in port for up to eight minutes, so that the chart changes at a calm pace in the video and some ships lie in
# port. None of them enters the co-op queue, where the queue would pair it with the take's players. Each asks for an
# island of its own: under Battle:FixedSeed a battle that asks for none is always on the same island. They take names
# as people might, where the SDK's bot names start with a robot.
BOT_PLAY = ['--BotPlay:QueueShare=0', '--BotPlay:PickIsland=true', '--BotPlay:PlainNames=true', '--BotPlay:MinThink=00:00:24', '--BotPlay:MaxThink=00:00:56',
            '--BotPlay:MinPortIdle=00:00:00', '--BotPlay:MaxPortIdle=00:08:00']

# Headless Chromium draws nothing for the pointer: this draws one where the mouse events say it is, with a ring
# for a press.
CURSOR_JS = r"""
(() => {
  const make = () => {
    if (document.getElementById('__cur')) return;
    const st = document.createElement('style');
    st.textContent = `#__cur{position:fixed;left:0;top:0;z-index:2147483647;pointer-events:none;width:34px;height:34px;
      transform:translate(-100px,-100px);filter:drop-shadow(0 3px 4px rgba(0,0,0,.45))}
      .__rip{position:fixed;z-index:2147483646;pointer-events:none;width:56px;height:56px;margin:-28px 0 0 -28px;border-radius:50%;
      border:3px solid rgba(255,236,170,.95);animation:__rip .45s ease-out forwards}
      @keyframes __rip{from{transform:scale(.2);opacity:1}to{transform:scale(1.25);opacity:0}}`;
    document.head.appendChild(st);
    const c = document.createElement('div');
    c.id = '__cur';
    c.innerHTML = '<svg viewBox="0 0 24 24" width="34" height="34"><path d="M3 2 L3 19 L7.6 14.8 L10.6 21.4 L13.4 20.2 L10.5 13.7 L16.8 13.7 Z" fill="#fff" stroke="#16182a" stroke-width="1.6" stroke-linejoin="round"/></svg>';
    document.documentElement.appendChild(c);
    const at = e => { c.style.transform = `translate(${e.clientX - 4}px, ${e.clientY - 2}px)`; };
    addEventListener('mousemove', at, true);
    addEventListener('mousedown', e => {
      at(e);
      c.style.scale = '0.86';
      const r = document.createElement('div');
      r.className = '__rip'; r.style.left = e.clientX + 'px'; r.style.top = e.clientY + 'px';
      document.documentElement.appendChild(r);
      r.addEventListener('animationend', () => r.remove());
    }, true);
    addEventListener('mouseup', () => { c.style.scale = ''; }, true);
  };
  if (document.readyState === 'loading') addEventListener('DOMContentLoaded', make); else make();
})();
"""

# The client's test state, as the browser tests read it (WebClient/Testing/TestState.cs).
TEST_STATE = "(async () => { try { return await DotNet.invokeMethodAsync('WebClient','GetTestState'); } catch (e) { return null; } })()"
PLAYABLE = '[data-testid=hand] .ll-card--playable'


class Clock:
    """The clock the take's pages share. Every frame advances each page's clock by 1/60 s and draws it, so the pages'
    frame numbers stay the same moment: frame N of one take is shown beside frame N of the other."""

    def __init__(self):
        self.pages = []
        self.n = 0              # frames saved
        self.steps = 0          # frames stepped on the pages' clocks
        self.recording = False
        self.base = 0.0
        self.marks = []

    async def pump(self, seconds):
        """Frames at the wall clock's pace, before the pages' clocks are taken over: the pages load as they would."""
        end = time.monotonic() + seconds
        while time.monotonic() < end:
            await asyncio.gather(*(p.s.send('HeadlessExperimental.beginFrame', {'interval': DT}) for p in self.pages))
            await asyncio.sleep(DT / 1000)

    async def take(self):
        """Stop the pages' clocks. From here they move only by frame()."""
        await asyncio.gather(*(p.s.send('Emulation.setVirtualTimePolicy', {'policy': 'pause'}) for p in self.pages))
        # The frame times are on the browser's monotonic clock, the one time.monotonic() reads on Linux, so the pages'
        # animation frames and their performance.now() agree.
        self.base = time.monotonic() * 1000

    async def frame(self):
        """Advance every page's clock by 1/60 s, draw one frame of each and, while recording, save them."""
        self.steps += 1
        await asyncio.gather(*(p.step(self.base + self.steps * DT, self.n if self.recording else None) for p in self.pages))
        if self.recording:
            self.n += 1
        for p in self.pages:
            p.settle()

    async def frames(self, n):
        for _ in range(n):
            await self.frame()

    async def hold(self, seconds):
        await self.frames(round(seconds * PACE * FPS))

    def mark(self, what):
        self.marks.append([self.n, what])
        print(f'  [{self.n:5d} {self.n / FPS:6.2f}s] {what}', flush=True)


class Page:
    """One player's page, with its own mouse, recorded into its own take."""

    def __init__(self, clock, cdp, name, out):
        self.clock = clock
        self.s = cdp
        self.name = name
        self.out = out
        self.mx, self.my = W * 0.75, H * 0.9
        self.expired = asyncio.Event()
        self.pending = []
        self.last = None
        # Before a step with a hex, the page points at the hex and pings it: always, or this many times.
        self.announce = False
        self.pings = 0
        self.hero = None
        cdp.on('Emulation.virtualTimeBudgetExpired', lambda e: self.expired.set())
        clock.pages.append(self)

    async def step(self, ticks, n):
        """Advance the page's clock by 1/60 s and draw a frame at ticks. With a frame number n, save it."""
        self.expired.clear()
        await self.s.send('Emulation.setVirtualTimePolicy', {'policy': 'advance', 'budget': DT})
        await asyncio.wait_for(self.expired.wait(), 30)
        args = {'frameTimeTicks': ticks, 'interval': DT}
        if n is not None:
            args['screenshot'] = {'format': 'jpeg', 'quality': 92}
        r = await self.s.send('HeadlessExperimental.beginFrame', args)
        if n is None:
            return
        path = self.out / f'f{n:05d}.jpg'
        # A frame that changed nothing comes without a picture: it repeats the last one.
        if r.get('screenshotData'):
            path.write_bytes(base64.b64decode(r['screenshotData']))
            self.last = path
        elif self.last:
            os.link(self.last, path)
        else:
            raise RuntimeError(f'the first frame of {self.out.name} came without a picture')

    def settle(self):
        """Raise the error of a mouse event the browser refused."""
        for t in [t for t in self.pending if t.done()]:
            t.result()
            self.pending.remove(t)

    def mark(self, what):
        self.clock.mark(f'{self.name}: {what}')

    def mouse(self, kind, x, y, **kw):
        # Sent without waiting: the browser answers it once a frame has run.
        ev = {'type': kind, 'x': x, 'y': y, 'pointerType': 'mouse', **kw}
        self.pending.append(asyncio.ensure_future(self.s.send('Input.dispatchMouseEvent', ev)))

    async def glide(self, x, y, seconds=0.6, arc=0.12):
        """Move the mouse to (x, y) along an eased, slightly curved path."""
        x0, y0 = self.mx, self.my
        n = max(1, round(seconds * PACE * FPS))
        dx, dy = x - x0, y - y0
        for i in range(1, n + 1):
            t = i / n
            e = t * t * (3 - 2 * t)
            bow = math.sin(math.pi * e)
            self.mx, self.my = x0 + dx * e - dy * arc * bow, y0 + dy * e + dx * arc * bow
            self.mouse('mouseMoved', self.mx, self.my)
            await self.clock.frame()

    async def click(self, x=None, y=None, glide=0.6, modifiers=0):
        """Click, with the modifier keys CDP numbers (1 is Alt) held."""
        if x is not None:
            await self.glide(x, y, glide)
        self.mouse('mousePressed', self.mx, self.my, button='left', buttons=1, clickCount=1, modifiers=modifiers)
        await self.clock.frames(5)
        self.mouse('mouseReleased', self.mx, self.my, button='left', buttons=0, clickCount=1, modifiers=modifiers)
        await self.clock.frame()

    async def evaluate(self, expr, await_promise=False):
        r = await self.s.send('Runtime.evaluate', {'expression': expr, 'awaitPromise': await_promise, 'returnByValue': True})
        if 'exceptionDetails' in r:
            raise RuntimeError(json.dumps(r['exceptionDetails'])[:400])
        return r['result'].get('value')

    async def read(self, expr):
        """Evaluate a synchronous expression without stepping a frame."""
        return await self.evaluate(expr)

    async def state(self, step=True):
        """The client's test state. With step, frames step until it answers, as the page's clock needs them to."""
        task = asyncio.ensure_future(self.evaluate(TEST_STATE, await_promise=True))
        while step and not task.done():
            await self.clock.frame()
        s = await task
        return json.loads(s) if s else None

    async def until(self, expr, what=None, limit=30):
        """Step frames until a synchronous expression is true."""
        for _ in range(int(limit * FPS)):
            if await self.read(expr):
                return
            await self.clock.frame()
        raise TimeoutError(f'{self.name}: {what or expr}')

    async def until_state(self, pred, what, limit=30, every=4):
        for _ in range(int(limit * FPS / every)):
            s = await self.state()
            if s and pred(s):
                return s
            await self.clock.frames(every)
        raise TimeoutError(f'{self.name}: {what}')

    async def center(self, selector):
        r = await self.read(f"(() => {{ const e = document.querySelector({json.dumps(selector)}); if (!e) return null;"
                            f" const b = e.getBoundingClientRect(); return [b.x + b.width / 2, b.y + b.height / 2]; }})()")
        if r is None:
            raise RuntimeError(f'{self.name}: nothing matches {selector}')
        return r



def shown(selector):
    """A JavaScript expression for the text an element shows, in lower case: innerText follows the CSS, which sets some
    of the game's lettering in capitals."""
    return f"(document.querySelector({json.dumps(selector)})?.innerText ?? '').toLowerCase()"


# ---- the waits on the matchmaking screens. They name what the interface shows at each step, so they are what changes
# when the screens do. Each works with the search dialog of main and with the search panel over the chart, its partner
# reveal and the battle's entrance of chart/search-at-sea.

async def searching(p):
    """The page's search for a partner is in the queue, and its search dialog or panel shows it."""
    await p.until_state(lambda s: s['Matchmaking'] == 'Queued', 'the search in the queue', 30)
    await p.until("!!document.querySelector('[data-testid=search-dialog], [data-testid=search-panel][data-stage=searching]')",
                  'the search on screen', 10)


async def flare(p, partner):
    """The page's chart shows the notice of a player waiting for a partner, naming the partner."""
    await p.until(f"{shown('[data-testid=chart-flare]')}.includes({json.dumps(partner.lower())})", f'the flare naming {partner}', 30)


async def window_lists(p, partner):
    """The island's window lists the partner as waiting there, and its Play joins them."""
    await p.until(f"{shown('[data-testid=island-window]')}.includes({json.dumps(partner.lower())})"
                  f" && {shown('[data-testid=chart-play]')}.includes('join')", f'the island window listing {partner}', 30)


async def found(p):
    """The search has found the partner: True once the search panel reveals them, or False when the page goes straight
    to the battle, as with the search dialog, which reveals nobody."""
    for _ in range(int(60 * FPS)):
        stage = await p.read("document.querySelector('[data-testid=search-panel][data-stage=found]') ? 'found'"
                             " : document.querySelector('[data-testid=battle]') ? 'battle' : null")
        if stage:
            return stage == 'found'
        await p.clock.frame()
    raise TimeoutError(f'{p.name}: the partner found')


async def battle_shown(p, names):
    """The battle screen shows the board, its entrance has played out, and the heroes' plaques name both players."""
    await p.until_state(lambda s: s['Screen'] == 'battle' and s.get('Entry') in (None, 'None'), 'the battle screen', 60)
    await p.until('!!(window.lesserLegendsBoard && window.lesserLegendsBoard.isReady())', 'the board', 30)
    plaques = "[...document.querySelectorAll('[data-testid^=plaque-]')].map(e => e.innerText).join(' ').toLowerCase()"
    await p.until(' && '.join(f'{plaques}.includes({json.dumps(n.lower())})' for n in names), 'the plaques naming both players', 30)


# ---- the home screen: the partner searches at the Agora, the player sees the flare and joins them there

async def open_island(p, island):
    at = await p.read(f"lesserLegendsChart.pickPointOf('island', {json.dumps(island)})")
    if at is None:
        raise RuntimeError(f'{p.name}: the island {island} is not on screen')
    await p.click(at['x'], at['y'], 0.5)
    await p.until("!!document.querySelector('[data-testid=island-window]')", f'the {island} window', 10)


async def pick_hero(p, hero):
    await p.click(*await p.center(f'[data-testid=hero-{hero}]'), 0.55)
    p.hero = hero
    p.mark(f'{hero.capitalize()} picked')


async def home(c, me, partner):
    c.recording = True
    c.mark('home')
    # The living chart: the port's ships and the battles' banners.
    await c.hold(2.0)
    await pick_hero(me, 'evadne')
    await c.hold(0.6)
    await pick_hero(partner, 'thessa')
    await c.hold(0.4)
    await open_island(partner, 'agora')
    partner.mark('island window')
    await c.hold(1.4)
    await partner.click(*await partner.center('[data-testid=chart-play]'), 0.6)
    partner.mark('Play pressed')
    await searching(partner)
    partner.mark('searching')
    await flare(me, partner.name)
    me.mark(f'flare names {partner.name}')
    # Long enough to read the flare.
    await c.hold(1.8)
    await open_island(me, 'agora')
    await window_lists(me, partner.name)
    me.mark(f'island window lists {partner.name}')
    # Long enough to read the battles under way, the partner waiting and the Join button.
    await c.hold(2.4)
    await me.glide(*await me.center('[data-testid=chart-play]'), 0.6)
    await c.hold(0.3)
    await me.click()
    me.mark(f'Join {partner.name} pressed')
    if await found(me):
        me.mark('partner revealed')
    # The battle's entrance, where there is one, plays out on its own before the battle screen counts as shown.
    for p in (me, partner):
        await battle_shown(p, (me.name, partner.name))
    c.mark('battle shown')


# ---- the battle: each page plays its own hero

def hex_distance(a, b):
    dq, dr = a[0] - b[0], a[1] - b[1]
    return (abs(dq) + abs(dq + dr) + abs(dr)) // 2


async def settled(p):
    """Wait until the board has caught up with the battle and every intent sent is answered."""
    return await p.until_state(lambda s: not s['Trailing'] and s['LastAnswered'] >= s['IntentsSent'], 'the board settling', 40)


async def sent(p, before, what):
    """Wait until a click has become an intent: the client counts it a moment after the click, and until it does, the
    state still shows the step the click answered. A click the battle made moot (the round ended) sends nothing."""
    try:
        await p.until_state(lambda s: s['IntentsSent'] > before['IntentsSent'] or s['BattlePhase'] != 'Heroes',
                            f'{what} to be sent', 3, every=2)
    except TimeoutError:
        p.mark(f'{what} sent nothing')


async def play_card(p, s, prefer):
    """Play the playable card whose text names the earliest word of prefer. False when no card can be played."""
    try:
        await p.until(f'document.querySelectorAll({json.dumps(PLAYABLE)}).length > 0', 'a playable card', 2)
    except TimeoutError:
        return False
    cards = await p.read(f"[...document.querySelectorAll({json.dumps(PLAYABLE)})].map(e => {{"
                         f" const b = e.getBoundingClientRect(); return [e.dataset.testid, e.innerText.toLowerCase(), b.x + b.width / 2, b.y + 60]; }})")
    pick = min(cards, key=lambda c: min([i for i, w in enumerate(prefer) if w in c[1]] or [len(prefer)]))
    # Hover the card first, so the hand's lift shows, then click where the lifted card now is: the fan spreads under
    # the pointer, so the position read before the hover is stale. A page that announces its play rests on the card
    # long enough for the partner's screen to show it raised.
    await p.glide(pick[2], pick[3], 0.38)
    await p.clock.hold(0.8 if p.announce else 0.18)
    await p.click(*await p.center(f'[data-testid={pick[0]}]'), 0.08)
    p.mark(f'card {pick[0]}')
    await sent(p, s, f'card {pick[0]}')
    return True


async def do_steps(p):
    """Answer the card in play's steps: a move toward the nearest bandit, an attack at the first target. A page that
    announces its steps rests its pointer on the hex and pings it a moment before it acts, as the sidekick does
    (docs/design/pings-and-signals.md), so the partner's board shows the pointer's ring and the ping."""
    for _ in range(8):
        s = await settled(p)
        if s['StepOp'] is None or s['BattlePhase'] != 'Heroes':
            return
        if (s['StepChoices'] or 0) > 0:
            await p.until(f"window.lesserLegendsBoard.highlights().length === {s['StepChoices']}", 'the step\'s hexes', 10)
            choices = await p.read('window.lesserLegendsBoard.highlights().map(h => [h.q, h.r])')
            if s['StepOp'] == 'Move':
                bandits = await p.read("window.lesserLegendsBoard.figures().filter(f => f.side === 'enemy' && f.alive).map(f => [f.q, f.r])")
                if bandits:
                    choices.sort(key=lambda h: min(hex_distance(h, b) for b in bandits))
            q, r = choices[0]
            at = await p.read(f'window.lesserLegendsBoard.screenOf({q}, {r})')
            if p.announce or (p.pings > 0 and s['StepOp'] == 'Attack'):
                if not p.announce:
                    p.pings -= 1
                await p.glide(at['x'], at['y'], 0.45)
                await p.clock.hold(0.35)
                await p.click(modifiers=1)
                p.mark(f"ping {q},{r}")
                await p.clock.hold(0.7)
            else:
                await p.glide(at['x'], at['y'], 0.4)
                await p.clock.hold(0.08)
            await p.click()
            p.mark(f"{s['StepOp']} {q},{r}")
            await sent(p, s, s['StepOp'])
        else:
            await p.click(*await p.center('[data-testid=skip-step]'), 0.4)
            p.mark('skip step')
            await sent(p, s, 'skip step')


async def hero_turn(p, prefer):
    """Play up to two cards for the page's hero, and their steps."""
    for _ in range(2):
        s = await settled(p)
        # The battle can end on the turn before: the tally has no hand.
        if s['BattleEnded'] or s['BattlePhase'] != 'Heroes' or not s['Acting']:
            return
        if not await play_card(p, s, prefer):
            return
        await do_steps(p)


async def end_turn(p):
    s = await settled(p)
    if not s['BattleEnded'] and s['BattlePhase'] == 'Heroes' and s['Acting']:
        await p.click(*await p.center('[data-testid=end-turn]'), 0.5)
        p.mark('end turn')


async def battle(c, me, partner, rounds):
    """Play the rounds: the partner's hero first, announcing each step, then the player's, then both end their turns."""
    partner.announce = True
    me.pings = 2
    prefer = ['attack', 'move']
    rnd = 0
    for rnd in range(1, rounds + 1):
        ended = False
        for p in (me, partner):
            s = await p.until_state(lambda s: s['BattleEnded'] or (s['BattlePhase'] == 'Heroes' and s['Round'] == rnd and not s['Trailing']),
                                    f'round {rnd}', 60)
            ended = ended or s['BattleEnded']
        if ended:
            break
        c.mark(f'round {rnd}')
        await hero_turn(partner, prefer)
        await hero_turn(me, prefer)
        await end_turn(partner)
        await end_turn(me)
    # The bandits' turn after the last round played, and then the next round's board or the battle's end.
    s = await me.until_state(lambda s: s['BattleEnded'] or (s['BattlePhase'] == 'Heroes' and s['Round'] > rnd and not s['Trailing']),
                             'the round after the last', 60)
    c.mark('ended' if s['BattleEnded'] else 'done')
    # The battle's last banner and the tally after it.
    await c.hold(6 if s['BattleEnded'] else 2)


# ---- running the take

def rename(admin, player_id, name):
    """Give the player a name through the game server's admin API, in place of the guest name a new player gets."""
    request = urllib.request.Request(f'{admin}/api/players/{player_id}/changeName', method='POST',
                                     data=json.dumps({'NewName': name}).encode(), headers={'Content-Type': 'application/json'})
    urllib.request.urlopen(request, timeout=10).read()


async def load(c, pages, url):
    """Open the page on every page at the wall clock's pace, to the home screen with the chart drawn."""
    navs = [asyncio.ensure_future(p.s.send('Page.navigate', {'url': url})) for p in pages]
    for _ in range(1800):
        await c.pump(0.1)
        if not all(n.done() for n in navs):
            continue
        states = []
        for p in pages:
            try:
                s = await p.state(step=False)
                chart = await p.read('!!(window.lesserLegendsChart && lesserLegendsChart.isReady())')
            except Exception:
                # The page's document is still being replaced.
                break
            if not (s and s.get('Screen') == 'home' and s.get('PlayerId') and chart):
                break
            states.append(s)
        else:
            return states
    raise TimeoutError('the home screen')


async def record(url, out, admin, names, rounds, battles):
    takes = [out / 'player', out / 'partner']
    for take in takes:
        shutil.rmtree(take, ignore_errors=True)
        take.mkdir(parents=True)
    print(f'{url}', flush=True)
    c = Clock()
    async with async_playwright() as pw:
        browsers = []
        try:
            # Each player in a browser of their own, so each is a guest account of their own. Each browser has its own
            # GPU process: one GPU process refuses a frame for one page while it draws another's.
            pages = []
            for name, take in zip(names, takes):
                browser = await pw.chromium.launch(headless=True, args=[
                    '--enable-begin-frame-control', '--run-all-compositor-stages-before-draw',
                    '--disable-new-content-rendering-timeout', '--disable-threaded-animation', '--disable-threaded-scrolling',
                    '--disable-checker-imaging', '--use-angle=gl-egl', '--ignore-gpu-blocklist', '--hide-scrollbars', '--mute-audio', f'--force-device-scale-factor={SCALE}'],
                    # Under WSL2 this draws WebGL on the GPU (AGENTS.md, Gotchas).
                    env={**os.environ, 'GALLIUM_DRIVER': 'd3d12'})
                browsers.append(browser)
                context = await browser.new_context(viewport={'width': W, 'height': H})
                await context.add_init_script(CURSOR_JS)
                page = await context.new_page()
                pages.append(Page(c, await context.new_cdp_session(page), name, take))
            me, partner = pages
            states = await load(c, pages, url)
            # A take drawn in software is many times slower and gains nothing: refuse it rather than run for hours.
            renderer = await me.read("(() => { const gl = document.createElement('canvas').getContext('webgl2');"
                                     " const info = gl && gl.getExtension('WEBGL_debug_renderer_info');"
                                     " return info ? gl.getParameter(info.UNMASKED_RENDERER_WEBGL) : null; })()")
            print(f'WebGL {renderer}', flush=True)
            if renderer is None or 'SwiftShader' in renderer:
                raise RuntimeError('WebGL draws in software here. tools/video/README.md says what the GPU needs.')
            for p, s in zip(pages, states):
                rename(admin, s['PlayerId'], p.name)
            # A ship takes the player's name when its session starts: a new session shows the new names on the chart.
            await load(c, pages, url)
            # The bots leave port for their battles over the first minutes: wait for a chart with battles on it, one of
            # them on the Agora, where the island's window lists it.
            print(f'waiting for {battles} battles on the chart, one on the Agora', flush=True)
            for _ in range(int(900 / 0.5)):
                s = await me.state(step=False) or {}
                # Each battle is island|round|ended|party: only the battles still running count.
                running = [b for b in s.get('ChartBattles') or [] if b.split('|')[2] == 'false']
                if not battles or (len(running) >= battles and any(b.startswith('agora|') for b in running)):
                    break
                await c.pump(0.5)
            else:
                raise TimeoutError(f'{battles} battles on the chart, one on the Agora')
            print(f"the chart: {len(s.get('ChartShips') or [])} ships, {len(running)} battles", flush=True)
            await c.pump(3)
            await c.take()
            started = time.monotonic()
            await home(c, me, partner)
            await battle(c, me, partner, rounds)
            took = time.monotonic() - started
            print(f'{c.n} frames ({c.n / FPS:.1f} s) in {took:.0f} s, {took / max(1, c.n) * 1000:.0f} ms a frame', flush=True)
        finally:
            (takes[0] / 'marks.json').write_text(json.dumps(c.marks, indent=1))
            for p in c.pages:
                (p.out / 'take.json').write_text(json.dumps({'player': p.name, 'hero': p.hero}))
            for browser in browsers:
                await browser.close()
    for take in takes:
        contact_sheet(take)


def contact_sheet(take):
    """Every 120th frame of a take, labelled with its number, in a grid: sheet.jpg. Only those frames are decoded."""
    shown = sorted(take.glob('f*.jpg'))[::120]
    if not shown:
        return
    listing = take / 'sheet.txt'
    listing.write_text(''.join(f"file '{f.name}'\nduration 1\n" for f in shown))
    subprocess.run(['ffmpeg', '-loglevel', 'error', '-y', '-f', 'concat', '-i', str(listing),
                    '-vf', "scale=400:-1,drawtext=text='%{eif\\:n*120\\:d}':x=6:y=6:fontsize=26:fontcolor=yellow:box=1:boxcolor=black,tile=5x" + str(-(-len(shown) // 5)),
                    '-frames:v', '1', str(take / 'sheet.jpg')], check=True)
    listing.unlink()


def start_stack(bots):
    """Bring up this checkout's game server and web client with run_e2e.py, with the shipped options and SERVER_ENV,
    start the bots on it, and return the page that reaches them."""
    env = run_e2e.child_environment()
    # Bots a serve.py run of this checkout left would play on in the stack that replaces its own.
    serve.stop_bots()
    if bots:
        serve.build_bots(env)
    print('starting the stack (run_e2e.py --no-test --plain-server)', flush=True)
    subprocess.run([sys.executable, 'run_e2e.py', '--no-test', '--plain-server'], cwd=ROOT, env={**os.environ, **SERVER_ENV}, check=True)
    if bots:
        serve.start_bots(bots, env, BOT_PLAY)
    return (Path(run_e2e.state_dir(str(ROOT))) / 'url').read_text().strip()


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument('--out', type=Path, default=ROOT / 'video-frames', help='where the takes go (default video-frames/)')
    parser.add_argument('--url', help='a running stack\'s page, http://host:port/?wsPort=..&cdnPort=.., started with the '
                        'server options in SERVER_ENV and bots of its own; without it the script starts and stops its own')
    parser.add_argument('--admin', help='the admin API of the stack --url names, http://host:port')
    parser.add_argument('--rounds', type=lambda v: max(1, int(v)), default=6, help='battle rounds to play (default 6, to the end)')
    parser.add_argument('--name', default='Ariadne', help='the player\'s name, 5 to 20 letters (default Ariadne)')
    parser.add_argument('--partner', default='Melina', help='the partner\'s name, 5 to 20 letters (default Melina)')
    parser.add_argument('--bots', type=int, default=14, help='bots to fill the Sea Chart with (default 14)')
    parser.add_argument('--battles', type=int, default=3, help='battles the chart must show before the take starts (default 3)')
    args = parser.parse_args()
    if args.url and not args.admin:
        parser.error('the take renames the players through the admin API: with --url, give --admin too')
    if args.battles and not args.bots and not args.url:
        parser.error('without bots the chart shows no battles: give --battles 0 too')

    # The headless Chromium of the Playwright the script runs with. Quick once it is there.
    subprocess.run([sys.executable, '-m', 'playwright', 'install', 'chromium-headless-shell'], check=True)
    try:
        url = args.url or start_stack(args.bots)
        # The stack the script started is the one its state file names; one given by --url names its own admin API.
        admin = args.admin or run_e2e.server_admin_url(json.loads((Path(run_e2e.state_dir(str(ROOT))) / 'ports').read_text()))
        asyncio.run(record(url, args.out, admin, (args.name, args.partner), args.rounds, args.battles))
    finally:
        if not args.url:
            serve.stop_bots()
            subprocess.run([sys.executable, 'run_e2e.py', '--stop'], cwd=ROOT)

if __name__ == '__main__':
    main()
