import { test } from 'node:test'
import assert from 'node:assert/strict'
import { draftCases } from './feedback-to-cases.mjs'

const line = (o) => JSON.stringify({ id: 'fb_1', at: '2026-12-05T10:00:00Z', runId: 'run_1', rating: 'bad', title: 'List the files', status: 'succeeded', ...o })

test('only "bad" answers become draft cases, newest note kept, one per request', () => {
  const cases = draftCases([line({ note: 'old note' }), line({ id: 'fb_2', note: 'it missed the folder' }), line({ id: 'fb_3', rating: 'good', title: 'Other' })].join('\n'))
  assert.equal(cases.length, 1)
  assert.equal(cases[0].id, 'feedback-list-the-files')
  assert.equal(cases[0].input, 'List the files')
  assert.equal(cases[0].why, 'it missed the folder')
  assert.deepEqual(cases[0].expectTools, [])
  assert.equal(cases[0].needsReview, true)
})

test('broken lines, empty input and odd titles never throw', () => {
  const cases = draftCases(['not json', '', '{}', '[1]', line({ title: '../../x  Ünïcode!!' }), line({ title: '' })].join('\n'))
  assert.equal(cases.length, 1)
  assert.match(cases[0].id, /^feedback-[a-z0-9-]+$/)
  assert.deepEqual(draftCases(''), [])
})

test('two requests that make the same id stay separate', () => {
  const cases = draftCases([line({ title: 'Do it!' }), line({ title: 'do it?' })].join('\n'))
  assert.deepEqual(cases.map((c) => c.id), ['feedback-do-it', 'feedback-do-it-2'])
})
