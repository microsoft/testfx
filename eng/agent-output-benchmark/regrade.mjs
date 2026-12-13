import fs from 'node:fs';
import path from 'node:path';
import { spawnSync } from 'node:child_process';

const [scratch, mode, resultDir] = process.argv.slice(2);
const original = path.join(resultDir, 'results.jsonl');
const backup = path.join(resultDir, 'results-original.jsonl');
if (!fs.existsSync(backup)) fs.copyFileSync(original, backup);
const rows = fs.readFileSync(backup, 'utf8').trim().split('\n').filter(Boolean).map(JSON.parse);
for (const row of rows) {
  if (!row.trajectory) continue;
  const result = spawnSync(process.execPath, [
    path.join(path.dirname(import.meta.filename), 'grade.mjs'),
    path.join(scratch, `oracle-${mode}`, `${row.scenario}.json`),
  ], { cwd: row.workspacePath, encoding: 'utf8' });
  row.originalGrader = {
    correct: row.correct, exitCode: row.graderExitCode, evidence: row.graderEvidence,
  };
  row.correctnessExecuted = true;
  row.correct = result.status === 0;
  row.graderExitCode = result.status;
  row.graderEvidence = (result.stdout ?? '') + (result.stderr ?? '');
  row.status = row.correct ? 'passed' : 'failed';
}
fs.writeFileSync(original, rows.map(row => JSON.stringify(row)).join('\n') + '\n');
console.log(`Regraded ${rows.length} unchanged trajectories/answers; original grader evidence retained.`);
