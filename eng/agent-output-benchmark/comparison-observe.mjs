import fs from 'node:fs';

const limit = 12000;
const [command = 'initial', id, offsetArg, lengthArg] = process.argv.slice(2);
const arm = fs.readFileSync('arm.txt', 'utf8').trim();
let bytes;
if (command === 'initial') {
  bytes = fs.readFileSync(arm === 'vstest' ? 'terminal.txt' : 'initial.txt');
} else if (command === 'raw') {
  const raw = fs.readFileSync('terminal.txt');
  const offset = Number(id ?? 0);
  const length = Number(offsetArg ?? limit);
  if (!Number.isInteger(offset) || offset < 0 || !Number.isInteger(length) || length < 1)
    throw new Error('Invalid byte range');
  bytes = raw.subarray(offset, offset + length);
} else if (command === 'detail' && arm !== 'vstest') {
  const records = JSON.parse(fs.readFileSync('lookup.json', 'utf8'));
  const record = records.find(r => r.testId === id);
  if (!record) throw new Error('Unknown TRX testId');
  const offset = Number(offsetArg ?? 0);
  const length = Number(lengthArg ?? record.length);
  if (!Number.isInteger(offset) || offset < 0 || !Number.isInteger(length) || length < 1)
    throw new Error('Invalid detail range');
  const file = fs.readFileSync('details.bin');
  bytes = file.subarray(record.offset + offset, record.offset + Math.min(record.length, offset + length));
} else {
  throw new Error('Commands: initial, raw OFFSET LENGTH, or candidate detail TEST_ID OFFSET LENGTH');
}
const text = new TextDecoder().decode(bytes.subarray(0, limit), { stream: bytes.length > limit });
const clipped = bytes.length > limit;
fs.appendFileSync('retrievals.jsonl', JSON.stringify({
  arm, command, args: process.argv.slice(3), sourceBytes: bytes.length,
  observedBytes: Buffer.byteLength(text), clipped,
}) + '\n');
process.stdout.write(text);
if (clipped) process.stdout.write(`\n[HARNESS_CLIPPED omittedBytes=${bytes.length - Buffer.byteLength(text)}; full evidence retained locally]\n`);
