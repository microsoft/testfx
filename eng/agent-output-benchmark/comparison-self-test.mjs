import fs from 'node:fs';
import path from 'node:path';
import assert from 'node:assert/strict';
import { spawnSync } from 'node:child_process';

const scratch = path.resolve(process.argv[2]);
const here = path.dirname(import.meta.filename);
const work = path.join(scratch, `comparison-self-test-${Date.now()}`);
fs.mkdirSync(work, { recursive: false });
const oracle = path.join(scratch, 'oracle', '1-rows-vstest.json');
const expected = JSON.parse(fs.readFileSync(oracle, 'utf8'));
const grade = answer => {
  fs.writeFileSync(path.join(work, 'answer.json'), JSON.stringify(answer));
  return spawnSync(process.execPath, [path.join(here, 'comparison-grade.mjs'), oracle], { cwd: work, encoding: 'utf8' }).status;
};
assert.equal(grade(expected), 0);
for (const [name, mutate] of [
  ['missing-row', x => x.failures.pop()],
  ['wrong-row', x => { x.failures[0].row = 'row-two'; }],
  ['wrong-cause', x => { x.failures[0].cause = 'wrapper'; }],
  ['wrong-exit', x => { x.exitCode = 2; }],
  ['wrong-status', x => { x.status = 'complete-but-unknown'; }],
  ['extra-field', x => { x.failures[0].uid = 'guessed'; }],
]) {
  const modified = structuredClone(expected);
  mutate(modified);
  assert.notEqual(grade(modified), 0, name);
  console.log(`PASS grader-rejects-${name}`);
}
const baseline = path.join(scratch, 'corpus', '1', 'rows', 'vstest');
for (const file of ['report.trx', 'lookup.json', 'details.bin', 'initial.txt'])
  assert.equal(fs.existsSync(path.join(baseline, file)), false, `VSTest baseline must not receive ${file}`);
const observation = spawnSync(process.execPath, ['observe.mjs', 'initial'], { cwd: baseline, encoding: 'utf8' });
assert.equal(observation.status, 0);
assert.match(observation.stdout, /HARNESS_CLIPPED omittedBytes=/);
assert.ok(fs.statSync(path.join(baseline, 'terminal.txt')).size > 12000);
fs.unlinkSync(path.join(baseline, 'retrievals.jsonl'));
console.log('PASS baseline-clipped-without-ledger');
const candidate = path.join(scratch, 'corpus', '1', 'rows', 'offsets');
const records = JSON.parse(fs.readFileSync(path.join(candidate, 'lookup.json'), 'utf8'));
const source = fs.readFileSync(path.join(candidate, 'details.bin'));
for (const record of records) {
  const text = source.subarray(record.offset, record.offset + record.length).toString('utf8');
  assert.ok(text.includes('Malformed payload'), 'Offset maps to its full diagnostic');
  const name = JSON.parse(/^RepeatedRows \((.*)\)$/.exec(record.displayName)[1]);
  assert.ok(text.includes(`Malformed payload for ${name}:`), 'Offset maps to the correct row');
}
console.log('PASS offsets-preserve-row-diagnostic-association');
