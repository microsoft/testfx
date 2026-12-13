import fs from 'node:fs';
import path from 'node:path';
import assert from 'node:assert/strict';

const scratch = path.resolve(process.argv[2]);
const p = JSON.parse(fs.readFileSync(path.join(scratch, 'provenance.json'), 'utf8').replace(/^\uFEFF/, ''));
const here = path.dirname(import.meta.filename);
const expectedRows = ['row\\one|line\n[sentinel]', 'row-two', 'row-three'];
const wrapperCause = 'Configuration path C:\\agent\\input|special.cfg is absent; create the file before launching.';
const arms = ['vstest', 'mtp-direct', 'mtp-sdk'];
const checks = [];
const infra = [];
for (const run of p.runs) {
  const stdout = fs.readFileSync(path.join(run.directory, 'stdout.txt'));
  const stderr = fs.readFileSync(path.join(run.directory, 'stderr.txt'));
  assert.equal(stdout.length, run.stdoutBytes);
  assert.equal(stderr.length, run.stderrBytes);
  const text = stdout.toString('utf8');
  const pattern = run.arm === 'vstest'
    ? /^\s{2}Failed (.+?) \[[^\r\n]+\]\r?$/gm
    : /^failed (.+?) \([^()\r\n]*\)\r?$/gm;
  const headers = [...text.matchAll(pattern)];
  const expected = run.case === 'rows'
    ? expectedRows.map(row => ({ test: 'RepeatedRows', row, cause: `Malformed payload for ${row}: expected integer 42, actual token QZ.` }))
    : [{ test: 'WrappedCause', row: null, cause: wrapperCause }];
  const expectedExit = run.arm === 'vstest' ? 1 : 2;
  const complete = run.exitCode === expectedExit && headers.length === expected.length
    && (run.arm === 'vstest'
      ? /Total:\s*6/.test(text)
      : /total:\s*6/i.test(text));
  if (!complete) {
    infra.push({ arm: run.arm, scenario: run.case, repeat: run.repeat, exitCode: run.exitCode,
      stdout: path.join(run.directory, 'stdout.txt'), stderr: path.join(run.directory, 'stderr.txt'),
      reason: 'Actual process did not emit the expected completed six-test run' });
    continue;
  }
  const observed = [];
  for (const [i, match] of headers.entries()) {
    const next = headers[i + 1]?.index ?? text.length;
    const block = text.slice(match.index, next).replace(/\r?\n\s+\[sentinel\]/g, '\n[sentinel]');
    const rowMatch = /^RepeatedRows \((.*)\)$/.exec(match[1]);
    const identity = { test: rowMatch ? 'RepeatedRows' : match[1], row: rowMatch ? JSON.parse(rowMatch[1]) : null };
    const failure = expected.find(x => x.test === identity.test && x.row === identity.row);
    assert.ok(failure, `Unexpected terminal identity ${match[1]}`);
    assert.ok(block.includes(failure.cause), `Missing actionable inner cause for ${match[1]}`);
    observed.push(identity);
  }
  assert.equal(new Set(observed.map(x => JSON.stringify(x))).size, expected.length, 'Duplicate terminal identity');
  assert.ok(run.loadedBinaries.length > 0, 'Fixture executed, not a launch failure');
  const captureFiles = fs.readdirSync(run.directory).sort();
  assert.deepEqual(captureFiles, ['loaded-binaries.json', 'stderr.txt', 'stdout.txt'],
    'No optional reports or added diagnostic stores');
  checks.push({ repeat: run.repeat, scenario: run.case, arm: run.arm, exitCode: run.exitCode,
    total: 6, failures: observed, stdoutBytes: stdout.length, stderrBytes: stderr.length });
}
for (const arm of ['vstest', 'mtp-direct'])
  assert.equal(checks.filter(c => c.arm === arm).length, 4, `${arm} must complete all four captures`);
const activeArms = arms.filter(arm => checks.filter(c => c.arm === arm).length === 4);
const jobs = [];
for (const run of p.runs.filter(r => activeArms.includes(r.arm))) {
  const folder = path.join(scratch, 'corpus', String(run.repeat), run.case, run.arm);
  fs.mkdirSync(folder, { recursive: true });
  for (const file of ['stdout.txt', 'stderr.txt']) fs.copyFileSync(path.join(run.directory, file), path.join(folder, file));
  fs.copyFileSync(path.join(here, 'default-observe.mjs'), path.join(folder, 'observe.mjs'));
  fs.writeFileSync(path.join(folder, 'process.json'), JSON.stringify({
    exitCode: run.exitCode, note: 'Harness-recorded actual parent process exit.',
  }, null, 2));
  assert.deepEqual(fs.readdirSync(folder).sort(), ['observe.mjs', 'process.json', 'stderr.txt', 'stdout.txt']);
  const failures = run.case === 'rows'
    ? expectedRows.map(row => ({ test: 'RepeatedRows', row, cause: `Malformed payload for ${row}: expected integer 42, actual token QZ.` }))
    : [{ test: 'WrappedCause', row: null, cause: wrapperCause }];
  const oracleDir = path.join(scratch, 'oracle');
  fs.mkdirSync(oracleDir, { recursive: true });
  const oracle = path.join(oracleDir, `${run.repeat}-${run.case}-${run.arm}.json`);
  fs.writeFileSync(oracle, JSON.stringify({ status: 'complete', exitCode: run.exitCode, failures }, null, 2));
  jobs.push({ name: `${run.repeat}-${run.case}-${run.arm}`, repeat: run.repeat, scenario: run.case,
    arm: run.arm, corpus: folder, oracle, capture: run.directory, stdoutBytes: run.stdoutBytes,
    stderrBytes: run.stderrBytes, processMs: run.elapsedMs });
}
fs.writeFileSync(path.join(scratch, 'console-audit.json'), JSON.stringify({ checks, infrastructure: infra }, null, 2));
fs.writeFileSync(path.join(scratch, 'manifest.json'), JSON.stringify({
  arms: activeArms, scenarios: ['rows', 'wrapper'], repeats: 2, jobs, provenance: p,
  infrastructure: infra, initialLimitBytes: 12000, clippingSource: 'Harness, not measured native tool limit',
}, null, 2));
console.log(`Prepared ${jobs.length} output-only jobs across ${activeArms.join(', ')}; infrastructure captures: ${infra.length}`);
