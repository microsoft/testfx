import fs from 'node:fs';
import { spawnSync } from 'node:child_process';
import { performance } from 'node:perf_hooks';

const [stdoutPath, stderrPath, executable, ...args] = process.argv.slice(2);
const stdout = fs.openSync(stdoutPath, 'wx');
const stderr = fs.openSync(stderrPath, 'wx');
const start = performance.now();
let result;
try {
  result = spawnSync(executable, args, { stdio: ['ignore', stdout, stderr], windowsHide: true });
} finally {
  fs.closeSync(stdout);
  fs.closeSync(stderr);
}
if (result.error || result.signal || result.status === null)
  throw result.error ?? new Error(`Process terminated: ${result.signal}`);
console.log(JSON.stringify({ exitCode: result.status, elapsedMs: performance.now() - start }));
