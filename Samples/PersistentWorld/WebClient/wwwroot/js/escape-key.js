// Listens for the Escape key on the whole document, for panels that close on Escape wherever the focus is (on the map, say).
// listenForEscape() calls the .NET object's method on each press, until the returned handle is disposed.

export function listenForEscape(dotnet, method) {
    const onKeyDown = event => {
        if (event.key !== 'Escape') return;
        dotnet.invokeMethodAsync(method).catch(error => console.warn(`[escape-key] ${method} failed`, error));
    };
    document.addEventListener('keydown', onKeyDown);
    return {
        dispose() {
            document.removeEventListener('keydown', onKeyDown);
        },
    };
}
