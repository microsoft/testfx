import fs from 'node:fs';
import path from 'node:path';
import assert from 'node:assert/strict';
import { createHash } from 'node:crypto';
import { measureNative } from './telemetry.mjs';

const scratch = path.resolve(process.argv[2]);
const resultDir = path.resolve(process.argv[3]);
const manifest = JSON.parse(fs.readFileSync(path.join(scratch, 'comparison-manifest.json'), 'utf8'));
const run = JSON.parse(fs.readFileSync(path.join(resultDir, 'run.json'), 'utf8'));
const lines = file => fs.existsSync(file) ? fs.readFileSync(file, 'utf8').trim().split('\n').filter(Boolean).map(JSON.parse) : [];
const trials = lines(path.join(resultDir, 'results.jsonl'));
const key = r => `${r.repeat}/${r.scenario}/${r.arm}`;
assert.equal(new Set(trials.map(key)).size, trials.length);
assert.deepEqual(trials.map(key).sort(), manifest.jobs.map(key).sort(), 'Exact independent trial membership');
const sha = file => createHash('sha256').update(fs.readFileSync(file)).digest('hex');
const sum = (arr, f) => arr.reduce((n, x) => n + f(x), 0);
const models = new Set();
const checks = [];
for (const trial of trials) {
  const job = manifest.jobs.find(x => key(x) === key(trial));
  for (const file of fs.readdirSync(job.corpus)) {
    assert.equal(sha(path.join(job.corpus, file)), sha(path.join(trial.workspacePath, file)), `Immutable ${key(trial)} ${file}`);
  }
  const reads = lines(path.join(trial.workspacePath, 'retrievals.jsonl'));
  const events = lines(path.join(trial.workspacePath, 'raw-sdk-events.jsonl'));
  const seen = new Set();
  const toolEvents = events.filter(e => {
    if (e.type !== 'tool.execution_start' || seen.has(e.id)) return false;
    seen.add(e.id);
    return true;
  });
  const commands = toolEvents.map(e => ({
    tool: e.data.toolName, callId: e.data.toolCallId,
    args: e.data.arguments,
  }));
  const references = target => commands.filter(c =>
    JSON.stringify(c.args).toLowerCase().includes(target.toLowerCase())).length;
  let metric = null;
  let metricError = null;
  try { metric = measureNative(events, { comparisonReads: true }); } catch (error) { metricError = String(error); }
  if (trial.trajectory?.metadata?.model) models.add(trial.trajectory.metadata.model);
  checks.push({ trial: key(trial), immutableEvidence: true, firstHelperRead: reads[0]?.command ?? null,
    providerReconciled: metric?.reconciledToShutdown ?? false, metricError });
  trial.measurement = metric;
  trial.toolEvents = commands;
  trial.evidenceReads = {
    source: references('Fixture.cs'), terminal: references('terminal.txt'), report: references('report.trx'),
    details: references('details.bin'), helperDetail: references('observe.mjs detail'),
  };
  trial.helperReads = reads.length;
  trial.clippedReads = reads.filter(r => r.clipped).length;
  trial.observedHelperBytes = sum(reads, r => r.observedBytes);
}
const summaries = manifest.arms.map(arm => {
  const rows = trials.filter(r => r.arm === arm);
  const jobs = manifest.jobs.filter(j => j.arm === arm);
  const measures = rows.map(r => r.measurement);
  const complete = measures.length === 4 && measures.every(Boolean);
  const metric = f => complete && measures.every(m => f(m) != null) ? sum(measures, f) : null;
  const extras = Object.fromEntries(['loaded-binaries.json', 'process.json', 'Fixture.cs', 'observe.mjs', 'arm.txt']
    .map(file => [file, sum(jobs, job => fs.statSync(path.join(
      file === 'loaded-binaries.json' ? job.capture : job.corpus, file)).size)]));
  const diagnosticBytes = sum(jobs, j => j.totalDiagnosticBytes);
  return {
    arm, attempted: rows.length, correct: rows.filter(r => r.correct).length,
    graded: rows.filter(r => r.correctnessExecuted).length,
    errors: rows.filter(r => r.status === 'error').length,
    input: metric(m => m.tokenUsage.inputTokens), output: metric(m => m.tokenUsage.outputTokens),
    cacheRead: metric(m => m.tokenUsage.cacheReadTokens), cacheWrite: metric(m => m.tokenUsage.cacheWriteTokens),
    turns: metric(m => m.turnCount), toolCalls: metric(m => m.toolCallCount),
    toolReadCalls: metric(m => m.toolReadCalls), helperReads: sum(rows, r => r.helperReads),
    clippedReads: sum(rows, r => r.clippedReads), helperObservedBytes: sum(rows, r => r.observedHelperBytes),
    nanoAiu: metric(m => m.billing?.totalNanoAiu), premiumRequestCost: metric(m => m.billing?.totalPremiumRequestCost),
    currencyCost: null, currencyCostAvailability: 'Not exposed by executor',
    providerReconciled: measures.filter(m => m?.reconciledToShutdown).length,
    duplicateEventDeliveries: metric(m => m.duplicateEventDeliveries),
    evidenceReads: Object.fromEntries(['source', 'terminal', 'report', 'details', 'helperDetail']
      .map(k => [k, sum(rows, r => r.evidenceReads[k])])),
    terminalBytes: sum(jobs, j => j.terminalBytes),
    additionalArtifacts: jobs.reduce((all, job) => {
      for (const [name, size] of Object.entries(job.artifacts)) all[name] = (all[name] ?? 0) + size;
      return all;
    }, {}),
    totalDiagnosticBytes: diagnosticBytes, additionalRecordedBytes: extras,
    totalIncludingInstrumentationAndHarness: diagnosticBytes + Object.values(extras).reduce((a, b) => a + b, 0),
    processMs: sum(jobs, j => j.processMs), projectionMs: sum(jobs, j => j.projectionMs),
  };
});
const baseline = summaries[0];
for (const row of summaries) {
  row.totalTokens = row.input == null || row.output == null ? null : row.input + row.output;
  row.deltaPct = row.totalTokens != null && baseline.input != null && baseline.output != null
    ? 100 * (row.totalTokens / (baseline.input + baseline.output) - 1) : null;
}
const output = {
  run, models: [...models], summaries, checks,
  comparisonValid: run.shutdownError == null && trials.length === 16 && trials.every(t => t.correctnessExecuted)
    && checks.every(x => x.providerReconciled && x.firstHelperRead === 'initial'),
  limitations: [
    'Two repeats per scenario and arm; no statistical significance or repair outcome claimed.',
    'The 12000-byte cap is imposed by the harness, not a measured native tool limit; full logs remain available.',
    'MTP index and diagnostic store are experimental TRX postprocessing, not a shipping feature; TRX testId is not a framework UID.',
    'The optional TRX extension is enabled only on MTP and its report bytes and runtime are included.',
    'VSTest dotnet test --no-build exit is outer process exit 1; direct MTP host exit is 2.',
    'The two scenarios have no retries; actual cancellation, crash, zero tests and multi-module cases are not measured.',
    'Read counts capture recognized read tools and shell operations, not arbitrary opaque file I/O. Fallback calls are retained in measured-trials.json.',
    'The shared fixture source directly contains the failure messages, and was consulted in multiple trials; this constrains diagnostic and retrieval conclusions.',
    'No native tool-output truncation was observed in the retained telemetry; the only demonstrated clipping is the explicit harness cap.',
    'Cache counts overlap input; provider nanoAIU is not USD. Producer timing is exploratory, including distinct host-launch mechanisms.',
  ],
};
fs.writeFileSync(path.join(resultDir, 'summary.json'), JSON.stringify(output, null, 2));
fs.writeFileSync(path.join(resultDir, 'measured-trials.json'), JSON.stringify(trials, null, 2));
const text = [
  '# Contemporaneous VSTest / MTP comparison',
  '',
  `Trials: ${trials.length}; observed peak concurrency: ${run.observedPeakConcurrency}; models: ${[...models].join(', ') || 'unavailable'}.`,
  '',
  '| Arm | Correct/graded | Infra | Input | Output | Cache read | Cache write | Read calls | Tool calls | Turns | NanoAIU | Diagnostic bytes | All bytes | Producer ms | Projection ms |',
  '| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |',
  ...summaries.map(s => `| ${s.arm} | ${s.correct}/${s.graded} | ${s.errors} | ${s.input ?? 'N/A'} | ${s.output ?? 'N/A'} | ${s.cacheRead ?? 'N/A'} | ${s.cacheWrite ?? 'N/A'} | ${s.toolReadCalls ?? 'N/A'} | ${s.toolCalls ?? 'N/A'} | ${s.turns ?? 'N/A'} | ${s.nanoAiu ?? 'N/A'} | ${s.totalDiagnosticBytes} | ${s.totalIncludingInstrumentationAndHarness} | ${s.processMs.toFixed(1)} | ${s.projectionMs.toFixed(1)} |`),
  '', '## Limitations', ...output.limitations.map(x => `- ${x}`),
];
fs.writeFileSync(path.join(resultDir, 'summary.md'), text.join('\n') + '\n');
console.log(text.join('\n'));
