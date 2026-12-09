import fs from 'node:fs';
import path from 'node:path';
import assert from 'node:assert/strict';
import { spawnSync } from 'node:child_process';

const root = path.resolve(process.argv[2]);
fs.mkdirSync(root, { recursive: true });
const one = { module: 'a.dll', tfm: 'net10.0', uid: '1', row: 'row\\one|\nEND', cause: 'Missing file.' };
const two = { ...one, uid: '2', row: 'row-two' };
const expected = { status: 'partial', exitCode: 2, failures: [one, two] };
const oracle = path.join(root, 'oracle.json');
fs.writeFileSync(oracle, JSON.stringify(expected));
const grader = path.join(path.dirname(import.meta.filename), 'grade.mjs');
const checks = [
  ['correct-exact-diagnosis', expected, 0],
  ['object-property-and-result-order-is-irrelevant', {
    exitCode: 2, failures: [two, {
      cause: one.cause, row: one.row, uid: one.uid, tfm: one.tfm, module: one.module,
    }], status: 'partial',
  }, 0],
  ['missing-distinct-row-rejected', { ...expected, failures: [one] }, 1],
  ['wrong-inner-cause-rejected', { ...expected, failures: [one, { ...two, cause: 'Outer wrapper.' }] }, 1],
  ['superseded-retry-rejected', { ...expected, failures: [one, two, { ...one, uid: 'passed-on-retry' }] }, 1],
  ['partial-is-not-success', { ...expected, status: 'complete' }, 1],
  ['wrong-module-rejected', { ...expected, failures: [{ ...one, module: 'b.dll' }, two] }, 1],
  ['wrong-process-exit-rejected', { ...expected, exitCode: 0 }, 1],
];
for (const [name, answer, expectedExit] of checks) {
  const work = path.join(root, name);
  fs.mkdirSync(work, { recursive: true });
  fs.writeFileSync(path.join(work, 'answer.json'), JSON.stringify(answer));
  const result = spawnSync(process.execPath, [grader, oracle], { cwd: work, encoding: 'utf8' });
  assert.equal(result.status, expectedExit, name);
  fs.writeFileSync(path.join(work, 'grader.log'), result.stdout + result.stderr);
  console.log(`PASS ${name}`);
}
console.log(JSON.stringify({ executed: checks.length, passed: checks.length }));
