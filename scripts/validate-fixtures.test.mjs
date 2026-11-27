import { test } from 'node:test';
import assert from 'node:assert/strict';
import { validateScenario } from './validate-fixtures.mjs';

const ev = (afterMs, type, data) => ({ afterMs, event: { type, data } });
const noRef = () => { throw new Error('no refs'); };

const good = () => ({
  name: 'sample',
  description: 'good sample',
  contractVersion: 1,
  request: { method: 'POST', path: '/api/v1/runs', body: {} },
  response: { status: 202, body: { runId: 'run_1' } },
  timeline: [
    ev(0, 'run.status', { status: 'routing', mode: 'ask', projectId: null, reason: null }),
    ev(10, 'voice.state', { state: 'needs_confirm', approvalId: 'apr_1' }),
    { waitFor: 'approval.decision', approvalId: 'apr_1', onApprove: 'continue', onDeny: 'branch:denied' },
    ev(0, 'approval.resolved', { approvalId: 'apr_1', status: 'approved', method: 'tap', deviceId: 'dev_1' }),
    ev(0, 'run.status', { status: 'succeeded', mode: 'ask', projectId: null, reason: null }),
  ],
  branches: {
    denied: [
      ev(0, 'approval.resolved', { approvalId: 'apr_1', status: 'denied', method: 'tap', deviceId: 'dev_1' }),
      ev(0, 'run.status', { status: 'succeeded', mode: 'ask', projectId: null, reason: null }),
    ],
  },
});

test('good sample passes', () => {
  const r = validateScenario(good(), noRef);
  assert.deepEqual(r.errors, []);
  assert.ok(r.covered.has('run.status'));
});

test('bad sample reports every problem class', () => {
  const bad = good();
  bad.timeline[0] = ev(-5, 'run.status', { status: 'routing', mode: 'ask', projectId: null }); // negative afterMs, missing reason
  bad.timeline[1] = ev(10, 'voice.stat', { state: 'idle', approvalId: null }); // unknown type
  bad.timeline[2] = { waitFor: 'approval.decision', onDeny: 'branch:nope' }; // no approvalId, missing branch
  bad.timeline.splice(3, 0, ev(0, 'plan.step.updated', { stepId: 'stp_1', status: 'running' })); // not approval.resolved, missing fields
  bad.timeline.push(ev(0, 'reply.final', { $ref: 'parts/missing.json' }));
  const text = validateScenario(bad, noRef).errors.join('\n');
  for (const needle of ['afterMs must be', 'missing field "reason"', 'unknown event type', 'needs approvalId',
    'missing branch "nope"', 'must be approval.resolved', 'missing field "snapshot"', 'not found']) {
    assert.ok(text.includes(needle), `expected error containing "${needle}"\n${text}`);
  }
});

test('hard-coded envelope fields and bad enum are rejected', () => {
  const bad = good();
  bad.timeline[0] = ev(0, 'run.status', { status: 'nope', mode: 'ask', projectId: null, reason: null, seq: 1 });
  const text = validateScenario(bad, noRef).errors.join('\n');
  assert.ok(text.includes('not in enum'));
  assert.ok(text.includes('must not hard-code "seq"'));
});
