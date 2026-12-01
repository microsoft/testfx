import fs from 'node:fs';
import path from 'node:path';
import assert from 'node:assert/strict';
import { createHash } from 'node:crypto';

const scratch = path.resolve(process.argv[2]);
const previous = path.resolve(process.argv[3]);
const p = JSON.parse(fs.readFileSync(path.join(scratch, 'provenance.json'), 'utf8').replace(/^\uFEFF/, ''));
const hash = (file, algo, encoding) => createHash(algo).update(fs.readFileSync(file)).digest(encoding);
const files = [];
for (const kind of ['vstest', 'mtp-direct', 'mtp-sdk']) {
  const global = JSON.parse(fs.readFileSync(path.join(scratch, kind, 'global.json'), 'utf8').replace(/^\uFEFF/, ''));
  assert.equal(global.sdk.version, p.sdk);
  assert.equal(global.test?.runner ?? null, kind === 'mtp-sdk' ? 'Microsoft.Testing.Platform' : null);
  const packages = p.resolved[kind].packages;
  for (const id of ['MSTest.TestAdapter/5.0.0-dev', 'MSTest.TestFramework/5.0.0-dev'])
    assert.ok(packages.find(x => x.identity === id), `${kind}: ${id}`);
  assert.equal(packages.some(x => x.identity.startsWith('Microsoft.NET.Test.Sdk/')), kind === 'vstest');
  assert.ok(!packages.some(x => /^Microsoft\.Testing\.Extensions\.(TrxReport|CtrfReport|Retry)\//.test(x.identity)),
    `${kind} must not reference report or retry extension`);
  for (const item of packages) {
    if (!item.sha512) continue;
    const [id, version] = item.identity.split('/');
    const nupkg = path.join(p.environment.NUGET_PACKAGES, ...item.path.split('/'), `${id.toLowerCase()}.${version.toLowerCase()}.nupkg`);
    const archiveSha512 = hash(nupkg, 'sha512', 'base64');
    const metadata = JSON.parse(fs.readFileSync(path.join(path.dirname(nupkg), '.nupkg.metadata'), 'utf8'));
    assert.equal(metadata.contentHash, item.sha512);
    assert.equal(fs.readFileSync(`${nupkg}.sha512`, 'utf8').trim(), archiveSha512);
    if (/^(MSTest\.TestAdapter|MSTest\.TestFramework|Microsoft\.Testing\.Platform)\//.test(item.identity))
      assert.equal(hash(path.join(p.shipping, `${id}.${version}.nupkg`), 'sha512', 'base64'), archiveSha512);
    files.push({ kind, identity: item.identity, archive: nupkg, contentHash: item.sha512, archiveSha512,
      contentHashEqualsArchive: item.sha512 === archiveSha512, source: metadata.source });
  }
  for (const file of ['Fixture.cs', 'bin\\Debug\\net10.0\\MSTest.TestAdapter.dll',
    'bin\\Debug\\net10.0\\MSTest.TestFramework.dll']) {
    const filePath = path.join(scratch, kind, file);
    const priorPath = path.join(previous, 'mtp', file);
    assert.equal(hash(filePath, 'sha256', 'hex'), hash(priorPath, 'sha256', 'hex'), `${kind} must match previous ${file}`);
    files.push({ kind, file: filePath, previous: priorPath, sha256: hash(filePath, 'sha256', 'hex') });
  }
}
for (const run of p.runs) {
  assert.ok(run.environment.BENCH_CASE === run.case && run.environment.BENCH_STATE_DIRECTORY === run.directory);
  assert.ok(run.environment.TESTINGPLATFORM_LOGICAL_RUN_ID);
  const output = path.join(scratch, run.arm, 'bin', 'Debug', 'net10.0').toLowerCase() + path.sep;
  for (const b of run.loadedBinaries) {
    assert.ok(b.path.toLowerCase().startsWith(output), `Unexpected loaded binary ${b.path}`);
    assert.equal(hash(b.path, 'sha256', 'hex').toUpperCase(), b.sha256);
  }
  const names = run.loadedBinaries.map(b => path.basename(b.path));
  assert.ok(names.includes('MSTest.TestFramework.dll') && names.includes('MSTest.TestAdapter.dll'));
  assert.ok(!names.some(n => ['Microsoft.Testing.Extensions.TrxReport.dll',
    'Microsoft.Testing.Extensions.CtrfReport.dll', 'Microsoft.Testing.Extensions.Retry.dll'].includes(n)));
  if (run.arm === 'vstest') {
    assert.ok(names.includes('Microsoft.VisualStudio.TestPlatform.Common.dll'));
    assert.ok(!names.includes('Microsoft.Testing.Platform.dll'));
    assert.deepEqual(run.command.slice(1).filter(x => x.startsWith('--')), ['--no-build']);
  } else {
    assert.ok(names.includes('Microsoft.Testing.Platform.dll'));
    if (run.arm === 'mtp-direct') assert.equal(run.command.length, 2, 'Direct host has no test-host options');
    else assert.deepEqual(run.command.slice(1).filter(x => x.startsWith('--')), ['--no-build']);
  }
}
fs.writeFileSync(path.join(scratch, 'provenance-audit.json'), JSON.stringify({ passed: true, runs: p.runs.length, files }, null, 2));
console.log(`PASS source/package/loaded-binary and default-command audit: ${p.runs.length} captures`);
