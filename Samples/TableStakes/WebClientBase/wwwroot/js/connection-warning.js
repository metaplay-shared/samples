// The browser half of ConnectionWarning.razor.

// Shows the warning in the top layer, over everything else on the page. Removing the element from the page takes it
// out of the top layer.
export function show(warning) {
    if (!warning.matches(':popover-open')) {
        warning.showPopover();
    }
}
