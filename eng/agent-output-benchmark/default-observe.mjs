import fs from 'node:fs';

const limit = 12000;
const [command = 'initial', stream = 'stdout', offsetArg = '0', lengthArg = String(limit)] = process.argv.slice(2);
let bytes;
if (command === 'initial') {
  bytes = fs.readFileSync('stdout.txt');
} else if (command === 'raw' && ['stdout', 'stderr'].includes(stream)) {
  const offset = Number(offsetArg);
  const length = Number(lengthArg);
  if (!Number.isInteger(offset) || offset < 0 || !Number.isInteger(length) || length < 1)
    throw new Error('Invalid byte range');
  bytes = fs.readFileSync(`${stream}.txt`).subarray(offset, offset + length);
} else {
  throw new Error('Commands: initial or raw stdout|stderr OFFSET LENGTH');
}
const text = new TextDecoder().decode(bytes.subarray(0, limit), { stream: bytes.length > limit });
fs.appendFileSync('retrievals.jsonl', JSON.stringify({
  command, args: process.argv.slice(3), sourceBytes: bytes.length,
  observedBytes: Buffer.byteLength(text), clipped: bytes.length > limit,
}) + '\n');
process.stdout.write(text);
if (bytes.length > limit)
  process.stdout.write(`\n[HARNESS_CLIPPED omittedBytes=${bytes.length - Buffer.byteLength(text)}; complete stream retained]\n`);
if (command === 'initial')
  process.stdout.write(`\n[stderr.txt contains ${fs.statSync('stderr.txt').size} bytes; full separate stream retained]\n`);
