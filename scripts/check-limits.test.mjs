import { test } from 'node:test';
import assert from 'node:assert/strict';
import { mkdtempSync, mkdirSync, writeFileSync, rmSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { check, EXTS, ROOTS, IMPORTANT_EXTS } from './check-limits.mjs';

const ext = EXTS[0];
const lines = (n) => 'x\n'.repeat(n);
function fixture(files) {
  const root = mkdtempSync(join(tmpdir(), 'limits-'));
  for (const [name, body] of Object.entries(files)) {
    const p = join(root, ...name.split('/'));
    mkdirSync(join(p, '..'), { recursive: true });
    writeFileSync(p, body);
  }
  return root;
}

test('passes small files and 300-line files', () => {
  const root = fixture({ [`${ROOTS[0]}/a${ext}`]: lines(300) });
  assert.deepEqual(check(root), []);
  rmSync(root, { recursive: true });
});

test('fails files over 300 lines', () => {
  const root = fixture({ [`${ROOTS[0]}/big${ext}`]: lines(301) });
  assert.equal(check(root).length, 1);
  rmSync(root, { recursive: true });
});

test('exempts generated files', () => {
  const root = fixture({ [`${ROOTS[0]}/generated/big${ext}`]: lines(400) });
  assert.deepEqual(check(root), []);
  rmSync(root, { recursive: true });
});

test('flags important only for configured extensions', () => {
  const bad = IMPORTANT_EXTS[0];
  if (!bad) return;
  const root = fixture({ [`${ROOTS[0]}/s${bad}`]: 'a { color: red !' + 'important; }\n' });
  assert.equal(check(root).length, 1);
  rmSync(root, { recursive: true });
});
