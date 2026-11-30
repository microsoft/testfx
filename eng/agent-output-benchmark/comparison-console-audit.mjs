import fs from 'node:fs';
import path from 'node:path';
import assert from 'node:assert/strict';

const scratch = path.resolve(process.argv[2]);
const p = JSON.parse(fs.readFileSync(path.join(scratch, 'provenance.json'), 'utf8').replace(/^\uFEFF/, ''));
const rows = ['row\\one|line\n[sentinel]', 'row-two', 'row-three'];
const checks = [];
for (const run of p.runs) {
  const text = fs.readFileSync(path.join(run.directory, 'terminal.txt'), 'utf8');
  const pattern = run.arm === 'vstest'
    ? /^\s{2}Failed (.+?) \[[^\r\n]+\]\r?$/gm
    : /^failed (.+?) \([^()\r\n]*\)\r?$/gm;
  const headers = [...text.matchAll(pattern)];
  const expected = run.case === 'rows'
    ? rows.map(row => ({ test: 'RepeatedRows', row, cause: `Malformed payload for ${row}: expected integer 42, actual token QZ.` }))
    : [{ test: 'WrappedCause', row: null, cause: 'Configuration path C:\\agent\\input|special.cfg is absent; create the file before launching.' }];
  assert.equal(headers.length, expected.length, `${run.case}/${run.arm} terminal failure count`);
  const observed = [];
  for (const [i, match] of headers.entries()) {
    const next = headers[i + 1]?.index ?? text.length;
    const block = text.slice(match.index, next).replace(/\r?\n\s+\[sentinel\]/g, '\n[sentinel]');
    const data = /^RepeatedRows \((.*)\)$/.exec(match[1]);
    const identity = { test: data ? 'RepeatedRows' : match[1], row: data ? JSON.parse(data[1]) : null };
    const target = expected.find(x => x.test === identity.test && x.row === identity.row);
    assert.ok(target, `Unexpected terminal identity ${match[1]}`);
    assert.ok(block.includes(target.cause), `Cause must appear inside its own failure block: ${match[1]}`);
    observed.push(identity);
  }
  assert.equal(new Set(observed.map(x => JSON.stringify(x))).size, expected.length, 'Duplicate terminal identity');
  checks.push({ repeat: run.repeat, scenario: run.case, arm: run.arm, failures: observed });
}
fs.writeFileSync(path.join(scratch, 'console-audit.json'), JSON.stringify({ passed: true, checks }, null, 2));
console.log(`PASS terminal failure identity/cause association: ${checks.length} real captures`);
