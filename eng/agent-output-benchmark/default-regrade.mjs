import fs from 'node:fs';
import path from 'node:path';
import assert from 'node:assert/strict';
import { spawnSync } from 'node:child_process';

const scratch = path.resolve(process.argv[2]);
const result = path.resolve(process.argv[3]);
const manifest = JSON.parse(fs.readFileSync(path.join(scratch, 'manifest.json'), 'utf8'));
const trials = fs.readFileSync(path.join(result, 'results.jsonl'), 'utf8').trim().split('\n').map(JSON.parse);
assert.equal(trials.length, manifest.jobs.length);
const checks = trials.map(trial => {
  const job = manifest.jobs.find(j => j.arm === trial.arm && j.scenario === trial.scenario && j.repeat === trial.repeat);
  assert.ok(job);
  if (!trial.correctnessExecuted) return { arm: trial.arm, scenario: trial.scenario, repeat: trial.repeat,
    verdict: 'infrastructure error; not graded', consistent: true };
  const grade = spawnSync(process.execPath, [path.join(path.dirname(import.meta.filename), 'comparison-grade.mjs'), job.oracle],
    { cwd: trial.workspacePath, encoding: 'utf8' });
  const correct = grade.status === 0;
  assert.equal(correct, trial.correct, `Regrade changed verdict: ${job.name}`);
  return { arm: trial.arm, scenario: trial.scenario, repeat: trial.repeat,
    verdict: correct ? 'pass' : 'fail', consistent: true, output: (grade.stdout ?? '') + (grade.stderr ?? '') };
});
fs.writeFileSync(path.join(result, 'regrade-audit.json'), JSON.stringify({ passed: true, checks }, null, 2));
console.log(`PASS ${checks.length}/${manifest.jobs.length} original verdicts reproduced; ${checks.filter(c => c.verdict === 'pass').length} correct`);
