// Loaded by Blazor at startup, as a JS initializer.
import * as gameDialog from './js/game-dialog.js';

// GameDialog.razor calls its script by this name, without an import, so the dialog is modal in the same task that
// renders it and needs no network when it opens.
globalThis.mpGameDialog = gameDialog;

// Android Chrome can bring back a frozen page with resume alone, which the SDK does not hear. The pageshow makes the
// SDK read the visibility again and report the page shown, which Services/MetaplayClientServiceBase.cs reconnects on.
export function afterStarted() {
    document.addEventListener('resume', () => {
        if (document.visibilityState === 'visible') {
            window.dispatchEvent(new PageTransitionEvent('pageshow', { persisted: false }));
        }
    });
}
