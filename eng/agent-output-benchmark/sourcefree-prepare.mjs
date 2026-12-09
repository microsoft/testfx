import fs from 'node:fs';
import path from 'node:path';
import assert from 'node:assert/strict';
import { createHash } from 'node:crypto';
import { spawnSync } from 'node:child_process';

const [scratchArg, defaultsArg, comparisonArg] = process.argv.slice(2);
const scratch = path.resolve(scratchArg);
const defaults = path.resolve(defaultsArg);
const comparison = path.resolve(comparisonArg);
const here = path.dirname(import.meta.filename);
const read = file => JSON.parse(fs.readFileSync(file, 'utf8').replace(/^\uFEFF/, ''));
const write = (file, value) => fs.writeFileSync(file, JSON.stringify(value, null, 2));
const digest = file => createHash('sha256').update(fs.readFileSync(file)).digest('hex');
const priorDefault = read(path.join(defaults, 'manifest.json'));
const priorComparison = read(path.join(comparison, 'comparison-manifest.json'));
const extra = read(path.join(scratch, 'extra-captures.json'));
assert.equal(read(path.join(defaults, 'provenance-audit.json')).passed, true);
assert.equal(read(path.join(comparison, 'provenance-audit.json')).passed, true);
assert.equal(read(path.join(comparison, 'console-audit.json')).passed, true);
assert.equal(extra.sourceSha, priorDefault.provenance.sourceSha);
assert.equal(extra.sourceSha, priorComparison.provenance.sourceSha);
assert.equal(extra.sdk, priorDefault.provenance.sdk);
assert.equal(extra.sdk, priorComparison.provenance.sdk);
assert.equal(fs.existsSync(path.join(scratch, 'manifest.json')), false, 'Use an unprepared capture directory');
assert.equal(extra.runs.length, 8);

const rows = ['row\\one|line\n[sentinel]', 'row-two', 'row-three'];
const wrapperCause = 'Configuration path C:\\agent\\input|special.cfg is absent; create the file before launching.';
const shortCause = 'Transient first-attempt lock; not a final failure when retry passes.';
const failuresFor = scenario => scenario === 'rows'
  ? rows.map(row => ({ test: 'RepeatedRows', row, cause: `Malformed payload for ${row}: expected integer 42, actual token QZ.` }))
  : scenario === 'wrapper'
    ? [{ test: 'WrappedCause', row: null, cause: wrapperCause }]
    : scenario === 'short'
      ? [{ test: 'RetryThenPass', row: null, cause: shortCause }]
      : [{ test: 'WrappedCause', row: null, cause: wrapperCause }, { test: 'RetryThenPass', row: null, cause: shortCause }];
const arms = ['mtp-default', 'excerpts', 'combined'];
const scenarios = ['rows', 'wrapper', 'mixed', 'short'];
const repeats = 4;
const cap = 256;
const captureCache = new Map();
const checks = [];
const jobs = [];

function captureFor(repeat, scenario) {
  const captureRepeat = ((repeat - 1) % 2) + 1;
  const cacheKey = `${captureRepeat}/${scenario}`;
  if (captureCache.has(cacheKey)) return captureCache.get(cacheKey);
  const failures = failuresFor(scenario);
  const total = scenario === 'short' ? 1 : 6;
  let baseline, candidate;
  if (scenario === 'rows' || scenario === 'wrapper') {
    const b = priorDefault.jobs.find(j => j.repeat === captureRepeat && j.scenario === scenario && j.arm === 'mtp-direct');
    const c = priorComparison.jobs.find(j => j.repeat === captureRepeat && j.scenario === scenario && j.arm === 'excerpts');
    assert.ok(b && c, `Missing earlier captures ${cacheKey}`);
    assert.deepEqual(read(b.oracle), { status: 'complete', exitCode: 2, failures });
    assert.deepEqual(read(c.oracle), { status: 'complete', exitCode: 2, failures });
    baseline = { directory: b.capture, terminal: path.join(b.capture, 'stdout.txt'),
      stderr: path.join(b.capture, 'stderr.txt'), processMs: b.processMs, streamKind: 'stdout; stderr separate' };
    candidate = { directory: c.capture, terminal: path.join(c.capture, 'terminal.txt'),
      report: path.join(c.capture, 'report.trx'), processMs: c.processMs, streamKind: 'merged stdout/stderr' };
  } else {
    const b = extra.runs.find(r => r.repeat === captureRepeat && r.scenario === scenario && r.arm === 'default');
    const c = extra.runs.find(r => r.repeat === captureRepeat && r.scenario === scenario && r.arm === 'report');
    assert.ok(b && c, `Missing fresh captures ${cacheKey}`);
    for (const r of [b, c]) {
      assert.equal(r.exitCode, 2);
      assert.equal(r.stderrBytes, 0);
      assert.ok(r.loadedBinaries.some(x => x.path.endsWith('MSTest.TestFramework.dll')));
      assert.ok(r.loadedBinaries.some(x => x.path.endsWith('MSTest.TestAdapter.dll')));
      assert.ok(r.loadedBinaries.some(x => x.path.endsWith('Microsoft.Testing.Platform.dll')));
      assert.equal(r.loadedBinaries.some(x => x.path.endsWith('Microsoft.Testing.Extensions.Retry.dll')), false);
      assert.equal(r.loadedBinaries.some(x => x.path.endsWith('Microsoft.Testing.Extensions.TrxReport.dll')), r.arm === 'report');
      for (const loaded of r.loadedBinaries)
        assert.equal(digest(loaded.path).toUpperCase(), loaded.sha256, 'Loaded binary changed after capture');
    }
    baseline = { directory: b.directory, terminal: path.join(b.directory, 'stdout.txt'),
      stderr: path.join(b.directory, 'stderr.txt'), processMs: b.elapsedMs, streamKind: 'stdout; stderr separate' };
    candidate = { directory: c.directory, terminal: path.join(c.directory, 'stdout.txt'),
      stderr: path.join(c.directory, 'stderr.txt'), report: path.join(c.directory, 'report.trx'),
      processMs: c.elapsedMs, streamKind: 'stdout; stderr separate' };
  }
  assert.equal(fs.statSync(baseline.stderr).size, 0, 'Baseline console includes all captured output');
  if (candidate.stderr) assert.equal(fs.statSync(candidate.stderr).size, 0);
  for (const [kind, capture] of [['default', baseline], ['report', candidate]]) {
    const text = fs.readFileSync(capture.terminal, 'utf8');
    const headers = [...text.matchAll(/^failed (.+?) \([^()\r\n]*\)\r?$/gm)];
    assert.equal(headers.length, failures.length, `${cacheKey}/${kind} failure count`);
    const expectedCounts = new RegExp(`total:\\s*${total}\\s+failed:\\s*${failures.length}\\s+succeeded:\\s*${total - failures.length}\\s+skipped:\\s*0`);
    assert.match(text, expectedCounts, `${cacheKey}/${kind} final counts`);
    const observed = [];
    for (const [i, match] of headers.entries()) {
      const end = headers[i + 1]?.index ?? text.length;
      const block = text.slice(match.index, end).replace(/\r?\n\s+\[sentinel\]/g, '\n[sentinel]');
      const rowMatch = /^RepeatedRows \((.*)\)$/.exec(match[1]);
      const identity = { test: rowMatch ? 'RepeatedRows' : match[1], row: rowMatch ? JSON.parse(rowMatch[1]) : null };
      const failure = failures.find(f => f.test === identity.test && f.row === identity.row);
      assert.ok(failure, `${cacheKey}/${kind}: unexpected ${match[1]}`);
      assert.ok(block.includes(failure.cause), `${cacheKey}/${kind}: cause must belong to ${match[1]}`);
      observed.push(identity);
    }
    assert.equal(new Set(observed.map(x => JSON.stringify(x))).size, failures.length);
  }

  const parsed = spawnSync('pwsh', ['-NoLogo', '-NoProfile', '-File', path.join(here, 'query-trx.ps1'),
    '-Report', candidate.report, '-Full'], { encoding: 'utf8', maxBuffer: 8 * 1024 * 1024 });
  assert.equal(parsed.status, 0, `Cannot parse report ${candidate.report}: ${parsed.stderr}`);
  const report = JSON.parse(parsed.stdout.replace(/^\uFEFF/, ''));
  assert.equal(report.failures.length, total);
  const failed = report.failures.filter(r => r.outcome === 'Failed');
  assert.equal(failed.length, failures.length);
  assert.equal(new Set(report.failures.map(r => r.testId)).size, total);
  let details = Buffer.alloc(0);
  const records = [];
  for (const result of failed) {
    const rowMatch = /^RepeatedRows \((.*)\)$/.exec(result.displayName);
    const row = rowMatch ? JSON.parse(rowMatch[1]) : null;
    const test = rowMatch ? 'RepeatedRows' : result.displayName;
    const expected = failures.find(f => f.test === test && f.row === row);
    assert.ok(expected, `Unexpected report identity ${result.displayName}`);
    assert.ok(result.fullDiagnostic.includes(expected.cause), `Report cause for ${result.displayName}`);
    const bytes = Buffer.from(result.fullDiagnostic);
    records.push({ testId: result.testId, displayName: result.displayName, outcome: result.outcome,
      offset: details.length, length: bytes.length });
    details = Buffer.concat([details, bytes]);
  }
  const header = { status: 'complete', exitCode: 2, finalTests: total, finalFailures: failures.length,
    idKind: 'TRX testId, not framework UID',
    fallback: 'node observe.mjs detail TEST_ID OFFSET LENGTH; terminal.txt and report.trx retained',
    excerptCapBytes: cap };
  const withExcerpt = r => {
    const d = details.subarray(r.offset, r.offset + r.length);
    const excerpt = new TextDecoder().decode(d.subarray(0, cap), { stream: d.length > cap });
    return { excerpt, omittedBytes: d.length - Buffer.byteLength(excerpt) };
  };
  const views = {
    excerpts: JSON.stringify({ ...header,
      failures: records.map(({ offset, length, ...r }) => ({ ...r, ...withExcerpt({ offset, length }) })) }),
    combined: [JSON.stringify(header), ...records.map(r => JSON.stringify({ ...r, ...withExcerpt(r) }))].join('\n'),
  };
  const data = { captureRepeat, scenario, failures, total, baseline, candidate, records, details, views };
  captureCache.set(cacheKey, data);
  checks.push({ captureRepeat, scenario, baseline: baseline.directory, candidate: candidate.directory,
    total, failures: failures.length, terminalIdentityCauseAndCounts: true, reportIdentityCauseAndCounts: true });
  return data;
}

for (let repeat = 1; repeat <= repeats; repeat++) {
  for (const scenario of scenarios) {
    const data = captureFor(repeat, scenario);
    const oracleDir = path.join(scratch, 'oracle');
    fs.mkdirSync(oracleDir, { recursive: true });
    for (const arm of arms) {
      const folder = path.join(scratch, 'corpus', String(repeat), scenario, arm);
      fs.mkdirSync(folder, { recursive: true });
      const capture = arm === 'mtp-default' ? data.baseline : data.candidate;
      fs.copyFileSync(capture.terminal, path.join(folder, 'terminal.txt'));
      fs.copyFileSync(path.join(here, 'sourcefree-observe.mjs'), path.join(folder, 'observe.mjs'));
      fs.writeFileSync(path.join(folder, 'arm.txt'), arm);
      write(path.join(folder, 'process.json'), { exitCode: 2, note: 'Harness-recorded actual parent process exit.' });
      const artifacts = {};
      if (arm !== 'mtp-default') {
        fs.copyFileSync(data.candidate.report, path.join(folder, 'report.trx'));
        fs.writeFileSync(path.join(folder, 'details.bin'), data.details);
        write(path.join(folder, 'lookup.json'), data.records);
        fs.writeFileSync(path.join(folder, 'initial.txt'), data.views[arm]);
        for (const file of ['report.trx', 'details.bin', 'lookup.json', 'initial.txt'])
          artifacts[file] = fs.statSync(path.join(folder, file)).size;
      }
      const oracle = path.join(oracleDir, `${repeat}-${scenario}-${arm}.json`);
      write(oracle, { status: 'complete', exitCode: 2, failures: data.failures });
      const terminalBytes = fs.statSync(path.join(folder, 'terminal.txt')).size;
      jobs.push({ name: `${repeat}-${scenario}-${arm}`, repeat, captureRepeat: data.captureRepeat,
        scenario, arm, corpus: folder, oracle, capture: capture.directory, terminalBytes, artifacts,
        totalDiagnosticBytes: terminalBytes + Object.values(artifacts).reduce((a, b) => a + b, 0),
        streamKind: capture.streamKind, processMs: capture.processMs });
    }
  }
}
assert.equal(jobs.length, arms.length * scenarios.length * repeats);
write(path.join(scratch, 'capture-audit.json'), { passed: true, checks });
write(path.join(scratch, 'manifest.json'), { arms, scenarios, repeats, jobs, sourceSha: extra.sourceSha,
  sdk: extra.sdk, initialLimitBytes: 12000,
  captureReuse: 'Two independent producer captures per scenario and arm; each is used by two agent trials.',
  clippingSource: 'Harness cap, not measured native tool limit',
  noRetry: 'mixed and short run the fixture first-attempt failure without the Retry extension.',
});
console.log(`Prepared ${jobs.length} source-free trials from ${checks.length * 2} real MTP captures.`);
