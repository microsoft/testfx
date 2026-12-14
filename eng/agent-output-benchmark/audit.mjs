import fs from 'node:fs';
import path from 'node:path';
import assert from 'node:assert/strict';
import { createHash } from 'node:crypto';
import { measureNative } from './telemetry.mjs';
import { validateTrialSet } from './trial-set.mjs';

const [scratch, resultDir] = process.argv.slice(2);
const lines = file => fs.readFileSync(file, 'utf8').trim().split('\n').filter(Boolean).map(JSON.parse);
const hash = file => createHash('sha256').update(fs.readFileSync(file)).digest('hex');
const rows = lines(path.join(resultDir, 'results.jsonl'));
const manifest = JSON.parse(fs.readFileSync(path.join(scratch, 'manifest-real.json'), 'utf8'));
validateTrialSet(manifest, rows);
const checks = [];
for (const row of rows) {
  const corpus = path.join(scratch, 'corpus-real', row.scenario);
  for (const file of fs.readdirSync(corpus)) {
    assert.equal(hash(path.join(row.workspacePath, file)), hash(path.join(corpus, file)), `Immutable trial evidence ${file}`);
  }
  assert.ok(!fs.existsSync(path.join(row.workspacePath, 'oracle-real')), 'Oracle must remain outside workspace');
  const reads = lines(path.join(row.workspacePath, 'retrievals.jsonl'));
  assert.equal(reads[0].command, 'initial', 'Every arm begins with its assigned initial view');
  const telemetry = measureNative(lines(path.join(row.workspacePath, 'raw-sdk-events.jsonl')));
  assert.equal(telemetry.reconciledToShutdown, true);
  assert.equal(row.correct, true);
  checks.push({ arm: row.arm, scenario: row.scenario, repeat: row.repeat,
    immutableEvidence: true, exactDiagnosis: true, providerReconciled: true });
}
const timeline = rows.flatMap(row => [
  { time: Date.parse(row.trajectory.metadata.startedAt), delta: 1 },
  { time: Date.parse(row.trajectory.metadata.completedAt), delta: -1 },
]).sort((a, b) => a.time - b.time || a.delta - b.delta);
let active = 0;
let peak = 0;
for (const point of timeline) { active += point.delta; peak = Math.max(peak, active); }
assert.equal(peak, 10, 'Ten concurrent trials actually executed');
assert.equal(active, 0);
const result = { trials: rows.length, checks, observedPeakConcurrency: peak, passed: true };
fs.writeFileSync(path.join(resultDir, 'audit.json'), JSON.stringify(result, null, 2));
console.log(`PASS immutable-evidence-and-provider-accounting: ${rows.length}/${manifest.plannedTrials}; observed peak concurrency=${peak}`);
