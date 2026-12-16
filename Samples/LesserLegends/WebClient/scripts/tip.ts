// The page's one hint card, a `.touch-hint` drawn in plain DOM and kept inside the window: the hint a tap shows for an
// element's title (touch-hints.js), centred above or below the element. It stays up until the next press anywhere.
//
// The same press also records what kind of pointer made it, in `<html data-input>`, for the scripts and styles that
// treat a touch differently: `mouse` for a mouse, and `touch` for any other pointer, because a pen works as a finger
// does.

const MARGIN = 4;

let card: HTMLElement | null = null;

window.addEventListener(
  'pointerdown',
  (ev) => {
    document.documentElement.dataset.input = ev.pointerType === 'mouse' ? 'mouse' : 'touch';
    hideTip();
  },
  true,
);

/** Move the card to (x, y), pulled back inside the window. */
function place(x: number, y: number) {
  const c = card!;
  c.style.left = `${Math.max(MARGIN, Math.min(x, window.innerWidth - c.offsetWidth - MARGIN))}px`;
  c.style.top = `${Math.max(MARGIN, Math.min(y, window.innerHeight - c.offsetHeight - MARGIN))}px`;
}

/** Show `text` centred above the element, or below it where there is no room above, until the next press. */
export function tipBeside(text: string, el: Element) {
  if (!card) {
    card = document.createElement('div');
    card.className = 'touch-hint';
    card.setAttribute('role', 'tooltip');
    card.popover = 'manual';
    document.body.appendChild(card);
  }
  card.textContent = text;
  // Shown again, so it comes above whatever entered the browser's top layer since, such as a dialog.
  if (card.matches(':popover-open')) card.hidePopover();
  card.showPopover();
  const at = el.getBoundingClientRect();
  const above = at.top - card.offsetHeight - 8;
  place(at.left + at.width / 2 - card.offsetWidth / 2, above < MARGIN ? at.bottom + 8 : above);
}

/** Scroll the element into view inside whatever scrolls around it, by as little as it takes. */
export function reveal(el: Element | null | undefined) {
  el?.scrollIntoView({ block: 'nearest' });
}

export function hideTip() {
  if (card?.matches(':popover-open')) card.hidePopover();
}
