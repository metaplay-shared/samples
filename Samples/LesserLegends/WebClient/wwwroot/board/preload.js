// Written by board/build/vite-plugin.ts. Starts the download of the home screen's 3D views while .NET starts.
(() => {
  const base = document.currentScript.src;
  const add = (rel, file) => {
    const link = Object.assign(document.createElement('link'), { rel, href: new URL(file, base).href });
    if (rel === 'preload') Object.assign(link, { as: 'fetch', crossOrigin: 'anonymous' });
    link.setAttribute('fetchpriority', 'low');
    document.head.append(link);
  };
  add('modulepreload', "board.js");
  for (const file of ["assets/thessa-tce3R3T9.webp","assets/evadne-D4DZH5ia.webp"]) add('preload', file);
  if (new URLSearchParams(location.search).get('chart') !== 'off')
    for (const file of ["assets/guard-BpoT7KYQ.webp","assets/chart-models-BEeIobSt.bin","assets/chart-ground-CyUQ5JvO.bin"]) add('preload', file);
})();
