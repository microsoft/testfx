import fs from 'node:fs';
import path from 'node:path';
import { arms } from './view.mjs';
import { measureNative } from './telemetry.mjs';
import { validateTrialSet } from './trial-set.mjs';

const [scratchArg, mode, resultDirArg] = process.argv.slice(2);
const scratch = path.resolve(scratchArg);
const resultDir = path.resolve(resultDirArg);
const readLines = file => fs.existsSync(file)
  ? fs.readFileSync(file, 'utf8').trim().split('\n').filter(Boolean).map(line => JSON.parse(line)) : [];
const producer = JSON.parse(fs.readFileSync(path.join(scratch, `producer-${mode}.json`), 'utf8'));
const manifest = JSON.parse(fs.readFileSync(path.join(scratch, `manifest-${mode}.json`), 'utf8'));
const trials = readLines(path.join(resultDir, 'results.jsonl'));
const run = JSON.parse(fs.readFileSync(path.join(resultDir, 'run.json'), 'utf8'));
validateTrialSet(manifest, trials);
const models = new Set();
const summaries = [];
for (let arm = 1; arm <= 10; arm++) {
  const rows = trials.filter(t => t.arm === arm);
  const metrics = rows.map(r => measureNative(readLines(path.join(r.workspacePath, 'raw-sdk-events.jsonl')))).filter(Boolean);
  const billing = metrics.map(m => m.billing).filter(Boolean);
  const reads = rows.flatMap(r => readLines(path.join(r.workspacePath, 'retrievals.jsonl')));
  const sum = (items, select) => items.reduce((total, item) => total + select(item), 0);
  const availableSum = select => rows.length && metrics.length === rows.length && metrics.every(m => select(m) != null)
    ? sum(metrics, select) : null;
  for (const r of rows) if (r.trajectory?.metadata?.model) models.add(r.trajectory.metadata.model);
  const producers = producer.filter(p => p.arm === arm);
  const sourceTimes = producers.map(p => arm === 2
    ? manifest.provenance?.runs?.find(r => r.case === p.scenario)?.minimalElapsedMs
    : p.sourceElapsedMs);
  summaries.push({
    arm, name: arms[arm - 1], attempted: rows.length,
    correctnessExecuted: rows.filter(r => r.correctnessExecuted).length,
    passed: rows.filter(r => r.correct).length,
    failed: rows.filter(r => r.correctnessExecuted && !r.correct).length,
    infrastructureErrors: rows.filter(r => r.status === 'error').length,
    timeouts: rows.filter(r => /timeout|timed out/i.test(r.error ?? '')).length,
    tokenMetricTrials: metrics.length,
    inputTokens: availableSum(m => m.tokenUsage.inputTokens),
    outputTokens: availableSum(m => m.tokenUsage.outputTokens),
    totalReportedTokens: availableSum(m => m.tokenUsage.inputTokens + m.tokenUsage.outputTokens),
    cacheReadTokens: availableSum(m => m.tokenUsage.cacheReadTokens),
    cacheWriteTokens: availableSum(m => m.tokenUsage.cacheWriteTokens),
    modelCalls: availableSum(m => m.tokenUsage.callCount),
    modelTurns: availableSum(m => m.turnCount),
    toolCalls: availableSum(m => m.toolCallCount),
    toolReadCalls: availableSum(m => m.toolReadCalls),
    duplicateNativeDeliveries: availableSum(m => m.duplicateEventDeliveries),
    providerReconciledTrials: metrics.filter(m => m.reconciledToShutdown).length,
    helperReads: metrics.length ? reads.length : null,
    observedHelperBytes: metrics.length ? sum(reads, r => r.observedBytes) : null,
    clippedHelperReads: metrics.length ? reads.filter(r => r.clipped).length : null,
    providerCostCurrency: null, providerCostCurrencyAvailability: 'Not exposed by executor',
    billingTrials: billing.length,
    providerNanoAiu: rows.length && billing.length === rows.length && billing.every(b => b.totalNanoAiu != null)
      ? sum(billing, b => b.totalNanoAiu) : null,
    providerPremiumRequestCost: rows.length && billing.length === rows.length && billing.every(b => b.totalPremiumRequestCost != null)
      ? sum(billing, b => b.totalPremiumRequestCost) : null,
    producerBytesThreeTasks: sum(producers, p => p.emittedBytes),
    projectionMsThreeTasks: sum(producers, p => p.projectionElapsedMs),
    sourceProcessMsThreeTasks: sourceTimes.every(t => t != null)
      ? sourceTimes.reduce((total, ms) => total + ms, 0) : null,
    elapsedTrialMs: sum(rows, r => r.elapsedMs),
  });
}
for (const summary of summaries) {
  const baseline = summaries[0];
  summary.unchangedCorrectness = summary.passed === baseline.passed
    && summary.correctnessExecuted === baseline.correctnessExecuted
    && summary.infrastructureErrors === baseline.infrastructureErrors;
  summary.totalTokenDeltaPct = summary.totalReportedTokens != null && baseline.totalReportedTokens > 0
    ? 100 * (summary.totalReportedTokens / baseline.totalReportedTokens - 1) : null;
}
const result = {
  sourceSha: manifest.provenance?.sourceSha ?? null, mode, run, manifest,
  actualModels: [...models], comparisonValid: trials.length === manifest.plannedTrials
    && run.shutdownError == null && trials.every(t => t.correctnessExecuted && t.trajectory),
  summaries,
  limitations: [
    'Diagnosis-only; no code-repair benefit measured.',
    'Initial clipping is a 12000-byte harness cap; native host-tool clipping threshold is not calibrated.',
    'Native SDK-rendered terminal, multi-module and multi-TFM real runs are not validated.',
    'Edge status/escaping partitions are self-tested synthetically; three main tasks do not exhaust them.',
    'Input tokens are provider-reported aggregate input, including cache; cache fields overlap input, do not add them.',
    'Tool reads count observed read-tool calls and shell commands containing explicit read operations; arbitrary shell file I/O cannot be inferred.',
    'Producer time is a single projection sample; not an agent-efficiency ranking or statistically significant timing benchmark.',
    'CTRF is the real report lineage used to build a harness identity ledger; this is not a new shipping protocol.',
    'All arms share a strong harness-generated ledger fallback; this is not an unmodified out-of-box baseline workflow.',
    'Fixed admission order and two repetitions do not control all cache/scheduling effects or establish statistical significance.',
    'Installed SDK delivered native event IDs repeatedly under shared-client concurrency; metrics are deduplicated by native event ID and reconciled to shutdown accounting, not divided by an assumed factor. Original adapter metrics and raw deliveries remain in traces.',
    ...(mode === 'synthetic' ? ['Synthetic fallback corpus: not real MTP/MSTest calibration.'] : []),
  ],
};
fs.writeFileSync(path.join(resultDir, 'summary.json'), JSON.stringify(result, null, 2));
const text = [
  `# ${mode} ten-arm local experiment`,
  '',
  `Trials: ${trials.length}/${manifest.plannedTrials}; models observed: ${[...models].join(', ') || 'unavailable'}.`,
  '',
  '| Arm | Correct/executed | Infra | Input | Output | Cache read | Cache write | Read calls | Turns | NanoAIU | Producer bytes | Projection ms |',
  '| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |',
  ...summaries.map(s => `| ${s.arm} ${s.name} | ${s.passed}/${s.correctnessExecuted} | ${s.infrastructureErrors} | ${s.inputTokens ?? 'N/A'} | ${s.outputTokens ?? 'N/A'} | ${s.cacheReadTokens ?? 'N/A'} | ${s.cacheWriteTokens ?? 'N/A'} | ${s.toolReadCalls ?? 'N/A'} | ${s.modelTurns ?? 'N/A'} | ${s.providerNanoAiu ?? 'N/A'} | ${s.producerBytesThreeTasks} | ${s.projectionMsThreeTasks.toFixed(3)} |`),
  '', '## Limits', ...result.limitations.map(x => `- ${x}`),
];
fs.writeFileSync(path.join(resultDir, 'summary.md'), text.join('\n') + '\n');
console.log(text.join('\n'));
