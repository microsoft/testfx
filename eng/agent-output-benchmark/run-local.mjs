// Public Vally executor API fallback for CLI SessionFsProvider version skew.
// Native session-file redirection is omitted; raw SDK events and trajectories remain persisted.
import fs from 'node:fs';
import path from 'node:path';
import { pathToFileURL } from 'node:url';
import { spawnSync } from 'node:child_process';
import { performance } from 'node:perf_hooks';

const [scratchArg, mode = 'real', installedVally, ...flags] = process.argv.slice(2);
const scratch = path.resolve(scratchArg);
if (!installedVally) throw new Error('Pass installed @microsoft/vally package directory');
const markerIndex = flags.indexOf('--result-marker');
if (markerIndex >= 0 && !flags[markerIndex + 1]) throw new Error('Pass result marker path');
const { CopilotSdkExecutor } = await import(pathToFileURL(
  path.join(installedVally, 'dist', 'executor', 'copilot-sdk-executor.js')));
const spec = JSON.parse(fs.readFileSync(path.join(scratch, `${mode}.eval.yaml`), 'utf8'));
const out = path.join(scratch, `${mode}-api-results-${Date.now()}`);
fs.mkdirSync(out);
if (markerIndex >= 0) fs.writeFileSync(flags[markerIndex + 1], out, { flag: 'wx' });
const executor = new CopilotSdkExecutor();
executor.configureTelemetry({ spansDir: path.join(out, 'otel'), captureContent: true });
const jobs = [];
for (let repeat = 1; repeat <= spec.defaults.runs; repeat++)
  for (const stimulus of spec.stimuli)
    for (let arm = 1; arm <= 10; arm++)
      jobs.push({ repeat, stimulus, arm });
if (flags.includes('--smoke')) jobs.splice(1);
let cursor = 0;
const results = [];
const started = performance.now();
let shutdownError = null;
async function worker() {
  while (cursor < jobs.length) {
    const job = jobs[cursor++];
    const { repeat, stimulus, arm } = job;
    const work = path.join(out, 'workspaces', String(arm).padStart(2, '0'), stimulus.name, String(repeat));
    fs.mkdirSync(work, { recursive: true });
    fs.cpSync(stimulus.environment.files[0].src, work, { recursive: true });
    fs.writeFileSync(path.join(work, 'arm.txt'), String(arm));
    const trial = { arm, scenario: stimulus.name, repeat, workspacePath: work, executor: 'copilot-sdk' };
    const start = performance.now();
    const rawPath = path.join(work, 'raw-sdk-events.jsonl');
    try {
      const trajectory = await executor.execute(stimulus, {
        timeout: 180000, workDir: work,
        onRawEvent: event => fs.appendFileSync(rawPath, JSON.stringify(event) + '\n'),
      });
      fs.writeFileSync(path.join(work, 'trajectory.json'), JSON.stringify(trajectory, null, 2));
      trial.trajectory = trajectory;
      const grade = stimulus.graders.find(g => g.type === 'run-command').config;
      const result = spawnSync(grade.command, grade.args, { cwd: work, encoding: 'utf8' });
      trial.correctnessExecuted = true;
      trial.correct = result.status === 0;
      trial.graderExitCode = result.status;
      trial.graderEvidence = (result.stdout ?? '') + (result.stderr ?? '');
      trial.status = trial.correct ? 'passed' : 'failed';
    } catch (error) {
      trial.status = 'error'; trial.correctnessExecuted = false; trial.correct = false;
      trial.error = error.stack ?? String(error);
    }
    trial.elapsedMs = performance.now() - start;
    results.push(trial);
    fs.appendFileSync(path.join(out, 'results.jsonl'), JSON.stringify(trial) + '\n');
    console.log(`${arm}/${stimulus.name}/${repeat}: ${trial.status}`);
  }
}
try {
  await Promise.all(Array.from({ length: Math.min(10, jobs.length) }, worker));
} finally {
  await executor.shutdown().catch(error => {
    shutdownError = String(error);
    fs.writeFileSync(path.join(out, 'shutdown-error.txt'), shutdownError);
    console.error(`Executor shutdown failed: ${shutdownError}`);
  });
}
fs.writeFileSync(path.join(out, 'run.json'), JSON.stringify({
  mode, planned: jobs.length, attempted: results.length, maxWorkers: 10,
  wallTimeMs: performance.now() - started, modelOverride: null,
  executorPackage: JSON.parse(fs.readFileSync(path.join(installedVally, 'package.json'), 'utf8')).version,
  nodeVersion: process.version, cliPath: process.env.COPILOT_CLI_PATH ?? null,
  shutdownError,
  fallbackReason: 'Vally CLI session filesystem provider rejected the native CLI working directory; public executor API without native-session redirection',
}, null, 2));
console.log(`RESULTS ${out}`);
process.exitCode = shutdownError !== null || results.some(r => r.status !== 'passed') ? 1 : 0;
// All artifact writes and executor shutdown completed; some SDK versions retain idle transport handles.
process.exit(process.exitCode);
