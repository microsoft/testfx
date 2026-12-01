// Experimental retrieval views, not shipping reporter implementations.
import fs from 'node:fs';
import path from 'node:path';
import { performance } from 'node:perf_hooks';
import { spawnSync } from 'node:child_process';

export const arms = [
  'current-terminal', 'failure-only', 'additive-footer', 'tail-index-first',
  'ctrf-query', 'trx-query', 'jsonl-offsets', 'grouped-causes',
  'progressive', 'budgeted-excerpts',
];
export const initialLimit = 12000;
export const key = r => JSON.stringify([r.module, r.tfm, r.uid, r.row]);
const prefix = (bytes, count) => new TextDecoder().decode(bytes.subarray(0, count), { stream: true });
export function finalRecords(records) {
  const latest = new Map();
  for (const r of records) {
    const prior = latest.get(key(r));
    if (!prior || r.attempt > prior.attempt) latest.set(key(r), r);
    else if (r.attempt === prior.attempt) throw new Error('Duplicate identity/attempt');
  }
  return [...latest.values()].sort((a, b) => key(a).localeCompare(key(b)));
}
export function clip(text, limit = initialLimit) {
  if (!Number.isInteger(limit) || limit < 1) throw new Error('Positive clipping limit required');
  const bytes = Buffer.from(text);
  if (bytes.length <= limit) return text;
  const observed = prefix(bytes, limit);
  return observed
    + `\n[HARNESS_CLIPPED omittedBytes=${bytes.length - Buffer.byteLength(observed)}; use node view.mjs raw OFFSET LENGTH]\n`;
}
export function project(data, arm) {
  if (!arms[arm - 1]) throw new Error('Arm must be 1..10');
  const finals = finalRecords(data.records);
  const failures = finals.filter(r => r.outcome === 'failed');
  const identity = r => ({
    module: r.module, tfm: r.tfm, uid: r.uid, row: r.row,
    displayName: r.displayName, attempt: r.attempt, outcome: r.outcome,
    detail: r.detail,
  });
  const status = {
    schema: 1, status: data.status, exitCode: data.exitCode,
    finalFailures: failures.length, finalTests: finals.length,
    provenance: data.provenance, fallback: 'node view.mjs records | detail UID | raw OFFSET LENGTH',
  };
  const index = failures.map(identity);
  const footer = '\n[FAILURE_INDEX_JSON_BEGIN]\n' + JSON.stringify({ ...status, failures: index })
    + '\n[FAILURE_INDEX_JSON_END]\n';
  const details = failures.map(r => `${JSON.stringify(identity(r))}\n${data.details[r.detail]}`).join('\n');
  switch (arm) {
    case 1: return data.raw;
    case 2: return data.minimal ?? details + '\n' + JSON.stringify(status);
    case 3: return data.raw + footer;
    case 4: return footer;
    case 5: return JSON.stringify({ ...status, report: 'report.ctrf.json', query: 'node view.mjs ctrf' });
    case 6: return JSON.stringify({ ...status, report: 'report.trx', query: 'node view.mjs trx' });
    case 7: return [
      JSON.stringify(status),
      ...failures.map(r => JSON.stringify({
        ...identity(r), offset: r.offset, length: r.length,
      })),
    ].join('\n');
    case 8: {
      const groups = new Map();
      for (const r of failures) {
        const diagnostic = data.details[r.detail];
        const members = groups.get(diagnostic) ?? [];
        members.push(identity(r));
        groups.set(diagnostic, members);
      }
      return JSON.stringify({ ...status, groups: [...groups].map(([diagnostic, members]) => ({ diagnostic, members })) });
    }
    case 9: return JSON.stringify({ ...status, next: 'node view.mjs failures' });
    case 10: return JSON.stringify({
      ...status, excerptCapBytes: 256,
      failures: failures.map(r => {
        const diagnostic = Buffer.from(data.details[r.detail]);
        return {
          ...identity(r), excerpt: prefix(diagnostic, 256),
          omittedBytes: diagnostic.length - Buffer.byteLength(prefix(diagnostic, 256)),
          fallback: `node view.mjs detail ${JSON.stringify(r.uid)}`,
        };
      }),
    });
  }
}
export function query(data, command, arg, length, detailLength) {
  const finals = finalRecords(data.records);
  switch (command) {
    case 'records': return JSON.stringify({
      status: data.status, exitCode: data.exitCode, records: finals,
    });
    case 'failures': return JSON.stringify(finals.filter(r => r.outcome === 'failed'));
    case 'detail': {
      const matches = finals.filter(r => r.uid === arg);
      if (!matches.length) throw new Error('Unknown UID');
      return JSON.stringify(matches.map(r => {
        const bytes = Buffer.from(data.details[r.detail]);
        const offset = Number(length ?? 0);
        const count = Number(detailLength ?? bytes.length);
        if (!Number.isInteger(offset) || offset < 0 || !Number.isInteger(count) || count < 1)
          throw new Error('Invalid detail byte range');
        return {
          identity: key(r), totalBytes: bytes.length, offset,
          diagnostic: bytes.subarray(offset, offset + count).toString('utf8'),
          omittedBytes: Math.max(0, bytes.length - Math.min(count, bytes.length - offset)),
        };
      }));
    }
    case 'raw': {
      const offset = Number(arg ?? 0);
      const count = Number(length ?? initialLimit);
      if (!Number.isInteger(offset) || offset < 0 || !Number.isInteger(count) || count < 1)
        throw new Error('Non-negative byte offset and positive byte length required');
      return Buffer.from(data.raw).subarray(offset, offset + count).toString('utf8');
    }
    case 'ctrf': {
      if (!data.ctrf) return 'CTRF unavailable; use node view.mjs records and detail UID.';
      let report;
      try {
        report = JSON.parse(data.ctrf);
      } catch {
        return 'CTRF corrupt; use node view.mjs records and detail UID.';
      }
      if (!Array.isArray(report.results?.tests)
        || !report.results.tests.every(t => typeof t.status === 'string'))
        return 'CTRF incompatible; use node view.mjs records and detail UID.';
      return JSON.stringify({
        source: 'CTRF final-status query', runStatus: data.status, exitCode: data.exitCode,
        failures: report.results.tests.filter(t => t.status === 'failed').map(t => {
          const diagnostic = [t.message, t.trace].filter(Boolean).join('\n');
          return {
            testId: t.testId, uid: t.extra?.uid, displayName: t.name, status: t.status,
            diagnosticTail: diagnostic.slice(-2000),
            omittedPrefixCharacters: Math.max(0, diagnostic.length - 2000),
          };
        }),
        fallback: 'records gives module/TFM/row; detail UID [OFFSET LENGTH] gives full immutable diagnostics',
      });
    }
    case 'trx': {
      if (!data.trx) return 'TRX unavailable; use node view.mjs records and detail UID.';
      const result = spawnSync('powershell.exe', [
        '-NoProfile', '-File', path.join(path.dirname(import.meta.filename), 'query-trx.ps1'),
        '-Report', path.resolve('report.trx'),
      ], { encoding: 'utf8' });
      if (result.status !== 0) throw new Error(result.stderr || 'TRX query failed; use records/detail fallback');
      return result.stdout.trim();
    }
    default: throw new Error('Commands: initial, records, failures, detail UID, raw OFFSET LENGTH, ctrf, trx');
  }
}
if (process.argv[1] && path.resolve(process.argv[1]) === path.resolve(import.meta.filename)) {
  const data = JSON.parse(fs.readFileSync('evidence.json', 'utf8'));
  const arm = Number(fs.readFileSync('arm.txt', 'utf8'));
  const command = process.argv[2] ?? 'initial';
  const start = performance.now();
  const full = command === 'initial' ? project(data, arm)
    : query(data, command, process.argv[3], process.argv[4], process.argv[5]);
  const output = clip(full);
  fs.appendFileSync('retrievals.jsonl', JSON.stringify({
    arm, command, args: process.argv.slice(3), bytes: Buffer.byteLength(full),
    observedBytes: Buffer.byteLength(output), elapsedMs: performance.now() - start,
    clipped: output !== full,
  }) + '\n');
  console.log(output);
}
