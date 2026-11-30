import fs from 'node:fs';
import { spawnSync } from 'node:child_process';
import { performance } from 'node:perf_hooks';

const [log, executable, ...args] = process.argv.slice(2);
const fd = fs.openSync(log, 'wx');
let result;
const start = performance.now();
try {
  result = spawnSync(executable, args, { stdio: ['ignore', fd, fd], windowsHide: true });
} finally {
  fs.closeSync(fd);
}
if (result.error || result.signal || result.status === null) {
  throw result.error ?? new Error(`Process terminated by ${result.signal}`);
}
console.log(JSON.stringify({ exitCode: result.status, elapsedMs: performance.now() - start }));
