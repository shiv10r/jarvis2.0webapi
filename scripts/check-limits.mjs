// Size and style limits (CLAUDE.md rule 9). Zero dependencies.
import { readdirSync, readFileSync, existsSync } from 'node:fs';
import { join, relative, extname } from 'node:path';
import { fileURLToPath } from 'node:url';

export const MAX_LINES = 300;
export const EXTS = ['.cs', '.py', '.sql', '.mjs'];
export const ROOTS = ['src', 'tests', 'ai-service', 'evals', 'scripts'];
export const IMPORTANT_EXTS = [];
const SKIP_DIRS = new Set(['node_modules', 'bin', 'obj', 'dist', 'build', '.git', '.venv', '__pycache__']);
const EXEMPT = /(^|\/)(migrations|generated)\/|\.g\.cs$|\.generated\.|\.Designer\.cs$/i;

function* walk(dir) {
  if (!existsSync(dir)) return;
  for (const e of readdirSync(dir, { withFileTypes: true })) {
    const p = join(dir, e.name);
    if (e.isDirectory()) {
      if (!SKIP_DIRS.has(e.name)) yield* walk(p);
    } else yield p;
  }
}

export function check(root, roots = ROOTS) {
  const problems = [];
  for (const r of roots) {
    for (const file of walk(join(root, r))) {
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
