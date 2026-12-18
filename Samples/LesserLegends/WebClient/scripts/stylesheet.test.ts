import { readFileSync } from 'node:fs';
import { join } from 'node:path';

import { expect, test } from 'vite-plus/test';

import { root } from '../../board/build/fresh-build.ts';

// A hovered or pressed control keeps its size: hover only paints and lifts it, a press only pushes it down
// (ui-style-guide.md, "A hovered control never changes its size"). A rule that sets a size for a hovered control
// outranks the control's own size rule, since the pseudo-class adds to its specificity, so it shrinks or grows the
// control on hover. These tests read the stylesheet and fail on such a rule.

// The properties that size a box or its text. A border's color is paint, its width is size.
const sizing = new RegExp(
  [
    '^(padding|margin)(-(top|right|bottom|left|inline|block)(-(start|end))?)?$',
    '^(min-|max-)?(width|height|inline-size|block-size)$',
    '^(font|font-size|font-weight|font-stretch|line-height|letter-spacing|word-spacing)$',
    '^(gap|row-gap|column-gap|flex|flex-basis|grid-template-rows|grid-template-columns)$',
    '^border(-(top|right|bottom|left))?(-width)?$',
  ].join('|'),
);

type Rule = { selector: string; body: string };

// The style rules of a stylesheet, with those inside @media and other at-rules flattened out.
function readRules(css: string): Rule[] {
  const text = css.replace(/\/\*[\s\S]*?\*\//g, '');
  const rules: Rule[] = [];
  const walk = (start: number, end: number) => {
    let i = start;
    while (i < end) {
      const open = text.indexOf('{', i);
      if (open < 0 || open >= end) return;
      const head = text.slice(i, open).trim();
      let depth = 1;
      let j = open + 1;
      while (depth > 0) {
        if (text[j] === '{') depth++;
        else if (text[j] === '}') depth--;
        j++;
      }
      if (head.startsWith('@')) {
        if (!head.startsWith('@keyframes') && !head.startsWith('@property')) walk(open + 1, j - 1);
      } else rules.push({ selector: head, body: text.slice(open + 1, j - 1) });
      i = j;
    }
  };
  walk(0, text.length);
  return rules;
}

const rules = readRules(readFileSync(join(root, 'WebClient/wwwroot/app.css'), 'utf8'));

function readDeclarations(body: string): [string, string][] {
  return body.split(';').flatMap((declaration) => {
    const colon = declaration.indexOf(':');
    return colon < 0
      ? []
      : [
          [declaration.slice(0, colon).trim(), declaration.slice(colon + 1).trim()] as [
            string,
            string,
          ],
        ];
  });
}

test('the stylesheet is read', () => {
  expect(rules.length).toBeGreaterThan(500);
  expect(rules.some((r) => r.selector.includes(':hover'))).toBe(true);
});

test('a hovered or pressed control keeps its size', () => {
  const found: string[] = [];
  for (const { selector, body } of rules) {
    if (!/:(hover|active)\b/.test(selector)) continue;
    for (const [name] of readDeclarations(body))
      if (sizing.test(name)) found.push(`${selector.replace(/\s+/g, ' ')} { ${name} }`);
  }
  expect(found, "set sizes in the control's own rule, not in one for its hover or press").toEqual(
    [],
  );
});

test('a hovered control never scales down', () => {
  const found: string[] = [];
  for (const { selector, body } of rules) {
    if (!/:hover\b/.test(selector)) continue;
    for (const [name, value] of readDeclarations(body)) {
      const factors =
        name === 'scale'
          ? value.split(/\s+/)
          : name === 'transform'
            ? [...value.matchAll(/scale[XY]?\(([^)]*)\)/g)].flatMap((m) => (m[1] ?? '').split(','))
            : [];
      if (factors.some((f) => Number.parseFloat(f) < 1))
        found.push(`${selector.replace(/\s+/g, ' ')} { ${name}: ${value} }`);
    }
  }
  expect(found).toEqual([]);
});

// Nothing is scaled with CSS zoom. WebKit, the engine of every browser on iOS, does not follow the standard zoom the
// other engines do: it applies zoom twice to container query units and reports boxes under zoom smaller than they show,
// so a zoomed panel looks right in the tests' Chromium and wrong on an iPhone. Scale with a transform instead, which
// every engine draws and measures alike (docs/screen-layout.md).
test('nothing is scaled with zoom', () => {
  const found: string[] = [];
  for (const { selector, body } of rules)
    for (const [name, value] of readDeclarations(body))
      if (name === 'zoom') found.push(`${selector.replace(/\s+/g, ' ')} { zoom: ${value} }`);
  expect(found, 'scale with transform, not zoom').toEqual([]);
});
