// Connects the home screen to the hero showcase in the board bundle: one 3D standee per hero canvas.
import { type HeroShowcase, createHeroShowcase, pageRenderConfig } from './board/board.js';
import type { DotNetRef } from './dotnet.d.ts';

const shown = new Map<HTMLCanvasElement, HeroShowcase>();
// Counts mounts and disposals per canvas. A mount that finishes loading after a newer mount or a disposal of its
// canvas, or after its canvas left the page, frees its view instead of keeping it.
const generations = new WeakMap<HTMLCanvasElement, number>();
const nextGeneration = (canvas: HTMLCanvasElement) => {
  const gen = (generations.get(canvas) ?? 0) + 1;
  generations.set(canvas, gen);
  return gen;
};

/**
 * Show a hero's standee on a canvas. The canvas gets data-ready once the first frame is drawn, so the page can
 * hide the flat picture it shows until then. Returns false when WebGL is not available, and the picture stays.
 */
export async function mount(
  canvas: HTMLCanvasElement,
  art: string,
  selected: boolean,
  phase: number,
) {
  dispose(canvas);
  const gen = nextGeneration(canvas);
  const still = matchMedia('(prefers-reduced-motion: reduce)').matches;
  try {
    const view = await createHeroShowcase(canvas, {
      art,
      selected,
      phase,
      still,
      fps: pageRenderConfig().showcase.fps,
    });
    if (generations.get(canvas) !== gen || !canvas.isConnected) {
      view.dispose();
      return false;
    }
    shown.set(canvas, view);
    requestAnimationFrame(() => canvas.setAttribute('data-ready', ''));
    return true;
  } catch (e) {
    console.warn(`The 3D hero could not be drawn: ${String(e)}`);
    return false;
  }
}

export function setSelected(canvas: HTMLCanvasElement, selected: boolean) {
  shown.get(canvas)?.setSelected(selected);
}

function dispose(canvas: HTMLCanvasElement) {
  nextGeneration(canvas);
  shown.get(canvas)?.dispose();
  shown.delete(canvas);
}

// Dragging the hero shelf. The shelf follows the pointer, and when it is let go it settles on a hero (OnShelfDragged).
// The hero is the one nearest the middle after the shelf coasts on at the speed it was let go with, so a quick flick
// travels further than a slow drag of the same length. Past either end the shelf gives way less and less, like a
// stretched band. A press that barely moves is left alone, so it stays a click on a hero.
const shelves = new Map<HTMLElement, () => void>();

// How long the shelf coasts on at the speed it was let go with, in milliseconds, and how far back in time that speed
// is measured.
const COAST_MS = 300;
const SPEED_WINDOW_MS = 100;
// How far past an end the shelf can be pulled at most, as a fraction of a hero's slot.
const STRETCH = 0.4;

export function watchShelf(shelf: HTMLElement, dotnetRef: DotNetRef) {
  unwatchShelf(shelf);
  const track = shelf.firstElementChild as HTMLElement;
  let startX = 0,
    dragged = 0,
    pointer: number | null = null,
    samples: { t: number; x: number }[] = [],
    // The slot width on the screen, the panel's scale (--home-scale, a transform), and the selected hero's place, read
    // once per press: none changes during a drag. The pointer moves in screen pixels and the track in the panel's own.
    slot = 1,
    scale = 1,
    index = 0;
  // The shelf's offset for a pointer moved by `dx`: one to one between the ends, and with growing resistance past them.
  const offset = (dx: number) => {
    const min = -(track.childElementCount - 1 - index) * slot;
    const max = index * slot;
    const limit = slot * STRETCH;
    const stretch = (over: number) => limit * (1 - 1 / (1 + over / limit));
    if (dx > max) return max + stretch(dx - max);
    if (dx < min) return min - stretch(min - dx);
    return dx;
  };
  const down = (e: PointerEvent) => {
    if (e.button !== 0) return;
    pointer = e.pointerId;
    startX = e.clientX;
    dragged = 0;
    samples = [{ t: e.timeStamp, x: e.clientX }];
    const first = track.firstElementChild as HTMLElement | null;
    slot = first?.getBoundingClientRect().width || 1;
    scale = first?.offsetWidth ? slot / first.offsetWidth : 1;
    index = Number(getComputedStyle(track).getPropertyValue('--index')) || 0;
  };
  const move = (e: PointerEvent) => {
    if (e.pointerId !== pointer) return;
    dragged = e.clientX - startX;
    samples.push({ t: e.timeStamp, x: e.clientX });
    while (samples.length > 2 && e.timeStamp - samples[0]!.t > SPEED_WINDOW_MS) samples.shift();
    if (Math.abs(dragged) < 6) return;
    if (!shelf.hasPointerCapture(pointer)) shelf.setPointerCapture(pointer);
    track.classList.add('ll-home__track--dragging');
    track.style.setProperty('--drag', `${offset(dragged) / scale}px`);
  };
  const up = (e: PointerEvent) => {
    if (e.pointerId !== pointer) return;
    pointer = null;
    track.classList.remove('ll-home__track--dragging');
    if (Math.abs(dragged) >= 6) {
      // A pause before letting go leaves no speed: the newest sample is then older than the window.
      const first = samples[0]!;
      const last = samples[samples.length - 1]!;
      const fresh = e.timeStamp - last.t <= SPEED_WINDOW_MS && last.t > first.t;
      const speed = fresh ? (last.x - first.x) / (last.t - first.t) : 0;
      const target = Math.min(
        track.childElementCount - 1,
        Math.max(0, index - Math.round((offset(dragged) + speed * COAST_MS) / slot)),
      );
      if (target !== index) {
        // The drag stays where it was let go until Blazor renders the new hero. That render rewrites the track's style
        // attribute, which drops the drag in the same step as it moves the index, so the track slides from where it
        // was let go straight to the new hero, instead of back to the old one first. If no render comes, the drag
        // is cleared anyway, unless a new drag has begun.
        dotnetRef.invokeMethodAsync('OnShelfDragged', target).catch(() => {});
        setTimeout(() => pointer === null && track.style.setProperty('--drag', '0px'), 1000);
        return;
      }
    }
    track.style.setProperty('--drag', '0px');
  };
  // The browser took the pointer, as when a touch turns into a page scroll: the shelf goes back and no hero is picked.
  const cancel = (e: PointerEvent) => {
    if (e.pointerId !== pointer) return;
    pointer = null;
    dragged = 0;
    track.classList.remove('ll-home__track--dragging');
    track.style.setProperty('--drag', '0px');
  };
  // A drag ends with a click on whatever is under the pointer; that click is not a pick.
  const click = (e: MouseEvent) => {
    if (Math.abs(dragged) >= 6) {
      e.stopPropagation();
      e.preventDefault();
      dragged = 0;
    }
  };
  shelf.addEventListener('pointerdown', down);
  shelf.addEventListener('pointermove', move);
  shelf.addEventListener('pointerup', up);
  shelf.addEventListener('pointercancel', cancel);
  shelf.addEventListener('click', click, true);
  shelves.set(shelf, () => {
    shelf.removeEventListener('pointerdown', down);
    shelf.removeEventListener('pointermove', move);
    shelf.removeEventListener('pointerup', up);
    shelf.removeEventListener('pointercancel', cancel);
    shelf.removeEventListener('click', click, true);
  });
}

function unwatchShelf(shelf: HTMLElement) {
  shelves.get(shelf)?.();
  shelves.delete(shelf);
}

/**
 * Free everything of a home screen that has closed: its standees and its shelf. By then they have left the page, and
 * Blazor can no longer pass them in. A standee still loading frees itself when it finishes, for the same reason.
 */
export function disposeDetached() {
  for (const canvas of shown.keys()) if (!canvas.isConnected) dispose(canvas);
  for (const shelf of shelves.keys()) if (!shelf.isConnected) unwatchShelf(shelf);
}
