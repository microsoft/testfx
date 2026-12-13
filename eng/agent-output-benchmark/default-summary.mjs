import fs from 'node:fs';
import path from 'node:path';
import assert from 'node:assert/strict';
import { createHash } from 'node:crypto';
import { measureNative } from './telemetry.mjs';

const scratch = path.resolve(process.argv[2]);
const resultDir = path.resolve(process.argv[3]);
const manifest = JSON.parse(fs.readFileSync(path.join(scratch, 'manifest.json'), 'utf8'));
const run = JSON.parse(fs.readFileSync(path.join(resultDir, 'run.json'), 'utf8'));
const readLines = file => fs.existsSync(file) ? fs.readFileSync(file, 'utf8').trim().split('\n').filter(Boolean).map(JSON.parse) : [];
const trials = readLines(path.join(resultDir, 'results.jsonl'));
const key = r => `${r.repeat}/${r.scenario}/${r.arm}`;
assert.equal(new Set(trials.map(key)).size, trials.length);
assert.deepEqual(trials.map(key).sort(), manifest.jobs.map(key).sort(), 'Exact trial membership');
const sha = file => createHash('sha256').update(fs.readFileSync(file)).digest('hex');
const sum = (arr, f) => arr.reduce((n, x) => n + f(x), 0);
const models = new Set();
const checks = [];
for (const trial of trials) {
  const job = manifest.jobs.find(x => key(x) === key(trial));
  assert.deepEqual(fs.readdirSync(job.corpus).sort(), ['observe.mjs', 'process.json', 'stderr.txt', 'stdout.txt']);
  for (const file of fs.readdirSync(job.corpus))
    assert.equal(sha(path.join(job.corpus, file)), sha(path.join(trial.workspacePath, file)), `Immutable ${key(trial)} ${file}`);
  const reads = readLines(path.join(trial.workspacePath, 'retrievals.jsonl'));
  const events = readLines(path.join(trial.workspacePath, 'raw-sdk-events.jsonl'));
  const seen = new Set();
  const unique = events.filter(e => { if (seen.has(e.id)) return false; seen.add(e.id); return true; });
  const toolEvents = unique.filter(e => e.type === 'tool.execution_start').map(e => ({
    tool: e.data.toolName, callId: e.data.toolCallId, args: e.data.arguments,
  }));
  const truncated = unique.filter(e => {
    const m = e.data?.toolTelemetry?.metrics;
    return e.type === 'tool.execution_complete' && m?.resultLength > m?.resultForLlmLength;
  }).length;
  let metric = null;
  let metricError = null;
  try { metric = measureNative(events, { comparisonReads: true }); } catch (error) { metricError = String(error); }
  if (trial.trajectory?.metadata?.model) models.add(trial.trajectory.metadata.model);
  const sourceReferences = toolEvents.filter(e => /fixture\.cs|project\.assets\.json|oracle|report\.trx|details\.bin|lookup\.json/i
    .test(JSON.stringify(e.args)));
  checks.push({ trial: key(trial), immutableEvidence: true, firstHelperRead: reads[0]?.command ?? null,
    providerReconciled: metric?.reconciledToShutdown ?? false, metricError,
    suspiciousSourceOrLedgerReferences: sourceReferences, observedNativeTruncations: truncated });
  trial.measurement = metric;
  trial.toolEvents = toolEvents;
  trial.helperReads = reads.length;
  trial.clippedReads = reads.filter(r => r.clipped).length;
  trial.helperBytes = sum(reads, r => r.observedBytes);
}
const summaries = manifest.arms.map(arm => {
  const rows = trials.filter(r => r.arm === arm);
  const jobs = manifest.jobs.filter(j => j.arm === arm);
  const measures = rows.map(r => r.measurement);
  const complete = measures.length === 4 && measures.every(Boolean);
  const metric = f => complete && measures.every(m => f(m) != null) ? sum(measures, f) : null;
  return {
    arm, attempted: rows.length, graded: rows.filter(r => r.correctnessExecuted).length,
    correct: rows.filter(r => r.correct).length,
    failed: rows.filter(r => r.correctnessExecuted && !r.correct).length,
    infrastructureErrors: rows.filter(r => r.status === 'error').length,
    input: metric(m => m.tokenUsage.inputTokens), output: metric(m => m.tokenUsage.outputTokens),
    cacheRead: metric(m => m.tokenUsage.cacheReadTokens), cacheWrite: metric(m => m.tokenUsage.cacheWriteTokens),
    turns: metric(m => m.turnCount), toolCalls: metric(m => m.toolCallCount),
    toolReadCalls: metric(m => m.toolReadCalls), helperReads: sum(rows, r => r.helperReads),
    clippedReads: sum(rows, r => r.clippedReads), helperBytes: sum(rows, r => r.helperBytes),
    nanoAiu: metric(m => m.billing?.totalNanoAiu), premiumRequestCost: metric(m => m.billing?.totalPremiumRequestCost),
    currencyCost: null, providerReconciled: measures.filter(m => m?.reconciledToShutdown).length,
    duplicateEventDeliveries: metric(m => m.duplicateEventDeliveries),
    stdoutBytes: sum(jobs, j => j.stdoutBytes), stderrBytes: sum(jobs, j => j.stderrBytes),
    processMs: sum(jobs, j => j.processMs),
    harnessMetadataBytes: sum(jobs, j => fs.statSync(path.join(j.corpus, 'process.json')).size),
    observerBytes: sum(jobs, j => fs.statSync(path.join(j.corpus, 'observe.mjs')).size),
    loadedBinaryMetadataBytes: sum(jobs, j => fs.statSync(path.join(j.capture, 'loaded-binaries.json')).size),
  };
});
const baseline = summaries.find(x => x.arm === 'vstest');
for (const s of summaries) {
  s.totalTokens = s.input == null || s.output == null ? null : s.input + s.output;
  s.deltaPct = s.totalTokens != null && baseline.input != null && baseline.output != null
    ? 100 * (s.totalTokens / (baseline.input + baseline.output) - 1) : null;
}
const matchedCorrectKeys = [...new Set(trials.map(t => `${t.repeat}/${t.scenario}`))].filter(task =>
  manifest.arms.every(arm => trials.some(t => `${t.repeat}/${t.scenario}` === task && t.arm === arm && t.correct && t.measurement)));
const matchedCorrect = manifest.arms.map(arm => {
  const rows = trials.filter(t => t.arm === arm && matchedCorrectKeys.includes(`${t.repeat}/${t.scenario}`));
  return { arm, tasks: rows.length, input: sum(rows, t => t.measurement.tokenUsage.inputTokens),
    output: sum(rows, t => t.measurement.tokenUsage.outputTokens) };
});
const output = {
  run, models: [...models], summaries, matchedCorrectKeys, matchedCorrect, checks, infrastructureCaptures: manifest.infrastructure,
  measurementComplete: !run.shutdownError && checks.every(x => x.providerReconciled && x.firstHelperRead === 'initial'),
  limitations: [
    'Two repeats per scenario and arm; diagnosis only and not statistically significant.',
    'The 12,000-byte initial cap is imposed by the harness, not a measured native tool limit.',
    'All agent workspaces have full original stdout/stderr and the same harness-recorded process exit; no source, index, report or ledger.',
    'Default direct MTP and SDK MTP are different launches and reporting owners; do not infer direct-host exit from SDK exit.',
    'VSTest and SDK commands include --no-build, which avoids rebuilding but does not customize the test logger.',
    'Read counts recognize observed read tools and shell operations, not arbitrary opaque file I/O.',
    'Cache counts overlap input; provider nanoAIU is not USD. Timings are process wall times with different launch mechanisms.',
    'No real retries, zero-test, crash, cancellation or multi-module cases were measured.',
  ],
};
fs.writeFileSync(path.join(resultDir, 'summary.json'), JSON.stringify(output, null, 2));
fs.writeFileSync(path.join(resultDir, 'measured-trials.json'), JSON.stringify(trials, null, 2));
const text = [
  '# Default VSTest and MTP comparison',
  '',
  `Trials: ${trials.length}; observed peak concurrency: ${run.observedPeakConcurrency}; models: ${[...models].join(', ') || 'unavailable'}.`,
  '',
  '| Arm | Correct/graded | Infra | Input | Output | Cache read | Cache write | Read calls | Tool calls | Turns | NanoAIU | Raw stdout | Raw stderr | Process ms |',
  '| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |',
  ...summaries.map(s => `| ${s.arm} | ${s.correct}/${s.graded} | ${s.infrastructureErrors} | ${s.input ?? 'N/A'} | ${s.output ?? 'N/A'} | ${s.cacheRead ?? 'N/A'} | ${s.cacheWrite ?? 'N/A'} | ${s.toolReadCalls ?? 'N/A'} | ${s.toolCalls ?? 'N/A'} | ${s.turns ?? 'N/A'} | ${s.nanoAiu ?? 'N/A'} | ${s.stdoutBytes} | ${s.stderrBytes} | ${s.processMs.toFixed(1)} |`),
  '', '## Limitations', ...output.limitations.map(x => `- ${x}`),
];
fs.writeFileSync(path.join(resultDir, 'summary.md'), text.join('\n') + '\n');
console.log(text.join('\n'));
