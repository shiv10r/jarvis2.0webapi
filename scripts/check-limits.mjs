// Size and style limits (CLAUDE.md rule 9). Zero dependencies.
import { readdirSync, readFileSync, existsSync } from 'node:fs';
import { join, relative, extname } from 'node:path';
import { fileURLToPath } from 'node:url';

export const MAX_LINES = 300;
export const EXTS = ['.cs', '.py', '.sql', '.mjs'];
export const ROOTS = ['src', 'tests', 'ai-service', 'evals', 'scripts'];
export const IMPORTANT_EXTS = [];
const ALWAYS_SKIP = new Set(['node_modules', '.git', '.venv', '__pycache__']);
// Build output folders are skipped only at the repo root, or bin/obj next to a .csproj.
const ROOT_SKIP = new Set(['bin', 'obj', 'dist', 'build']);
const EXEMPT = /(^|\/)(migrations|generated)\/|\.g\.cs$|\.generated\.|\.Designer\.cs$/i;

function skipDir(name, parent, root) {
  if (ALWAYS_SKIP.has(name)) return true;
  if (!ROOT_SKIP.has(name)) return false;
  if (parent === root) return true;
  return (name === 'bin' || name === 'obj') &&
    readdirSync(parent).some((f) => f.endsWith('.csproj'));
}

function* walk(dir, root) {
  if (!existsSync(dir)) return;
  for (const e of readdirSync(dir, { withFileTypes: true })) {
    const p = join(dir, e.name);
    if (e.isDirectory()) {
      if (!skipDir(e.name, dir, root)) yield* walk(p, root);
    } else yield p;
  }
}

function* rootFiles(root) {
  for (const e of readdirSync(root, { withFileTypes: true })) {
    if (e.isFile()) yield join(root, e.name);
  }
}

function* allFiles(root, roots) {
  yield* rootFiles(root);
  for (const r of roots) yield* walk(join(root, r), root);
}

export function check(root, roots = ROOTS) {
  const problems = [];
  {
    for (const file of allFiles(root, roots)) {
      const rel = relative(root, file).replaceAll("\\", "/");
      const ext = extname(file);
      if (!EXTS.includes(ext) || EXEMPT.test(rel)) continue;
      const text = readFileSync(file, 'utf8');
      const lines = text.split(/\r?\n/);
      if (lines.at(-1) === '') lines.pop();
      if (lines.length > MAX_LINES) problems.push(`${rel}: ${lines.length} lines (max ${MAX_LINES})`);
      if (IMPORTANT_EXTS.includes(ext) && text.includes('!important')) problems.push(`${rel}: contains !important`);
    }
  }
  return problems;
}

if (process.argv[1] === fileURLToPath(import.meta.url)) {
  const problems = check(process.cwd());
  if (problems.length) {
    console.error('Limit violations:\n' + problems.join('\n'));
    process.exit(1);
  }
  console.log('check-limits: ok');
}
