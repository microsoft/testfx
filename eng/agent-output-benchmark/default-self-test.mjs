import fs from 'node:fs';
import path from 'node:path';
import assert from 'node:assert/strict';
import { spawnSync } from 'node:child_process';

const scratch = path.resolve(process.argv[2]);
const here = path.dirname(import.meta.filename);
const manifest = JSON.parse(fs.readFileSync(path.join(scratch, 'manifest.json'), 'utf8'));
const work = path.join(scratch, `self-test-${Date.now()}`);
fs.mkdirSync(work);
for (const job of manifest.jobs) {
  assert.deepEqual(fs.readdirSync(job.corpus).sort(), ['observe.mjs', 'process.json', 'stderr.txt', 'stdout.txt']);
  const contents = JSON.parse(fs.readFileSync(path.join(job.corpus, 'process.json'), 'utf8'));
  assert.deepEqual(Object.keys(contents).sort(), ['exitCode', 'note']);
  assert.ok(fs.statSync(path.join(job.corpus, 'stdout.txt')).size > 12000);
}
for (const repeat of [1, 2]) {
  for (const scenario of manifest.scenarios) {
    const jobs = manifest.jobs.filter(x => x.repeat === repeat && x.scenario === scenario);
    const answers = jobs.map(x => JSON.parse(fs.readFileSync(x.oracle, 'utf8')));
    for (const answer of answers.slice(1)) assert.deepEqual(answer.failures, answers[0].failures);
  }
}
console.log('PASS source-report-ledger-absent-and-matched-tasks');
const job = manifest.jobs.find(x => x.repeat === 1 && x.scenario === 'rows' && x.arm === 'vstest');
for (const file of fs.readdirSync(job.corpus)) fs.copyFileSync(path.join(job.corpus, file), path.join(work, file));
const initial = spawnSync(process.execPath, ['observe.mjs', 'initial'], { cwd: work, encoding: 'utf8' });
assert.equal(initial.status, 0);
assert.match(initial.stdout, /HARNESS_CLIPPED omittedBytes=/);
assert.equal(JSON.parse(fs.readFileSync(path.join(work, 'retrievals.jsonl'), 'utf8')).clipped, true);
console.log('PASS harness-clipping-and-full-stream-retention');
const correct = JSON.parse(fs.readFileSync(job.oracle, 'utf8'));
const grade = answer => {
  fs.writeFileSync(path.join(work, 'answer.json'), JSON.stringify(answer));
  return spawnSync(process.execPath, [path.join(here, 'comparison-grade.mjs'), job.oracle], { cwd: work, encoding: 'utf8' }).status;
};
assert.equal(grade(correct), 0);
for (const [name, mutate] of [
  ['missing-row', x => x.failures.pop()],
  ['wrong-cause', x => { x.failures[0].cause = 'incorrect'; }],
  ['wrong-exit', x => { x.exitCode = 2; }],
  ['wrong-status', x => { x.status = 'incomplete'; }],
]) {
  const incorrect = structuredClone(correct);
  mutate(incorrect);
  assert.notEqual(grade(incorrect), 0, name);
  console.log(`PASS grader-rejects-${name}`);
}
