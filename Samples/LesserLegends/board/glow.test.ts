import { readFileSync } from 'node:fs';
import { describe, expect, test } from 'vite-plus/test';

describe('GlowPass', () => {
  test('copies the render steps of the three.js it was written for', () => {
    // GlowPass.render (glow.ts) repeats UnrealBloomPass.render without its blend. After a three.js upgrade, compare it
    // with the new UnrealBloomPass.render, then update this version.
    const three = JSON.parse(
      readFileSync(new URL('../node_modules/three/package.json', import.meta.url), 'utf8'),
    );
    expect(three.version).toMatch(/^0\.187\./);
  });
});
