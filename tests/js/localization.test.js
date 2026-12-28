// The two language files. Run: node --test tests/js/localization.test.js (Node 18 or newer; nothing to install).
// The app reads them without regard to upper and lower case (Localization/JsonLocalizationStore.cs): two keys
// that differ only in case make a whole file unreadable, and every page then shows keys instead of words.
const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');

const FOLDER = path.join(__dirname, '../../src/ToolboxWeb.Web/Localization');
const NAMES = ['vi-VN', 'en-US'];
const raw = Object.fromEntries(NAMES.map((name) => [name, fs.readFileSync(path.join(FOLDER, `${name}.json`), 'utf8').replace(/^\uFEFF/, '')]));
const texts = Object.fromEntries(NAMES.map((name) => [name, JSON.parse(raw[name])]));

NAMES.forEach((name) => test(`${name}: no key twice, in any case`, () => {
  const seen = new Map();
  const twice = [];
  // Read from the lines: JSON.parse keeps only the last of two equal keys.
  Array.from(raw[name].matchAll(/^\s*"((?:[^"\\]|\\.)+)"\s*:/gm), (m) => m[1]).forEach((key) => {
    if (seen.has(key.toLowerCase())) twice.push(`${seen.get(key.toLowerCase())} / ${key}`);
    seen.set(key.toLowerCase(), key);
  });
  assert.ok(seen.size > 1000);
  assert.deepEqual(twice, []);
}));

test('both files have the same keys', () => {
  const [a, b] = NAMES.map((name) => Object.keys(texts[name]));
  assert.deepEqual(a.filter((key) => !(key in texts[NAMES[1]])), []);
  assert.deepEqual(b.filter((key) => !(key in texts[NAMES[0]])), []);
});

test('every entry is a text', () => {
  NAMES.forEach((name) => assert.deepEqual(Object.entries(texts[name]).filter(([, value]) => typeof value !== 'string').map(([key]) => key), []));
});
