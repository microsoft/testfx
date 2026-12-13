import assert from 'node:assert/strict';
import path from 'node:path';
import {
  assertWorkspaceInputsUnmodified,
  benchmarkExitCode,
  dotnetExecutablePath,
} from './benchmark-shipped-projection-contracts.mjs';

const test = (name, action) => {
  action();
  console.log(`PASS ${name}`);
};

const corpus = path.resolve('self-test-corpus');
const workspace = path.resolve('self-test-workspace');
const inputNames = ['arm.txt', 'observe.mjs', 'process.json', 'projection.jsonl', 'terminal.txt'];
const createFileSystem = () => {
  const files = new Map();
  for (const name of inputNames) {
    files.set(path.join(corpus, name), Buffer.from(`original ${name}`));
    files.set(path.join(workspace, name), Buffer.from(`original ${name}`));
  }

  return {
    files,
    readdirSync: directory => {
      assert.equal(directory, corpus);
      return inputNames;
    },
    existsSync: file => files.has(file),
    readFileSync: file => {
      assert.ok(files.has(file), `Unexpected read ${file}`);
      return files.get(file);
    },
  };
};

test('workspace-inputs-must-match-original-corpus', () => {
  const fileSystem = createFileSystem();
  assertWorkspaceInputsUnmodified(corpus, workspace, fileSystem);

  for (const name of inputNames) {
    const mutated = createFileSystem();
    mutated.files.set(path.join(workspace, name), Buffer.from(`modified ${name}`));
    assert.throws(() => assertWorkspaceInputsUnmodified(corpus, workspace, mutated), /Modified input/);
  }

  const missing = createFileSystem();
  missing.files.delete(path.join(workspace, 'projection.jsonl'));
  assert.throws(() => assertWorkspaceInputsUnmodified(corpus, workspace, missing), /Missing input projection\.jsonl/);
});

test('unreconciled-arm-forces-nonzero-exit', () => {
  const summaries = [
    { trials: 1, totalTokens: 10, reconciledTrials: 1 },
    { trials: 1, totalTokens: 10, reconciledTrials: 0 },
  ];
  assert.equal(benchmarkExitCode({
    shutdownError: null,
    summaries,
    expectedTrials: 1,
    trials: [{ correct: true }, { correct: true }],
    jobs: [{}, {}],
  }), 1);
});

test('fully-reconciled-run-allows-zero-exit', () => {
  const summaries = [
    { trials: 1, totalTokens: 10, reconciledTrials: 1 },
    { trials: 1, totalTokens: 10, reconciledTrials: 1 },
  ];
  assert.equal(benchmarkExitCode({
    shutdownError: null,
    summaries,
    expectedTrials: 1,
    trials: [{ correct: true }, { correct: true }],
    jobs: [{}, {}],
  }), 0);
});

test('dotnet-path-selects-platform-executable', () => {
  const root = path.resolve('repository');
  assert.equal(dotnetExecutablePath(root, 'win32'), path.join(root, '.dotnet', 'dotnet.exe'));
  assert.equal(dotnetExecutablePath(root, 'linux'), path.join(root, '.dotnet', 'dotnet'));
  assert.equal(dotnetExecutablePath(root, 'darwin'), path.join(root, '.dotnet', 'dotnet'));
});
