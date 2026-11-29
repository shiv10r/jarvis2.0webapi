// Validates fixtures/scenarios/*.json against docs/contracts (agent-events.md, mock-server.md).
// Plain Node, no packages. Usage: node scripts/validate-fixtures.mjs [scenariosDir]
import { readFileSync, readdirSync, existsSync } from 'node:fs';
import { join, dirname, resolve } from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const TOOL_CALL = {
  requested: ['callId', 'stepId', 'phase', 'tool', 'tier', 'level', 'args', 'origin', 'parentAgentId'],
  decided: ['callId', 'phase', 'decision'],
  started: ['callId', 'phase'],
  completed: ['callId', 'phase', 'ok', 'exitCode', 'durationMs', 'resultSummary', 'truncated', 'auditId'],
  denied: ['callId', 'phase', 'decision'],
  cancelled: ['callId', 'phase'],
};

export const REQUIRED = {
  'run.status': ['status', 'mode', 'projectId', 'reason'],
  'transcript.partial': ['utteranceId', 'text', 'isFinal'],
  'transcript.final': ['utteranceId', 'text', 'language', 'confidence', 'durationMs', 'filtered', 'command', 'lowConfidenceActionWords'],
  'route.result': ['mode', 'intent', 'confidence', 'toolHints', 'promptId', 'model'],
  'plan.proposed': ['planId', 'promptId', 'summary', 'steps', 'limits'],
  'plan.step.updated': ['stepId', 'status', 'startedAt', 'endedAt', 'snapshot', 'error'],
  'tool.call': ['callId', 'phase'],
  'approval.requested': ['approvalId', 'callId', 'stepId', 'nonce', 'kind', 'tier', 'level', 'title', 'spoken', 'preview', 'dryRun', 'expiresAt', 'allowedDevices', 'remaining'],
  'approval.resolved': ['approvalId', 'status', 'method', 'deviceId'],
  'runner.output': ['callId', 'stream', 'chunkIndex', 'text', 'secretsMasked'],
  'runner.status': ['runnerId', 'online', 'sandbox', 'busy', 'version'],
  'reply.delta': ['messageId', 'text'],
  'reply.final': ['messageId', 'spoken', 'markdown', 'citations'],
  'voice.state': ['state', 'approvalId'],
  'tts.audio': ['messageId', 'sentenceIndex', 'chunkIndex', 'mime', 'base64', 'last', 'text'],
  usage: ['provider', 'model', 'promptId', 'inputTokens', 'outputTokens', 'costUsd', 'latencyMs', 'firstTokenMs', 'failover'],
  error: ['code', 'message', 'retryable'],
};
export const EVENT_TYPES = Object.keys(REQUIRED);
const PLAN_STEP = ['id', 'title', 'tool', 'tier', 'level', 'needsApproval'];
const ENUMS = [
  ['run.status', 'status', ['queued', 'routing', 'planning', 'running', 'waiting_approval', 'succeeded', 'failed', 'cancelled']],
  ['run.status', 'mode', ['ask', 'code', 'build', 'owner', 'demo', 'personal']],
  ['plan.step.updated', 'status', ['pending', 'running', 'waiting_approval', 'succeeded', 'failed', 'skipped', 'undone']],
  ['approval.requested', 'kind', ['tap', 'tap_voice', 'tap_count', 'pin', 'pin_second_device']],
  ['approval.resolved', 'status', ['approved', 'denied', 'expired', 'cancelled']],
  ['runner.output', 'stream', ['stdout', 'stderr', 'system']],
  ['voice.state', 'state', ['idle', 'listening', 'thinking', 'speaking', 'needs_confirm']],
  ['transcript.final', 'command', ['stop', 'confirm', 'cancel', 'undo', null]],
];
const STEP_ENUM = ['tap', 'confirm', 'count', 'pin', 'second_device'];
const PREVIEW_KINDS = ['git_push', 'network', 'install', 'server', 'delete', 'host_action', 'send_message', 'calendar_event', 'mode_upgrade', 'handoff'];
const FAIL_REASONS = ['budget_exceeded', 'step_limit', 'runner_offline', 'provider_unavailable', 'policy_denied', 'approval_expired', 'internal'];
const CANCEL_REASONS = ['voice', 'button', 'barge_in'];
const WAIT_KINDS = ['approval.decision', 'stop', 'utterance.end'];
const has = (o, k) => o !== null && typeof o === 'object' && Object.prototype.hasOwnProperty.call(o, k);

function checkData(type, d, where, err) {
  if (d === null || typeof d !== 'object' || Array.isArray(d)) return err(`${where}: data must be an object`);
  let req = REQUIRED[type];
  if (type === 'tool.call') {
    req = TOOL_CALL[d.phase];
    if (!req) return err(`${where}: tool.call phase "${d.phase}" unknown`);
  }
  for (const f of req) if (!has(d, f)) err(`${where}: ${type} missing field "${f}"`);
  for (const [t, f, allowed] of ENUMS) {
    if (t === type && has(d, f) && !allowed.includes(d[f])) err(`${where}: ${type}.${f} "${d[f]}" not in enum`);
  }
  if (type === 'run.status') {
    const terminal = d.status === 'failed' || d.status === 'cancelled';
    if (!terminal && d.reason !== null) err(`${where}: run.status reason must be null unless failed/cancelled`);
    if (d.status === 'failed' && !FAIL_REASONS.includes(d.reason)) err(`${where}: failed needs a valid reason`);
    if (d.status === 'cancelled' && !CANCEL_REASONS.includes(d.reason)) err(`${where}: cancelled needs a valid reason`);
  }
  if (type === 'voice.state' && (d.state === 'needs_confirm') !== (typeof d.approvalId === 'string')) {
    err(`${where}: voice.state approvalId must be a string only with needs_confirm`);
  }
  if (type === 'approval.requested') {
    if (Array.isArray(d.remaining)) for (const r of d.remaining) if (!STEP_ENUM.includes(r)) err(`${where}: remaining "${r}" not an ApprovalStep`);
    if (d.kind === 'tap_count' && !d.dryRun) err(`${where}: tap_count needs dryRun`);
    if (d.preview && !PREVIEW_KINDS.includes(d.preview.kind)) err(`${where}: preview.kind "${d.preview.kind}" invalid`);
  }
  if (type === 'approval.resolved' && ['expired', 'cancelled'].includes(d.status) && (d.method !== null || d.deviceId !== null)) {
    err(`${where}: expired/cancelled needs method and deviceId null`);
  }
  if (type === 'plan.proposed' && Array.isArray(d.steps)) {
    d.steps.forEach((s, i) => PLAN_STEP.forEach((f) => { if (!has(s, f)) err(`${where}: plan step ${i} missing "${f}"`); }));
  }
  if (type === 'tool.call' && (d.phase === 'decided' || d.phase === 'denied') && d.decision) {
    for (const f of ['outcome', 'rule', 'approvalId']) if (!has(d.decision, f)) err(`${where}: decision missing "${f}"`);
  }
  for (const f of ['seq', 'ts', 'v', 'runId']) if (has(d, f)) err(`${where}: fixtures must not hard-code "${f}"`);
}

function checkStep(step, where, branches, err, covered) {
  if (step === null || typeof step !== 'object') return err(`${where}: step must be an object`);
  if (has(step, 'clientDrop')) {
    const c = step.clientDrop;
    if (!Number.isInteger(c?.afterSeq) || !Number.isInteger(c?.reconnectAfterMs)) err(`${where}: clientDrop needs integer afterSeq and reconnectAfterMs`);
    return;
  }
  if (has(step, 'waitFor')) {
    if (!WAIT_KINDS.includes(step.waitFor)) err(`${where}: waitFor "${step.waitFor}" unknown`);
    if (step.waitFor === 'approval.decision' && typeof step.approvalId !== 'string') err(`${where}: waitFor approval.decision needs approvalId`);
    for (const k of ['onApprove', 'onDeny', 'onTimeout', 'onStop']) {
      if (!has(step, k)) continue;
      const v = step[k];
      if (v === 'continue') continue;
      const m = /^branch:(.+)$/.exec(String(v));
      if (!m) err(`${where}: ${k} must be "continue" or "branch:<name>"`);
      else if (!has(branches, m[1])) err(`${where}: ${k} references missing branch "${m[1]}"`);
    }
    if (has(step, 'onTimeout') && !Number.isInteger(step.onTimeoutMs)) err(`${where}: onTimeout needs integer onTimeoutMs`);
    return;
  }
  if (!Number.isInteger(step.afterMs) || step.afterMs < 0) err(`${where}: afterMs must be an integer >= 0`);
  const e = step.event;
  if (!e || typeof e.type !== 'string') return err(`${where}: event.type missing`);
  if (!EVENT_TYPES.includes(e.type)) return err(`${where}: unknown event type "${e.type}"`);
  covered.add(e.type);
  checkData(e.type, e.data, where, err);
}

// resolveRef(path) returns parsed JSON or throws. Returns { errors, covered }.
export function validateScenario(scn, resolveRef, label = 'scenario') {
  const errors = [];
  const covered = new Set();
  const err = (m) => errors.push(`${label}: ${m}`);
  if (scn === null || typeof scn !== 'object') return { errors: [`${label}: not an object`], covered };
  for (const k of ['name', 'description', 'request', 'response', 'timeline']) if (!has(scn, k)) err(`missing top-level "${k}"`);
  if (scn.contractVersion !== 1) err('contractVersion must be 1');
  if (label !== 'scenario' && has(scn, 'name') && scn.name !== label) err(`name "${scn.name}" must equal file name`);
  if (scn.request && (!scn.request.method || !scn.request.path)) err('request needs method and path');
  if (scn.response && !Number.isInteger(scn.response.status)) err('response.status must be an integer');
  if (!Array.isArray(scn.timeline)) { err('timeline must be an array'); return { errors, covered }; }
  const branches = scn.branches ?? {};
  const expand = (steps, where) => (steps ?? []).map((s, i) => {
    if (s?.event?.data && has(s.event.data, '$ref')) {
      try {
        return { ...s, event: { ...s.event, data: resolveRef(s.event.data.$ref) } };
      } catch (e) {
        err(`${where}[${i}]: $ref "${s.event.data.$ref}" not found (${e.message})`);
        return { _bad: true };
      }
    }
    return s;
  });
  const tl = expand(scn.timeline, 'timeline');
  const br = Object.fromEntries(Object.entries(branches).map(([k, v]) => [k, expand(v, `branches.${k}`)]));
  const paths = [['timeline', tl], ...Object.entries(br).map(([k, v]) => [`branches.${k}`, v])];
  for (const [name, steps] of paths) {
    steps.forEach((s, i) => { if (!s._bad) checkStep(s, `${name}[${i}]`, branches, err, covered); });
    steps.forEach((s, i) => {
      if (s.waitFor === 'approval.decision' && steps[i + 1]?.event && steps[i + 1].event.type !== 'approval.resolved') {
        err(`${name}: event after an approval wait must be approval.resolved`);
      }
    });
    const runs = steps.filter((s) => s.event?.type === 'run.status');
    const branchesOut = name === 'timeline' && steps.some((s) => s.waitFor && ['onApprove', 'onDeny', 'onTimeout', 'onStop'].some((k) => has(s, k) && s[k] !== 'continue'));
    const last = runs[runs.length - 1];
    if (runs.length && !['succeeded', 'failed', 'cancelled'].includes(last.event.data?.status) && !branchesOut) {
      err(`${name}: last run.status must be terminal`);
    }
  }
  const dropAt = tl.findIndex((s) => has(s, 'clientDrop'));
  if (dropAt >= 0 && tl.slice(0, dropAt).filter((s) => s.event).length !== tl[dropAt].clientDrop.afterSeq) {
    err('clientDrop.afterSeq must equal the number of events before it');
  }
  return { errors, covered };
}

export function validateDir(dir) {
  const errors = [];
  const covered = new Set();
  const files = readdirSync(dir).filter((f) => f.endsWith('.json')).sort();
  const resolveRef = (p) => {
    const full = resolve(dir, p);
    if (!full.startsWith(resolve(dir))) throw new Error('ref escapes scenarios dir');
    return JSON.parse(readFileSync(full, 'utf8'));
  };
  for (const f of files) {
    const label = f.replace(/\.json$/, '');
    let scn;
    try { scn = JSON.parse(readFileSync(join(dir, f), 'utf8')); } catch (e) { errors.push(`${label}: invalid JSON (${e.message})`); continue; }
    const r = validateScenario(scn, resolveRef, label);
    errors.push(...r.errors);
    r.covered.forEach((t) => covered.add(t));
  }
  const partsDir = join(dir, 'parts');
  if (existsSync(partsDir)) {
    for (const f of readdirSync(partsDir)) {
      try { JSON.parse(readFileSync(join(partsDir, f), 'utf8')); } catch (e) { errors.push(`parts/${f}: invalid JSON (${e.message})`); }
    }
  }
  for (const t of EVENT_TYPES) if (!covered.has(t)) errors.push(`coverage: no fixture contains event type "${t}"`);
  return { errors, covered, count: files.length };
}

if (process.argv[1] && import.meta.url === pathToFileURL(process.argv[1]).href) {
  const dir = process.argv[2] ?? join(dirname(fileURLToPath(import.meta.url)), '..', 'fixtures', 'scenarios');
  const { errors, covered, count } = validateDir(dir);
  if (errors.length) {
    console.error(errors.join('\n'));
    console.error(`FAIL: ${errors.length} problem(s) in ${count} scenario(s)`);
    process.exit(1);
  }
  console.log(`OK: ${count} scenarios, ${covered.size}/${EVENT_TYPES.length} event types covered`);
}
