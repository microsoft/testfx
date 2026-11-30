import fs from 'node:fs';
import path from 'node:path';
import assert from 'node:assert/strict';

const scratch = path.resolve(process.argv[2]);
const p = JSON.parse(fs.readFileSync(path.join(scratch, 'provenance.json'), 'utf8').replace(/^\uFEFF/, ''));
const checks = [];
for (const run of p.runs) {
  const text = fs.readFileSync(path.join(run.directory, 'stdout.txt'), 'utf8');
  const failed = run.case === 'rows' ? 3 : 1;
  const passed = 6 - failed;
  if (run.arm === 'vstest')
    assert.match(text, new RegExp(`Failed:\\s*${failed},\\s*Passed:\\s*${passed},\\s*Skipped:\\s*0,\\s*Total:\\s*6`));
  else
    assert.match(text, new RegExp(`total:\\s*6\\s+failed:\\s*${failed}\\s+succeeded:\\s*${passed}\\s+skipped:\\s*0`));
  checks.push({ repeat: run.repeat, scenario: run.case, arm: run.arm, total: 6, failed, passed, skipped: 0 });
}
fs.writeFileSync(path.join(scratch, 'count-audit.json'), JSON.stringify({ passed: true, checks }, null, 2));
console.log(`PASS independent final outcome counts: ${checks.length} captures`);
