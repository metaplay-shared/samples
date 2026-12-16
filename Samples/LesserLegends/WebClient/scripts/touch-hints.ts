// Shows an element's `title` hint for a tap. A mouse reads a hint by resting on the element; a touch has no such
// state, so a tap on an element with a hint shows it in a small card above the element, until the next press
// anywhere. A control's tap is its action, so a control shows no hint: an enabled button, a link, a form field, or an
// element marked `data-tap` because its tap acts.
//
// A disabled button's title says why it is disabled. Under a finger a disabled button lets presses through
// (app.css), so the tap lands on what is behind it, and the hint comes from the disabled button under the tap point
// before any title of the element tapped.
import { tipBeside } from './tip.js';

const CONTROL = 'button:not(:disabled), a[href], input, select, textarea, [data-tap]';

/** The disabled button with a title inside `el` that covers the point (x, y), or null. */
function disabledButtonAt(el: Element, x: number, y: number) {
  for (const button of el.querySelectorAll('button:disabled[title]:not([title=""])')) {
    const at = button.getBoundingClientRect();
    if (x >= at.left && x <= at.right && y >= at.top && y <= at.bottom) return button;
  }
  return null;
}

window.addEventListener(
  'click',
  (ev) => {
    if (document.documentElement.dataset.input !== 'touch' || !(ev.target instanceof Element))
      return;
    if (ev.target.closest(CONTROL)) return;
    const el = disabledButtonAt(ev.target, ev.clientX, ev.clientY) ?? ev.target.closest('[title]');
    const hint = el?.getAttribute('title');
    if (el && hint) tipBeside(hint, el);
  },
  true,
);
