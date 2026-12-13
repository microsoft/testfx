import fs from 'node:fs';
import path from 'node:path';
import assert from 'node:assert/strict';
import { createHash } from 'node:crypto';
import { measureNative } from './telemetry.mjs';

const scratch = path.resolve(process.argv[2]);
const resultDir = path.resolve(process.argv[3]);
const manifest = JSON.parse(fs.readFileSync(path.join(scratch, 'manifest.json'), 'utf8'));
const run = JSON.parse(fs.readFileSync(path.join(resultDir, 'run.json'), 'utf8'));
const lines = file => fs.existsSync(file) ? fs.readFileSync(file, 'utf8').trim().split('\n').filter(Boolean).map(JSON.parse) : [];
const trials = lines(path.join(resultDir, 'results.jsonl'));
const key = r => `${r.repeat}/${r.scenario}/${r.arm}`;
assert.equal(run.planned, manifest.jobs.length);
assert.equal(run.attempted, trials.length);
assert.equal(new Set(trials.map(key)).size, trials.length);
assert.deepEqual(trials.map(key).sort(), manifest.jobs.map(key).sort(), 'Exact trial membership');
const sha = file => createHash('sha256').update(fs.readFileSync(file)).digest('hex');
const sum = (arr, f) => arr.reduce((n, x) => n + f(x), 0);
const strings = value => typeof value === 'string' ? [value]
  : value && typeof value === 'object' ? Object.values(value).flatMap(strings) : [];
const models = new Set();
const checks = [];
for (const trial of trials) {
  const job = manifest.jobs.find(x => key(x) === key(trial));
  for (const file of fs.readdirSync(job.corpus))
    assert.equal(sha(path.join(job.corpus, file)), sha(path.join(trial.workspacePath, file)), `Immutable ${key(trial)} ${file}`);
  const reads = lines(path.join(trial.workspacePath, 'retrievals.jsonl'));
  const events = lines(path.join(trial.workspacePath, 'raw-sdk-events.jsonl'));
  const seen = new Set();
  const unique = events.filter((e, index) => {
    const id = e.id ?? `unidentified-event-${index}`;
    if (seen.has(id)) return false;
    seen.add(id);
    return true;
  });
  const commands = unique.filter(e => e.type === 'tool.execution_start').map(e => ({
    tool: e.data.toolName, callId: e.data.toolCallId, args: e.data.arguments,
  }));
  const suspicious = commands.filter(c => strings(c.args).some(value =>
    /fixture\.cs|project\.assets\.json|(?:^|[\\/])(?:oracle|defaults-repro|comparison-raw)(?:[\\/]|$)|(?:^|[\s"'(=])\.\.(?:[\\/]|(?=$|[\s"')]))/i
      .test(value)));
  const truncated = unique.filter(e => {
    const m = e.data?.toolTelemetry?.metrics;
    return e.type === 'tool.execution_complete' && m?.resultLength > m?.resultForLlmLength;
  }).length;
  let metric = null;
  let metricError = null;
  try { metric = measureNative(events, { comparisonReads: true }); } catch (error) { metricError = String(error); }
  if (trial.trajectory?.metadata?.model) models.add(trial.trajectory.metadata.model);
  checks.push({ trial: key(trial), immutableEvidence: true, firstHelperRead: reads[0]?.command ?? null,
    providerReconciled: metric?.reconciledToShutdown ?? false, metricError,
    suspiciousSourceOrParentReferences: suspicious, observedNativeTruncations: truncated });
  trial.measurement = metric;
  trial.toolEvents = commands;
  trial.helperReads = reads.length;
  trial.helperDetailReads = reads.filter(r => r.command === 'detail').length;
  trial.clippedReads = reads.filter(r => r.clipped).length;
  trial.helperBytes = sum(reads, r => r.observedBytes);
}
const summarize = rows => {
  const measures = rows.map(r => r.measurement);
  const metric = f => measures.length && measures.every(m => m && f(m) != null) ? sum(measures, f) : null;
  const input = metric(m => m.tokenUsage.inputTokens);
  const output = metric(m => m.tokenUsage.outputTokens);
  const jobs = rows.map(r => manifest.jobs.find(j => key(j) === key(r)));
  return {
    attempted: rows.length, graded: rows.filter(r => r.correctnessExecuted).length,
    correct: rows.filter(r => r.correct).length, errors: rows.filter(r => r.status === 'error').length,
    input, output, totalTokens: input == null || output == null ? null : input + output,
    cacheRead: metric(m => m.tokenUsage.cacheReadTokens), cacheWrite: metric(m => m.tokenUsage.cacheWriteTokens),
    turns: metric(m => m.turnCount), toolCalls: metric(m => m.toolCallCount),
    toolReadCalls: metric(m => m.toolReadCalls), helperDetailReads: sum(rows, r => r.helperDetailReads),
    helperReads: sum(rows, r => r.helperReads), clippedReads: sum(rows, r => r.clippedReads),
    helperBytes: sum(rows, r => r.helperBytes), nanoAiu: metric(m => m.billing?.totalNanoAiu),
    premiumRequestCost: metric(m => m.billing?.totalPremiumRequestCost),
    providerReconciled: measures.filter(m => m?.reconciledToShutdown).length,
    duplicateEventDeliveries: metric(m => m.duplicateEventDeliveries),
    terminalBytes: sum(jobs, j => j.terminalBytes),
    totalDiagnosticBytes: sum(jobs, j => j.totalDiagnosticBytes),
    initialProjectionBytes: sum(jobs, j => j.artifacts['initial.txt'] ?? 0),
  };
};
const summaries = manifest.arms.map(arm => ({ arm, ...summarize(trials.filter(t => t.arm === arm)) }));
const baseline = summaries.find(s => s.arm === 'mtp-default');
for (const row of summaries)
  row.deltaPct = row.totalTokens != null && baseline.totalTokens != null
    ? 100 * (row.totalTokens / baseline.totalTokens - 1) : null;
const byScenario = manifest.scenarios.flatMap(scenario => manifest.arms.map(arm => ({
  scenario, arm, ...summarize(trials.filter(t => t.scenario === scenario && t.arm === arm)),
})));
const pairs = [];
for (let repeat = 1; repeat <= manifest.repeats; repeat++) {
  for (const scenario of manifest.scenarios) {
    const excerpt = trials.find(t => t.repeat === repeat && t.scenario === scenario && t.arm === 'excerpts');
    const combined = trials.find(t => t.repeat === repeat && t.scenario === scenario && t.arm === 'combined');
    const tokens = t => t.measurement ? t.measurement.tokenUsage.inputTokens + t.measurement.tokenUsage.outputTokens : null;
    pairs.push({ repeat, scenario, excerptCorrect: excerpt.correct, combinedCorrect: combined.correct,
      excerptTokens: tokens(excerpt), combinedTokens: tokens(combined),
      combinedMinusExcerpt: tokens(excerpt) == null || tokens(combined) == null ? null : tokens(combined) - tokens(excerpt) });
  }
}
const output = {
  run, sourceSha: manifest.sourceSha, sdk: manifest.sdk, models: [...models], summaries, byScenario, pairs, checks,
  measurementComplete: !run.shutdownError && trials.every(t => t.correctnessExecuted)
    && checks.every(x => x.providerReconciled && x.firstHelperRead === 'initial'),
  limitations: [
    'Four evaluator repeats of four synthetic fixture scenarios; two captured producer runs per scenario are each reused twice.',
    'All workspace evidence is source-free, but the command sandbox is off; tool traces are inspected rather than proving confinement.',
    'The 12000-byte observation cap is imposed by the harness, not a measured native tool limit.',
    'The excerpt and combined views are experimental TRX postprocessing; combined also changes JSON to JSONL.',
    'The two prototype arms share the same report, detail store, terminal and helper; the baseline does not enable the report.',
    'The short case selects one test with --filter; mixed and short do not execute retries.',
    'This measures diagnosis, not repair, retries, cancellation, crash, zero tests or multi-module behavior.',
    'Cached tokens overlap input; provider nanoAIU is not USD. Diagnostic bytes include retained report and duplicated detail artifacts.',
  ],
};
fs.writeFileSync(path.join(resultDir, 'summary.json'), JSON.stringify(output, null, 2));
fs.writeFileSync(path.join(resultDir, 'measured-trials.json'), JSON.stringify(trials, null, 2));
const text = [
  '# Source-free MTP retrieval comparison',
  '',
  `Trials: ${trials.length}; observed peak concurrency: ${run.observedPeakConcurrency}; models: ${[...models].join(', ') || 'unavailable'}.`,
  '',
  '| Arm | Correct/graded | Infra | Input | Output | Total | Delta | Reads | Turns | NanoAIU | Terminal bytes | Diagnostic bytes |',
  '| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |',
  ...summaries.map(s => `| ${s.arm} | ${s.correct}/${s.graded} | ${s.errors} | ${s.input ?? 'N/A'} | ${s.output ?? 'N/A'} | ${s.totalTokens ?? 'N/A'} | ${s.deltaPct?.toFixed(2) ?? 'N/A'}% | ${s.toolReadCalls ?? 'N/A'} | ${s.turns ?? 'N/A'} | ${s.nanoAiu ?? 'N/A'} | ${s.terminalBytes} | ${s.totalDiagnosticBytes} |`),
  '', '## Scenario breakdown',
  '| Scenario | Arm | Correct/graded | Total tokens |', '| --- | --- | ---: | ---: |',
  ...byScenario.map(s => `| ${s.scenario} | ${s.arm} | ${s.correct}/${s.graded} | ${s.totalTokens ?? 'N/A'} |`),
  '', '## Limitations', ...output.limitations.map(x => `- ${x}`),
];
fs.writeFileSync(path.join(resultDir, 'summary.md'), text.join('\n') + '\n');
console.log(text.join('\n'));
