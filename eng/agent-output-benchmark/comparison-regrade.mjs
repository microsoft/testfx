import fs from 'node:fs';
import path from 'node:path';
import assert from 'node:assert/strict';
import { spawnSync } from 'node:child_process';

const scratch = path.resolve(process.argv[2]);
const result = path.resolve(process.argv[3]);
const manifest = JSON.parse(fs.readFileSync(path.join(scratch, 'comparison-manifest.json'), 'utf8'));
const trials = fs.readFileSync(path.join(result, 'results.jsonl'), 'utf8').trim().split('\n').map(JSON.parse);
assert.equal(trials.length, manifest.jobs.length);
const checks = trials.map(trial => {
  const job = manifest.jobs.find(j => j.arm === trial.arm && j.scenario === trial.scenario && j.repeat === trial.repeat);
  assert.ok(job);
  const grade = spawnSync(process.execPath, [path.join(path.dirname(import.meta.filename), 'comparison-grade.mjs'), job.oracle],
    { cwd: trial.workspacePath, encoding: 'utf8' });
  return { arm: trial.arm, scenario: trial.scenario, repeat: trial.repeat, exit: grade.status,
    output: (grade.stdout ?? '') + (grade.stderr ?? '') };
});
assert.ok(checks.every(c => c.exit === 0 && c.output.includes('EXACT_DIAGNOSIS_PASS')));
fs.writeFileSync(path.join(result, 'regrade-audit.json'), JSON.stringify({ passed: true, checks }, null, 2));
console.log(`PASS unchanged answers regraded exactly: ${checks.length}/${manifest.jobs.length}`);
