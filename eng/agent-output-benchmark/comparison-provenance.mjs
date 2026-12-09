import fs from 'node:fs';
import path from 'node:path';
import assert from 'node:assert/strict';
import { createHash } from 'node:crypto';

const scratch = path.resolve(process.argv[2]);
const p = JSON.parse(fs.readFileSync(path.join(scratch, 'provenance.json'), 'utf8').replace(/^\uFEFF/, ''));
const digest = (file, algorithm, encoding) => createHash(algorithm).update(fs.readFileSync(file)).digest(encoding);
const files = [];
for (const kind of ['vstest', 'mtp']) {
  const packages = p.resolved[kind].packages;
  for (const required of ['MSTest.TestFramework/5.0.0-dev', 'MSTest.TestAdapter/5.0.0-dev',
    kind === 'vstest' ? 'Microsoft.NET.Test.Sdk/17.14.1' : 'Microsoft.Testing.Extensions.TrxReport/3.0.0-dev']) {
    assert.ok(packages.find(x => x.identity === required), `${kind}: ${required}`);
  }
  assert.ok(!packages.some(x => x.identity.startsWith('Microsoft.Testing.Extensions.Retry/')), 'No MTP retry extension');
  for (const item of packages) {
    if (!item.sha512) continue;
    const [id, version] = item.identity.split('/');
    const nupkg = path.join(p.environment.NUGET_PACKAGES, ...item.path.split('/'), `${id.toLowerCase()}.${version.toLowerCase()}.nupkg`);
    assert.ok(fs.existsSync(nupkg), `Missing resolved archive ${nupkg}`);
    const actualSha512 = digest(nupkg, 'sha512', 'base64');
    const metadata = JSON.parse(fs.readFileSync(path.join(path.dirname(nupkg), '.nupkg.metadata'), 'utf8'));
    assert.equal(metadata.contentHash, item.sha512, `Resolved content hash mismatch ${item.identity}`);
    assert.equal(fs.readFileSync(`${nupkg}.sha512`, 'utf8').trim(), actualSha512, `Archive hash mismatch ${item.identity}`);
    if (/^(MSTest\.TestAdapter|MSTest\.TestFramework|Microsoft\.Testing\.Platform|Microsoft\.Testing\.Extensions\.TrxReport)\//.test(item.identity)) {
      const shipping = path.join(path.dirname(scratch), 'shipping', `${id}.${version}.nupkg`);
      assert.equal(digest(shipping, 'sha512', 'base64'), actualSha512, `Shipping archive mismatch ${item.identity}`);
    }
    files.push({ kind, identity: item.identity, archive: nupkg, contentHash: item.sha512,
      archiveSha512: actualSha512, contentHashEqualsArchive: actualSha512 === item.sha512, source: metadata.source });
  }
}
for (const file of ['Fixture.cs', 'bin\\Debug\\net10.0\\MSTest.TestAdapter.dll', 'bin\\Debug\\net10.0\\MSTest.TestFramework.dll']) {
  const v = path.join(scratch, 'vstest', file);
  const m = path.join(scratch, 'mtp', file);
  assert.equal(digest(v, 'sha256', 'hex'), digest(m, 'sha256', 'hex'), `Matched source or binary ${file}`);
  files.push({ identity: file, vstest: v, mtp: m, sha256: digest(v, 'sha256', 'hex') });
}
for (const run of p.runs) {
  const kind = run.arm === 'vstest' ? 'vstest' : 'mtp';
  const output = path.join(scratch, kind, 'bin', 'Debug', 'net10.0').toLowerCase() + path.sep;
  for (const binary of run.loadedBinaries) {
    assert.ok(binary.path.toLowerCase().startsWith(output), `Unexpected loaded binary ${binary.path}`);
    assert.equal(digest(binary.path, 'sha256', 'hex').toUpperCase(), binary.sha256);
  }
  assert.ok(run.loadedBinaries.some(b => b.path.endsWith('MSTest.TestFramework.dll')));
  assert.ok(run.loadedBinaries.some(b => b.path.endsWith('MSTest.TestAdapter.dll')));
  if (kind === 'vstest') {
    assert.ok(run.loadedBinaries.some(b => b.path.endsWith('Microsoft.VisualStudio.TestPlatform.Common.dll')));
    assert.ok(!run.loadedBinaries.some(b => b.path.endsWith('Microsoft.Testing.Platform.dll')));
    assert.deepEqual(run.command.slice(1).filter(x => x.startsWith('--')), ['--no-build']);
  } else {
    assert.ok(run.loadedBinaries.some(b => b.path.endsWith('Microsoft.Testing.Platform.dll')));
    assert.ok(run.loadedBinaries.some(b => b.path.endsWith('Microsoft.Testing.Extensions.TrxReport.dll')));
  }
}
fs.writeFileSync(path.join(scratch, 'provenance-audit.json'), JSON.stringify({ passed: true, runs: p.runs.length, files }, null, 2));
console.log(`PASS package hashes, loaded binaries and matching source: ${p.runs.length} captures`);
