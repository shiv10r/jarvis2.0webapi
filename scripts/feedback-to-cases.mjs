// Turns "it did not work" answers into DRAFT eval cases for a person to finish. It never touches evals/agent/golden.json.
//   node scripts/feedback-to-cases.mjs <Jarvis data folder>/feedback.jsonl [out.json]
// The feedback file is already redacted by the API; read the draft before copying anything into the golden set.
import { readFileSync, writeFileSync } from 'node:fs'
import { pathToFileURL } from 'node:url'

const slug = (text) => text.toLowerCase().replace(/[^a-z0-9]+/g, '-').replace(/^-+|-+$/g, '').slice(0, 40) || 'case'

export function draftCases(jsonl) {
  const byRequest = new Map() // a later answer about the same request replaces an earlier one
  for (const line of jsonl.split(/\r?\n/)) {
    let entry
    try { entry = JSON.parse(line) } catch { continue }
    if (!entry || entry.rating !== 'bad' || typeof entry.title !== 'string' || !entry.title.trim()) continue
    byRequest.set(entry.title.trim(), entry)
  }
  const used = new Map()
  return [...byRequest.values()].map((entry) => {
    const base = `feedback-${slug(entry.title)}`
    const count = (used.get(base) ?? 0) + 1
    used.set(base, count)
    return {
      id: count === 1 ? base : `${base}-${count}`,
      input: entry.title.trim(),
      why: typeof entry.note === 'string' ? entry.note : '',
      endedAs: typeof entry.status === 'string' ? entry.status : '',
      files: {},
      expectTools: [],
      expectAnswerContains: [],
      needsReview: true,
    }
  })
}

if (process.argv[1] && import.meta.url === pathToFileURL(process.argv[1]).href) {
  const [source, out = 'feedback-cases.draft.json'] = process.argv.slice(2)
  if (!source) { console.error('usage: node scripts/feedback-to-cases.mjs <feedback.jsonl> [out.json]'); process.exit(2) }
  const cases = draftCases(readFileSync(source, 'utf8'))
  writeFileSync(out, JSON.stringify(cases, null, 2) + '\n', { flag: 'wx' }) // never overwrites a draft you may have edited
  console.log(`${cases.length} draft case(s) written to ${out}; fill in what should happen before adding any to the golden set`)
}
