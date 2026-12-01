import fs from 'node:fs';
import path from 'node:path';
import assert from 'node:assert/strict';
import { createHash } from 'node:crypto';
import { spawnSync } from 'node:child_process';

const scratch = path.resolve(process.argv[2]);
const here = path.dirname(import.meta.filename);
const manifest = JSON.parse(fs.readFileSync(path.join(scratch, 'manifest.json'), 'utf8'));
const read = file => JSON.parse(fs.readFileSync(file, 'utf8'));
const digest = file => createHash('sha256').update(fs.readFileSync(file)).digest('hex');
const work = fs.mkdtempSync(path.join(scratch, 'self-test-'));
const baselineFiles = ['arm.txt', 'observe.mjs', 'process.json', 'terminal.txt'];
const candidateFiles = [...baselineFiles, 'details.bin', 'initial.txt', 'lookup.json', 'report.trx'].sort();
assert.equal(manifest.jobs.length, manifest.arms.length * manifest.scenarios.length * manifest.repeats);
for (const job of manifest.jobs) {
  const expectedFiles = job.arm === 'mtp-default' ? baselineFiles : candidateFiles;
  assert.deepEqual(fs.readdirSync(job.corpus).sort(), expectedFiles, `${job.name}: source-free evidence`);
  assert.deepEqual(Object.keys(read(path.join(job.corpus, 'process.json'))).sort(), ['exitCode', 'note']);
}
console.log('PASS all-trial-workspaces-are-source-free');

for (let repeat = 1; repeat <= manifest.repeats; repeat++) {
  for (const scenario of manifest.scenarios) {
    const jobs = manifest.arms.map(arm => manifest.jobs.find(j => j.repeat === repeat && j.scenario === scenario && j.arm === arm));
    assert.ok(jobs.every(Boolean));
    for (const job of jobs.slice(1)) assert.deepEqual(read(job.oracle), read(jobs[0].oracle));
    const [, excerpts, combined] = jobs;
    for (const file of ['terminal.txt', 'report.trx', 'details.bin', 'lookup.json', 'process.json'])
      assert.equal(digest(path.join(excerpts.corpus, file)), digest(path.join(combined.corpus, file)), `${file}: matched candidates`);
    const excerptView = read(path.join(excerpts.corpus, 'initial.txt'));
    const [header, ...records] = fs.readFileSync(path.join(combined.corpus, 'initial.txt'), 'utf8').split('\n').map(JSON.parse);
    const { failures, ...expectedHeader } = excerptView;
    assert.deepEqual(header, expectedHeader);
    assert.deepEqual(records.map(({ offset, length, ...rest }) => rest), failures);
    assert.deepEqual(records.map(({ excerpt, omittedBytes, ...rest }) => rest), read(path.join(combined.corpus, 'lookup.json')));
    const details = fs.readFileSync(path.join(combined.corpus, 'details.bin'));
    let cursor = 0;
    for (const record of records) {
      assert.equal(record.offset, cursor);
      const bytes = details.subarray(record.offset, record.offset + record.length);
      const excerpt = new TextDecoder().decode(bytes.subarray(0, header.excerptCapBytes),
        { stream: bytes.length > header.excerptCapBytes });
      assert.equal(record.excerpt, excerpt);
      assert.equal(record.omittedBytes, bytes.length - Buffer.byteLength(excerpt));
      cursor += record.length;
    }
    assert.equal(cursor, details.length);
  }
}
console.log('PASS paired-views-retain-same-identity-diagnostics-and-explicit-omissions');

for (const scenario of manifest.scenarios) {
  const job = manifest.jobs.find(j => j.repeat === 1 && j.scenario === scenario && j.arm === 'mtp-default');
  const copy = path.join(work, scenario);
  fs.cpSync(job.corpus, copy, { recursive: true });
  const initial = spawnSync(process.execPath, ['observe.mjs', 'initial'], { cwd: copy, encoding: 'utf8' });
  assert.equal(initial.status, 0);
  assert.equal(initial.stdout.includes('[HARNESS_CLIPPED omittedBytes='), scenario !== 'short');
  assert.equal(fs.statSync(path.join(copy, 'terminal.txt')).size > manifest.initialLimitBytes, scenario !== 'short');
  assert.equal(read(path.join(copy, 'process.json')).exitCode, 2);
}
console.log('PASS long-default-clipped-and-short-default-unclipped');

const candidate = manifest.jobs.find(j => j.repeat === 1 && j.scenario === 'short' && j.arm === 'excerpts');
const candidateCopy = path.join(work, 'candidate');
fs.cpSync(candidate.corpus, candidateCopy, { recursive: true });
const initial = spawnSync(process.execPath, ['observe.mjs', 'initial'], { cwd: candidateCopy, encoding: 'utf8' });
assert.equal(initial.status, 0);
const projected = JSON.parse(initial.stdout);
assert.ok(projected.failures[0].excerpt.includes(read(candidate.oracle).failures[0].cause));
const record = read(path.join(candidateCopy, 'lookup.json'))[0];
const detail = spawnSync(process.execPath, ['observe.mjs', 'detail', record.testId, '0', String(record.length)],
  { cwd: candidateCopy, encoding: 'utf8' });
assert.equal(detail.status, 0);
assert.equal(detail.stdout, fs.readFileSync(path.join(candidateCopy, 'details.bin'), 'utf8'));
const unknown = spawnSync(process.execPath, ['observe.mjs', 'detail', 'unknown'], { cwd: candidateCopy, encoding: 'utf8' });
assert.notEqual(unknown.status, 0);
console.log('PASS short-cause-and-complete-detail-fallback');

const rowJob = manifest.jobs.find(j => j.repeat === 1 && j.scenario === 'rows' && j.arm === 'mtp-default');
const expected = read(rowJob.oracle);
const grade = answer => {
  fs.writeFileSync(path.join(work, 'answer.json'), JSON.stringify(answer));
  const result = spawnSync(process.execPath, [path.join(here, 'comparison-grade.mjs'), rowJob.oracle],
    { cwd: work, encoding: 'utf8' });
  if (result.error) throw result.error;
  return result.status;
};
assert.equal(grade(expected), 0);
for (const [name, mutate] of [
  ['missing-row', x => x.failures.pop()],
  ['wrong-cause', x => { x.failures[0].cause = 'incorrect'; }],
  ['wrong-exit', x => { x.exitCode = 0; }],
  ['wrong-status', x => { x.status = 'incomplete'; }],
]) {
  const altered = structuredClone(expected);
  mutate(altered);
  assert.notEqual(grade(altered), 0, name);
  console.log(`PASS grader-rejects-${name}`);
}
fs.rmSync(work, { recursive: true });
