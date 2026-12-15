// The browser half of GameDialog.razor.

const FOCUSABLE = 'a[href], button:not([disabled]), input:not([disabled]), select:not([disabled]), ' +
    'textarea:not([disabled]), [tabindex]:not([tabindex="-1"])';

// For each open dialog: the element that had focus before it opened, the observer that watches its content, and
// whether it stays on top.
const open = new Map();

const controlsIn = dialog => [...dialog.querySelectorAll(FOCUSABLE)].filter(el => el.getClientRects().length > 0);

// Shows the dialog as a modal. With an owner, Escape and a press on the dialog element itself, outside its content,
// call the owner's Close. Without one, the dialog reopens whenever the browser closes it.
export function show(dialog, owner, topmost) {
    if (!dialog.isConnected) {
        return;
    }
    // A control that appears later, or replaces the focused one, takes focus if nothing in the dialog has it.
    const observer = new MutationObserver(() => {
        if (document.activeElement === dialog || !dialog.contains(document.activeElement)) {
            controlsIn(dialog)[0]?.focus({ preventScroll: true });
        }
    });
    observer.observe(dialog, { childList: true, subtree: true, attributeFilter: ['disabled'] });
    open.set(dialog, { opener: document.activeElement, observer, topmost });

    if (owner) {
        let pressedOutside = false;
        dialog.addEventListener('pointerdown', event => pressedOutside = event.target === dialog);
        dialog.addEventListener('click', event => {
            if (pressedOutside && event.target === dialog) {
                owner.invokeMethodAsync('Close');
            }
        });
    }
    dialog.addEventListener('cancel', event => {
        event.preventDefault();
        owner?.invokeMethodAsync('Close');
    });
    dialog.addEventListener('close', () => {
        // Gone from the page, or already reopened on top by another dialog's show().
        if (!open.has(dialog) || dialog.open) {
            return;
        }
        owner ? owner.invokeMethodAsync('Close') : dialog.showModal();
    });
    // Tab cycles through the dialog's controls, and does not leave the page.
    dialog.addEventListener('keydown', event => {
        if (event.key !== 'Tab') {
            return;
        }
        const controls = controlsIn(dialog);
        const [first, last] = event.shiftKey ? [controls.at(-1), controls[0]] : [controls[0], controls.at(-1)];
        if (!last || document.activeElement === last) {
            event.preventDefault();
            first?.focus();
        }
    });

    dialog.showModal();
    // Topmost dialogs and open popovers, such as the connection warning, stay above the dialog: the browser's top
    // layer stacks what opened last on top, so they close and reopen.
    for (const [other, entry] of open) {
        if (other !== dialog && entry.topmost) {
            other.close();
            other.showModal();
        }
    }
    for (const popover of document.querySelectorAll(':popover-open')) {
        popover.hidePopover();
        popover.showPopover();
    }
}

// Called before Blazor removes the dialog from the page. Closing it gives focus back to the element that opened it.
// When that element is gone, focus goes to the page's <main>, so the keyboard does not start over from the top.
export function release(dialog) {
    const entry = open.get(dialog);
    open.delete(dialog);
    entry?.observer.disconnect();
    if (dialog.open) {
        dialog.close();
    }
    if (!document.activeElement || document.activeElement === document.body) {
        const target = entry?.opener?.isConnected && entry.opener !== document.body ? entry.opener : document.querySelector('main');
        if (target && target.tabIndex < 0 && !target.hasAttribute('tabindex')) {
            target.tabIndex = -1;
        }
        target?.focus({ preventScroll: true });
    }
}
