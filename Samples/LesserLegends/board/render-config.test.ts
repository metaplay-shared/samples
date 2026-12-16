import { describe, expect, it } from 'vite-plus/test';
import { renderConfig, rendererPreset } from './render-config.ts';

describe('rendererPreset', () => {
  it('is lite only when the query asks for it', () => {
    expect(rendererPreset('?renderer=lite&speed=0.1')).toBe('lite');
    expect(rendererPreset('')).toBe('full');
    expect(rendererPreset('?renderer=other')).toBe('full');
  });
});

describe('renderConfig', () => {
  it('cheapens the board and the showcases for lite only where WebGL draws in software', () => {
    const full = renderConfig('full');
    expect(renderConfig('lite', false).board).toEqual(full.board);
    expect(renderConfig('lite', false).showcase).toEqual(full.showcase);
    expect(renderConfig('lite', true).board).not.toEqual(full.board);
    expect(renderConfig('lite', true).showcase).not.toEqual(full.showcase);
  });

  it('cheapens the canvas and the chart for lite wherever WebGL draws', () => {
    const full = renderConfig('full');
    for (const software of [false, true]) {
      expect(renderConfig('lite', software).canvas).not.toEqual(full.canvas);
      expect(renderConfig('lite', software).chart).not.toEqual(full.chart);
    }
  });
});
