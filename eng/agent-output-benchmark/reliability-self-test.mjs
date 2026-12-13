import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { spawnSync } from 'node:child_process';
import { validateTrialSet } from './trial-set.mjs';

const scratch = path.resolve(process.argv[2]);
fs.mkdirSync(scratch, { recursive: false });
const here = path.dirname(fileURLToPath(import.meta.url));
const write = (file, value) => fs.writeFileSync(file, JSON.stringify(value));
const invoke = (file, args) => spawnSync(process.execPath, [path.join(here, file), ...args],
  { encoding: 'utf8' });
const tests = [];
function test(name, fn) { fn(); tests.push(name); console.log(`PASS ${name}`); }
const manifest = { repeats: 2, scenarios: ['case'], plannedTrials: 20,
  provenance: { sourceSha: 'recorded-test-fixture-revision' } };
const trials = Array.from({ length: 20 }, (_, i) => ({
  arm: Math.floor(i / 2) + 1, scenario: 'case', repeat: i % 2 + 1,
  workspacePath: scratch, correctnessExecuted: true, correct: true, status: 'passed',
  elapsedMs: 1, trajectory: { metadata: {} },
}));
const resultsFile = path.join(scratch, 'results.jsonl');
const saveTrials = rows => fs.writeFileSync(resultsFile, rows.map(r => JSON.stringify(r)).join('\n'));
write(path.join(scratch, 'producer-real.json'), []);
write(path.join(scratch, 'manifest-real.json'), manifest);
write(path.join(scratch, 'run.json'), {});
saveTrials(trials);
test('exact-trial-set-accepts-reordering', () => validateTrialSet(manifest, [...trials].reverse()));
for (const [name, rows, error] of [
  ['duplicate-cannot-replace-missing-tuple', [trials[1], ...trials.slice(1)], /Duplicate trial tuple/],
  ['missing-trial-tuple-rejected', trials.slice(1), /Missing trial tuples/],
  ['unexpected-trial-tuple-rejected', [{ ...trials[0], scenario: 'other' }, ...trials.slice(1)],
    /Unexpected trial tuple/],
]) {
  test(name, () => {
    assert.throws(() => validateTrialSet(manifest, rows), error);
    saveTrials(rows);
    for (const script of ['summarize.mjs', 'audit.mjs']) {
      const result = invoke(script, script === 'summarize.mjs'
        ? [scratch, 'real', scratch] : [scratch, scratch]);
      assert.equal(result.status, 1, result.stdout + result.stderr);
      assert.match(result.stderr, error);
    }
  });
}
saveTrials(trials);
test('summary-source-sha-is-recorded-or-unknown', () => {
  for (const provenance of [manifest.provenance, {}]) {
    write(path.join(scratch, 'manifest-real.json'), { ...manifest, provenance });
    const result = invoke('summarize.mjs', [scratch, 'real', scratch]);
    assert.equal(result.status, 0, result.stderr);
    const summary = JSON.parse(fs.readFileSync(path.join(scratch, 'summary.json'), 'utf8'));
    assert.equal(summary.sourceSha, provenance.sourceSha ?? null);
    assert.equal(summary.comparisonValid, true);
  }
});
test('shutdown-error-invalidates-comparison', () => {
  for (const shutdownError of ['forced test error', '']) {
    write(path.join(scratch, 'run.json'), { shutdownError });
    assert.equal(invoke('summarize.mjs', [scratch, 'real', scratch]).status, 0);
    assert.equal(JSON.parse(fs.readFileSync(path.join(scratch, 'summary.json'), 'utf8')).comparisonValid, false);
  }
});
test('summary-requires-complete-arm-telemetry', () => {
  write(path.join(scratch, 'run.json'), {});
  const telemetryTrials = trials.map((trial, index) => {
    const workspacePath = path.join(scratch, `telemetry-${index}`);
    fs.mkdirSync(workspacePath);
    return { ...trial, workspacePath };
  });
  const eventsFile = index => path.join(telemetryTrials[index].workspacePath, 'raw-sdk-events.jsonl');
  const usage = { type: 'assistant.usage', data: {
    inputTokens: 90, outputTokens: 10, cacheReadTokens: 5, cacheWriteTokens: 1,
  } };
  const shutdown = { type: 'session.shutdown', data: { accountingSnapshot: {
    totalNanoAiu: 10, totalPremiumRequestCost: 2,
  } } };
  const saveEvents = (index, events) => fs.writeFileSync(eventsFile(index), events.map(event => JSON.stringify(event)).join('\n'));
  telemetryTrials.forEach((_, index) => saveEvents(index, [usage, shutdown]));
  saveTrials(telemetryTrials);
  const summarize = () => {
    const result = invoke('summarize.mjs', [scratch, 'real', scratch]);
    assert.equal(result.status, 0, result.stdout + result.stderr);
    return JSON.parse(fs.readFileSync(path.join(scratch, 'summary.json'), 'utf8')).summaries;
  };
  const complete = summarize();
  assert.equal(complete[0].totalReportedTokens, 200);
  assert.equal(complete[1].totalReportedTokens, 200);
  assert.equal(complete[1].totalTokenDeltaPct, 0);
  assert.equal(complete[1].providerNanoAiu, 20);
  assert.equal(complete[1].providerPremiumRequestCost, 4);

  fs.unlinkSync(eventsFile(3));
  const missingArm = summarize();
  assert.equal(missingArm[1].tokenMetricTrials, 1);
  for (const field of ['inputTokens', 'outputTokens', 'totalReportedTokens', 'cacheReadTokens',
    'cacheWriteTokens', 'modelCalls', 'modelTurns', 'toolCalls', 'toolReadCalls',
    'duplicateNativeDeliveries', 'providerNanoAiu', 'providerPremiumRequestCost', 'totalTokenDeltaPct']) {
    assert.equal(missingArm[1][field], null, field);
  }
  assert.equal(missingArm[0].totalReportedTokens, 200);

  saveEvents(3, [usage, shutdown]);
  fs.unlinkSync(eventsFile(0));
  const missingBaseline = summarize();
  assert.equal(missingBaseline[0].totalReportedTokens, null);
  assert.equal(missingBaseline[1].totalReportedTokens, 200);
  assert.equal(missingBaseline[1].totalTokenDeltaPct, null);

  saveEvents(0, [usage, shutdown]);
  saveEvents(3, [usage]);
  const missingBilling = summarize();
  assert.equal(missingBilling[1].totalReportedTokens, 200);
  assert.equal(missingBilling[1].billingTrials, 1);
  assert.equal(missingBilling[1].providerNanoAiu, null);
  assert.equal(missingBilling[1].providerPremiumRequestCost, null);
});

const fake = path.join(scratch, 'fake-vally');
fs.mkdirSync(path.join(fake, 'dist', 'executor'), { recursive: true });
write(path.join(fake, 'package.json'), { type: 'module', version: 'test-only' });
fs.writeFileSync(path.join(fake, 'dist', 'executor', 'copilot-sdk-executor.js'), `
export class CopilotSdkExecutor {
  configureTelemetry() {}
  async execute() { return { metadata: { testOnly: true } }; }
  async shutdown() {
    if (process.env.BENCH_TEST_SHUTDOWN === "fail") throw new Error("forced shutdown failure");
    if (process.env.BENCH_TEST_SHUTDOWN === "empty") throw "";
  }
}
`);
const assets = path.join(scratch, 'assets');
fs.mkdirSync(assets);
fs.writeFileSync(path.join(assets, 'test-only.txt'), 'No agent or model runs in these reliability checks.');
const runnerScratch = path.join(scratch, 'runner');
fs.mkdirSync(runnerScratch);
write(path.join(runnerScratch, 'synthetic.eval.yaml'), {
  defaults: { runs: 1 }, stimuli: [{ name: 'case',
    environment: { files: [{ src: assets }] },
    graders: [{ type: 'run-command', config: { command: process.execPath, args: ['-e', 'process.exit(0)'] } }],
  }],
});
test('runner-shutdown-failure-is-persisted-and-nonzero', () => {
  for (const [mode, error] of [['pass', null], ['fail', 'Error: forced shutdown failure'], ['empty', '']]) {
    const failed = error !== null;
    const marker = path.join(scratch, `runner-${mode}.txt`);
    const result = spawnSync(process.execPath, [path.join(here, 'run-local.mjs'), runnerScratch,
      'synthetic', fake, '--smoke', '--result-marker', marker],
    { encoding: 'utf8', env: { ...process.env, BENCH_TEST_SHUTDOWN: mode } });
    assert.equal(result.status, failed ? 1 : 0, result.stdout + result.stderr);
    const current = fs.readFileSync(marker, 'utf8');
    assert.ok(result.stdout.includes(`RESULTS ${current}`));
    const run = JSON.parse(fs.readFileSync(path.join(current, 'run.json'), 'utf8'));
    assert.equal(run.attempted, 1);
    assert.equal(run.shutdownError, error);
    if (failed) {
      assert.ok(result.stderr.includes(`Executor shutdown failed: ${error}`));
      assert.equal(fs.readFileSync(path.join(current, 'shutdown-error.txt'), 'utf8'), run.shutdownError);
    }
  }
});
test('driver-never-reuses-old-results-after-precreation-failure', () => {
  const driverScratch = path.join(scratch, 'driver');
  const old = path.join(driverScratch, 'synthetic-api-results-9999999999999');
  fs.mkdirSync(old, { recursive: true });
  const oldTrials = ['rows', 'wrapper', 'retry'].flatMap(scenario =>
    Array.from({ length: 10 }, (_, i) => ({ ...trials[0], arm: i + 1, scenario, repeat: 1 })));
  fs.writeFileSync(path.join(old, 'results.jsonl'), oldTrials.map(r => JSON.stringify(r)).join('\n'));
  write(path.join(old, 'run.json'), {});
  fs.writeFileSync(path.join(old, 'summary.json'), 'old result must stay untouched');
  fs.writeFileSync(path.join(driverScratch, 'latest-result.txt'), old);
  const result = spawnSync('pwsh', ['-NoProfile', '-File', path.join(here, 'benchmark.ps1'),
    '-Scratch', driverScratch, '-Mode', 'synthetic', '-Runs', '1',
    '-InstalledVally', path.join(scratch, 'missing-executor'), '-NativeCli', 'not-used'],
  { encoding: 'utf8' });
  assert.notEqual(result.status, 0, result.stdout + result.stderr);
  assert.equal(fs.readFileSync(path.join(old, 'summary.json'), 'utf8'), 'old result must stay untouched');
  assert.equal(fs.readFileSync(path.join(driverScratch, 'latest-result.txt'), 'utf8'), old);
  assert.match(result.stderr, /No result marker produced for this executor invocation/);
});
console.log(JSON.stringify({ executed: tests.length, passed: tests.length, tests, paidAgentTrials: 0 }));
