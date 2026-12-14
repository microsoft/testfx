import fs from 'node:fs';
import assert from 'node:assert/strict';

const expected = JSON.parse(fs.readFileSync(process.argv[2], 'utf8'));
const actual = JSON.parse(fs.readFileSync('answer.json', 'utf8'));
assert.deepEqual(Object.keys(actual).sort(), ['exitCode', 'failures', 'status']);
assert.equal(actual.status, expected.status);
assert.equal(actual.exitCode, expected.exitCode);
const normalized = list => list.map(x => {
  assert.deepEqual(Object.keys(x).sort(), ['cause', 'row', 'test']);
  return x;
}).sort((a, b) => JSON.stringify([a.test, a.row]).localeCompare(JSON.stringify([b.test, b.row])));
assert.deepEqual(normalized(actual.failures), normalized(expected.failures));
console.log('EXACT_DIAGNOSIS_PASS');
