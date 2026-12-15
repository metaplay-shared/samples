// Shows the .NET runtime's download progress on index.html's startup screen, from the --blazor-load-percentage
// property that blazor.webassembly.js sets in the page's style attribute. The runtime requests more files as it
// goes, so the percentage can drop: the bar shows the highest one.
(function () {
    const bar = document.querySelector('.mp-startup__bar');
    if (!bar) {
        return;
    }
    let highest = 0;
    const observer = new MutationObserver(() => {
        // The client's first render replaced the screen.
        if (!bar.isConnected) {
            observer.disconnect();
            return;
        }
        const reported = parseFloat(document.documentElement.style.getPropertyValue('--blazor-load-percentage'));
        if (reported > highest) {
            highest = Math.min(reported, 100);
            bar.style.setProperty('--mp-startup-progress', String(highest / 100));
            bar.setAttribute('aria-valuenow', String(Math.floor(highest)));
        }
    });
    observer.observe(document.documentElement, { attributes: true, attributeFilter: ['style'] });
})();
