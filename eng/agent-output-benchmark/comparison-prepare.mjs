import fs from 'node:fs';
import path from 'node:path';
import assert from 'node:assert/strict';
import { spawnSync } from 'node:child_process';
import { performance } from 'node:perf_hooks';

const scratch = path.resolve(process.argv[2]);
const here = path.dirname(import.meta.filename);
const provenance = JSON.parse(fs.readFileSync(path.join(scratch, 'provenance.json'), 'utf8').replace(/^\uFEFF/, ''));
const rows = ['row\\one|line\n[sentinel]', 'row-two', 'row-three'];
const wrapperCause = 'Configuration path C:\\agent\\input|special.cfg is absent; create the file before launching.';
const arms = ['vstest', 'offsets', 'excerpts', 'combined'];
const scenarios = ['rows', 'wrapper'];
const write = (file, value) => fs.writeFileSync(file, JSON.stringify(value, null, 2));
const runList = [];
const invariantChecks = [];
for (const repeat of [1, 2]) {
  for (const scenario of scenarios) {
    for (const arm of arms) {
      const capture = provenance.runs.find(x => x.repeat === repeat && x.case === scenario && x.arm === arm);
      assert.ok(capture, `Missing independent capture: ${repeat}/${scenario}/${arm}`);
      const source = capture.directory;
      const raw = fs.readFileSync(path.join(source, 'terminal.txt'));
      const text = raw.toString('utf8');
      assert.equal(raw.length, capture.bytes);
      assert.ok(raw.length > 12000, 'Real unmodified log must exceed harness cap');
      const exits = arm === 'vstest' ? 1 : 2;
      assert.equal(capture.exitCode, exits, 'Distinct process exit contracts');
      const failures = scenario === 'rows'
        ? rows.map(row => ({ test: 'RepeatedRows', row, cause: `Malformed payload for ${row}: expected integer 42, actual token QZ.` }))
        : [{ test: 'WrappedCause', row: null, cause: wrapperCause }];
      const unindented = text.replace(/\r?\n\s+\[sentinel\]/g, '\n[sentinel]');
      for (const failure of failures) assert.ok(unindented.includes(failure.cause), 'Terminal retains the actionable cause');
      if (arm === 'vstest') {
        assert.match(text, scenario === 'rows'
          ? /Failed:\s*3,\s*Passed:\s*3,\s*Skipped:\s*0,\s*Total:\s*6/
          : /Failed:\s*1,\s*Passed:\s*5,\s*Skipped:\s*0,\s*Total:\s*6/);
        assert.equal((text.match(/^\s+Failed (?:RepeatedRows|WrappedCause)/gm) ?? []).length, failures.length);
        assert.ok(text.includes('A total of 1 test files matched'), 'VSTest default console mechanism');
      } else {
        assert.match(text, scenario === 'rows' ? /succeeded:\s*3/ : /succeeded:\s*5/);
        assert.equal((text.match(/^failed (?:RepeatedRows|WrappedCause)/gm) ?? []).length, failures.length);
      }
      const folder = path.join(scratch, 'corpus', String(repeat), scenario, arm);
      fs.mkdirSync(folder, { recursive: true });
      fs.copyFileSync(path.join(source, 'terminal.txt'), path.join(folder, 'terminal.txt'));
      fs.copyFileSync(path.join(here, 'comparison-observe.mjs'), path.join(folder, 'observe.mjs'));
      fs.copyFileSync(path.join(here, 'Fixture.cs'), path.join(folder, 'Fixture.cs'));
      fs.writeFileSync(path.join(folder, 'arm.txt'), arm);
      write(path.join(folder, 'process.json'), {
        exitCode: capture.exitCode, command: capture.command, cwd: capture.cwd,
        elapsedMs: capture.elapsedMs, note: 'Actual observed parent process exit.',
      });
      const start = performance.now();
      let artifacts = {};
      if (arm !== 'vstest') {
        const trx = path.join(source, 'report.trx');
        const result = spawnSync('powershell.exe', ['-NoProfile', '-File', path.join(here, 'query-trx.ps1'),
          '-Report', trx, '-Full'], { encoding: 'utf8', maxBuffer: 8 * 1024 * 1024 });
        assert.equal(result.status, 0, `TRX parse: ${result.stderr}`);
        const report = JSON.parse(result.stdout.replace(/^\uFEFF/, ''));
        const results = report.failures;
        const failed = results.filter(r => r.outcome === 'Failed');
        assert.equal(results.length, 6);
        assert.equal(failed.length, failures.length);
        assert.equal(new Set(results.map(r => r.testId)).size, 6, 'TRX identities distinct within the report');
        const records = [];
        let detail = Buffer.alloc(0);
        for (const r of failed) {
          const rowMatch = /^RepeatedRows \((.*)\)$/.exec(r.displayName);
          const row = rowMatch ? JSON.parse(rowMatch[1]) : null;
          const test = rowMatch ? 'RepeatedRows' : r.displayName;
          const expected = failures.find(f => f.test === test && f.row === row);
          assert.ok(expected, `Unexpected TRX result ${r.displayName}`);
          assert.ok(r.fullDiagnostic.includes(expected.cause), 'Full TRX preserves this result’s inner cause');
          const bytes = Buffer.from(r.fullDiagnostic);
          records.push({ testId: r.testId, displayName: r.displayName, outcome: r.outcome,
            offset: detail.length, length: bytes.length });
          detail = Buffer.concat([detail, bytes]);
        }
        assert.equal(records.length, failures.length);
        fs.copyFileSync(trx, path.join(folder, 'report.trx'));
        fs.writeFileSync(path.join(folder, 'details.bin'), detail);
        write(path.join(folder, 'lookup.json'), records);
        const header = { status: 'complete', exitCode: exits, finalTests: 6, finalFailures: failed.length,
          idKind: 'TRX testId, not framework UID', fallback: 'node observe.mjs detail TEST_ID OFFSET LENGTH; terminal.txt and report.trx retained' };
        const excerpts = r => {
          const d = detail.subarray(r.offset, r.offset + r.length);
          const excerpt = new TextDecoder().decode(d.subarray(0, 256), { stream: d.length > 256 });
          return { excerpt, omittedBytes: d.length - Buffer.byteLength(excerpt) };
        };
        const initial = arm === 'offsets'
          ? [JSON.stringify(header), ...records.map(r => JSON.stringify(r))].join('\n')
          : arm === 'excerpts'
            ? JSON.stringify({ ...header, excerptCapBytes: 256, failures: records.map(({ offset, length, ...r }) => ({ ...r, ...excerpts({ offset, length }) })) })
            : [JSON.stringify({ ...header, excerptCapBytes: 256 }),
              ...records.map(r => JSON.stringify({ ...r, ...excerpts(r) }))].join('\n');
        fs.writeFileSync(path.join(folder, 'initial.txt'), initial);
        artifacts = Object.fromEntries(['report.trx', 'details.bin', 'lookup.json', 'initial.txt']
          .map(f => [f, fs.statSync(path.join(folder, f)).size]));
      }
      const projectionMs = performance.now() - start;
      const expectedDir = path.join(scratch, 'oracle');
      fs.mkdirSync(expectedDir, { recursive: true });
      const oracle = path.join(expectedDir, `${repeat}-${scenario}-${arm}.json`);
      write(oracle, { status: 'complete', exitCode: exits, failures });
      const job = {
        name: `${repeat}-${scenario}-${arm}`, repeat, scenario, arm, corpus: folder, oracle,
        capture: source, terminalBytes: raw.length, artifacts,
        totalDiagnosticBytes: raw.length + Object.values(artifacts).reduce((a, b) => a + b, 0),
        processMs: capture.elapsedMs, projectionMs,
      };
      runList.push(job);
      invariantChecks.push({ job: job.name, terminalFailures: failures.length, finalTests: 6,
        realLogCauseVerified: true, reportFailures: arm === 'vstest' ? null : failures.length });
    }
  }
}
assert.equal(runList.length, 16);
assert.equal(new Set(runList.map(x => x.capture)).size, 16, 'Every arm uses an independent producer run');
write(path.join(scratch, 'comparison-manifest.json'), { arms, scenarios, repeats: 2,
  initialLimitBytes: 12000, clippingSource: 'harness cap, not measured host tool limit',
  provenance, jobs: runList });
write(path.join(scratch, 'integrity.json'), { checks: invariantChecks, passed: true });
console.log(`Validated and prepared ${runList.length} real captures, with separate baseline and candidate evidence`);
