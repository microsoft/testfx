import fs from 'node:fs';
import path from 'node:path';
import assert from 'node:assert/strict';
import { spawnSync } from 'node:child_process';

const scratch = path.resolve(process.argv[2]);
const original = JSON.parse(fs.readFileSync(path.join(scratch, 'manifest.json'), 'utf8'));
const here = path.dirname(import.meta.filename);
const work = fs.mkdtempSync(path.join(scratch, 'accounting-self-test-'));
const out = path.join(work, 'results');
fs.mkdirSync(out);
const arms = ['mtp-default', 'excerpts', 'combined'];
const jobs = original.jobs.filter(j => j.repeat === 1 && j.scenario === 'rows');
assert.equal(jobs.length, arms.length);
fs.writeFileSync(path.join(work, 'manifest.json'), JSON.stringify({
  arms, scenarios: ['rows'], repeats: 1, jobs, sourceSha: original.sourceSha, sdk: original.sdk,
}));
const trials = [];
for (const [index, arm] of arms.entries()) {
  const job = jobs.find(j => j.arm === arm);
  const workspacePath = path.join(out, arm);
  fs.cpSync(job.corpus, workspacePath, { recursive: true });
  fs.writeFileSync(path.join(workspacePath, 'retrievals.jsonl'),
    JSON.stringify({ command: 'initial', observedBytes: 123, clipped: false }) + '\n');
  const input = [100, 60, 90][index];
  const output = 10;
  const usage = { id: 'usage', type: 'assistant.usage', data: {
    inputTokens: input, outputTokens: output, cacheReadTokens: 30, cacheWriteTokens: 20,
  } };
  const events = [
    { id: 'tool', type: 'tool.execution_start',
      data: { toolName: 'powershell', toolCallId: 'c', arguments: { command: 'node observe.mjs initial' } } },
    { id: 'ellipsis', type: 'tool.execution_start',
      data: { toolName: 'powershell', toolCallId: 'd', arguments: { command: 'Get-Content terminal.txt | ForEach-Object { " ...[len] ..." }' } } },
    usage, usage,
    { id: 'shutdown', type: 'session.shutdown', data: { accountingSnapshot: {
      tokenDetails: { input: { tokenCount: input - 50 }, cache_read: { tokenCount: 30 },
        cache_write: { tokenCount: 20 }, output: { tokenCount: output } },
      totalNanoAiu: 1000, totalPremiumRequestCost: 1,
    } } },
  ];
  fs.writeFileSync(path.join(workspacePath, 'raw-sdk-events.jsonl'), events.map(JSON.stringify).join('\n') + '\n');
  trials.push({ arm, scenario: 'rows', repeat: 1, workspacePath, correctnessExecuted: true,
    correct: arm !== 'combined', status: arm === 'combined' ? 'failed' : 'passed',
    trajectory: { metadata: { model: 'synthetic-not-an-evaluator-run' } } });
}
const resultsFile = path.join(out, 'results.jsonl');
const writeTrials = list => fs.writeFileSync(resultsFile, list.map(JSON.stringify).join('\n') + '\n');
writeTrials(trials);
fs.writeFileSync(path.join(out, 'run.json'), JSON.stringify({
  planned: 3, attempted: 3, observedPeakConcurrency: 1, shutdownError: null,
}));
const summarize = () => spawnSync(process.execPath, [path.join(here, 'sourcefree-summary.mjs'), work, out],
  { encoding: 'utf8' });
let result = summarize();
assert.equal(result.status, 0, result.stderr);
let summary = JSON.parse(fs.readFileSync(path.join(out, 'summary.json'), 'utf8'));
assert.deepEqual(summary.summaries.map(x => x.totalTokens), [110, 70, 100]);
assert.deepEqual(summary.summaries.map(x => x.correct), [1, 1, 0]);
assert.ok(summary.summaries.every(x => x.providerReconciled === 1 && x.duplicateEventDeliveries === 1));
assert.equal(summary.pairs[0].combinedMinusExcerpt, 30);
assert.equal(summary.measurementComplete, true);
assert.ok(summary.checks.every(x => x.suspiciousSourceOrParentReferences.length === 0));
console.log('PASS unique-provider-accounting-and-failed-trial-retention');

const sourceProbe = path.join(trials[0].workspacePath, 'raw-sdk-events.jsonl');
const originalEvents = fs.readFileSync(sourceProbe, 'utf8');
const sourceRead = { id: 'source', type: 'tool.execution_start',
  data: { toolName: 'powershell', toolCallId: 'source', arguments: { command: 'Get-Content ..\\Fixture.cs' } } };
fs.appendFileSync(sourceProbe, JSON.stringify(sourceRead) + '\n');
result = summarize();
assert.equal(result.status, 0, result.stderr);
summary = JSON.parse(fs.readFileSync(path.join(out, 'summary.json'), 'utf8'));
assert.equal(summary.checks.find(x => x.trial.endsWith('/mtp-default')).suspiciousSourceOrParentReferences.length, 1);
fs.writeFileSync(sourceProbe, originalEvents);
console.log('PASS source-access-detected-without-ellipsis-false-positive');

const target = path.join(trials[2].workspacePath, 'terminal.txt');
fs.appendFileSync(target, '\nmutation');
result = summarize();
assert.notEqual(result.status, 0);
assert.match(result.stderr, /Immutable/);
fs.copyFileSync(path.join(jobs.find(j => j.arm === 'combined').corpus, 'terminal.txt'), target);
console.log('PASS modified-evidence-rejected');

writeTrials(trials.slice(0, 2));
result = summarize();
assert.notEqual(result.status, 0);
writeTrials(trials);
console.log('PASS missing-trial-rejected');

const eventsFile = path.join(trials[1].workspacePath, 'raw-sdk-events.jsonl');
const events = fs.readFileSync(eventsFile, 'utf8').trim().split('\n').map(JSON.parse);
fs.writeFileSync(eventsFile, events.filter(x => x.type !== 'session.shutdown').map(JSON.stringify).join('\n') + '\n');
result = summarize();
assert.equal(result.status, 0, result.stderr);
summary = JSON.parse(fs.readFileSync(path.join(out, 'summary.json'), 'utf8'));
assert.equal(summary.measurementComplete, false);
assert.equal(summary.checks.find(x => x.trial.endsWith('/excerpts')).providerReconciled, false);
console.log('PASS missing-shutdown-marked-incomplete');
fs.rmSync(work, { recursive: true });
