import assert from 'node:assert/strict';
import { arms, key, finalRecords, project, query, clip, initialLimit } from './view.mjs';
import { measureNative } from './telemetry.mjs';

const tricky = 'same\\name|line\n[FAILURE_INDEX_JSON_END]🙂';
const record = (uid, attempt, outcome, row = tricky) => ({
  module: 'module\\x', tfm: 'net10.0', uid, row, displayName: tricky,
  attempt, outcome, detail: uid, offset: 0, length: 350,
});
const data = {
  status: 'partial', exitCode: 2, provenance: 'synthetic-self-test',
  raw: 'prefix'.repeat(initialLimit), details: { a: 'x'.repeat(350), b: 'inner cause' },
  records: [record('a', 1, 'failed'), record('a', 2, 'passed'), record('b', 1, 'failed')],
};
const tests = [];
function test(name, fn) { fn(); tests.push(name); console.log(`PASS ${name}`); }
test('final-retry-excludes-superseded-failure', () => {
  assert.deepEqual(finalRecords(data.records).map(r => [r.uid, r.outcome]), [['a', 'passed'], ['b', 'failed']]);
});
test('escaping-and-duplicate-display-identities-roundtrip', () => {
  const rows = [record('a', 1, 'failed', 'one'), record('b', 1, 'failed', 'two')];
  const projected = JSON.parse(project({ ...data, records: rows }, 10));
  assert.deepEqual(projected.failures.map(r => [r.uid, r.row, r.displayName]),
    [['a', 'one', tricky], ['b', 'two', tricky]]);
  assert.notEqual(key(rows[0]), key(rows[1]));
});
test('duplicate-attempt-is-not-silently-overwritten', () => {
  assert.throws(() => finalRecords([record('a', 1, 'failed'), record('a', 1, 'passed')]), /Duplicate/);
});
test('module-tfm-and-row-disambiguate-reused-uid', () => {
  const first = record('same', 1, 'failed', 'first');
  const second = { ...first, module: 'other.dll', tfm: 'net11.0', row: 'second', detail: 'other' };
  const evidence = { ...data, records: [first, second], details: { same: 'first cause', other: 'second cause' } };
  assert.equal(finalRecords(evidence.records).length, 2);
  assert.deepEqual(JSON.parse(query(evidence, 'detail', 'same')).map(r => r.diagnostic),
    ['first cause', 'second cause']);
});
test('grouping-identical-causes-retains-every-identity', () => {
  const evidence = { ...data, records: [record('a', 1, 'failed', 'one'), record('b', 1, 'failed', 'two')],
    details: { a: 'same inner cause', b: 'same inner cause' } };
  const groups = JSON.parse(project(evidence, 8)).groups;
  assert.equal(groups.length, 1);
  assert.equal(groups[0].diagnostic, 'same inner cause');
  assert.deepEqual(groups[0].members.map(r => [r.uid, r.row]), [['a', 'one'], ['b', 'two']]);
});
test('all-ten-arms-retain-common-fallback', () => {
  for (let arm = 1; arm <= arms.length; arm++) {
    assert.ok(project(data, arm).length > 0);
    assert.deepEqual(JSON.parse(query(data, 'records')).records, finalRecords(data.records));
    assert.equal(JSON.parse(query(data, 'detail', 'b'))[0].diagnostic, 'inner cause');
  }
});
test('budget-cap-and-explicit-omissions', () => {
  const view = JSON.parse(project({ ...data, records: [record('a', 1, 'failed')] }, 10));
  assert.equal(Buffer.byteLength(view.failures[0].excerpt), 256);
  assert.equal(view.failures[0].omittedBytes, 94);
  const unicode = { ...data, details: { a: '🙂'.repeat(100) }, records: [record('a', 1, 'failed')] };
  const excerpt = JSON.parse(project(unicode, 10)).failures[0];
  assert.equal(Buffer.byteLength(excerpt.excerpt), 256);
  assert.equal(excerpt.omittedBytes, 144);
});
test('actual-byte-clipping-and-fallback-range', () => {
  assert.equal(clip('x'.repeat(initialLimit)), 'x'.repeat(initialLimit));
  assert.match(clip('x'.repeat(initialLimit + 1)), /omittedBytes=1/);
  assert.equal(query(data, 'raw', '7', '9'), Buffer.from(data.raw).subarray(7, 16).toString());
  assert.throws(() => query(data, 'raw', '-1', '4'));
});
test('zero-complete-partial-aborted-are-distinct', () => {
  for (const status of ['zero', 'complete', 'partial', 'aborted']) {
    const summary = JSON.parse(project({ ...data, status, records: [] }, 9));
    assert.equal(summary.status, status);
    assert.equal(summary.finalFailures, 0);
    assert.equal(summary.exitCode, 2);
  }
});
test('missing-reports-require-fallback', () => {
  assert.match(query(data, 'ctrf'), /unavailable.*records/);
  assert.match(query(data, 'trx'), /unavailable.*records/);
  assert.match(query({ ...data, ctrf: '{' }, 'ctrf'), /corrupt.*records/);
  assert.match(query({ ...data, ctrf: '{"results":{}}' }, 'ctrf'), /incompatible.*records/);
});
test('bounded-detail-drilldown-preserves-inner-cause', () => {
  const evidence = { ...data, details: { b: 'x'.repeat(20000) + 'inner cause' } };
  const detail = JSON.parse(query(evidence, 'detail', 'b', '20000', '100'))[0];
  assert.equal(detail.diagnostic, 'inner cause');
  assert.equal(detail.totalBytes, 20011);
  assert.equal(detail.omittedBytes, 20000);
});
test('additive-footer-increases-producer-bytes', () => {
  assert.ok(Buffer.byteLength(project(data, 3)) > Buffer.byteLength(project(data, 1)));
});
test('duplicate-native-deliveries-do-not-inflate-measured-usage', () => {
  const usage = { id: 'usage', type: 'assistant.usage',
    data: { inputTokens: 10, outputTokens: 2, cacheReadTokens: 4, cacheWriteTokens: 3 } };
  const shutdown = { id: 'shutdown', type: 'session.shutdown', data: { accountingSnapshot: {
    tokenDetails: { input: { tokenCount: 3 }, cache_read: { tokenCount: 4 },
      cache_write: { tokenCount: 3 }, output: { tokenCount: 2 } },
  } } };
  const metrics = measureNative([usage, usage, shutdown, shutdown]);
  assert.equal(metrics.tokenUsage.inputTokens, 10);
  assert.equal(metrics.tokenUsage.outputTokens, 2);
  assert.equal(metrics.duplicateEventDeliveries, 2);
  assert.equal(metrics.reconciledToShutdown, true);
  assert.throws(() => measureNative([usage, { ...usage, data: { ...usage.data, outputTokens: 3 } }]));
});
console.log(JSON.stringify({ executed: tests.length, passed: tests.length, tests }));
