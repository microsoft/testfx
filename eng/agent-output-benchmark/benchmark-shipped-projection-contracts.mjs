import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';

export function dotnetExecutablePath(repositoryRoot, platform = process.platform) {
  return path.join(repositoryRoot, '.dotnet', platform === 'win32' ? 'dotnet.exe' : 'dotnet');
}

export function assertWorkspaceInputsUnmodified(corpus, workspace, fileSystem = fs) {
  for (const file of fileSystem.readdirSync(corpus)) {
    const workspaceFile = path.join(workspace, file);
    assert.ok(fileSystem.existsSync(workspaceFile), `Missing input ${file}`);
    assert.deepEqual(
      fileSystem.readFileSync(workspaceFile),
      fileSystem.readFileSync(path.join(corpus, file)),
      `Modified input ${file}`,
    );
  }
}

export function benchmarkExitCode({ shutdownError, summaries, expectedTrials, trials, jobs }) {
  const incompleteTelemetry = summaries.some(summary =>
    summary.trials !== expectedTrials || summary.totalTokens == null || summary.reconciledTrials !== expectedTrials);
  return shutdownError || incompleteTelemetry || trials.length !== jobs.length || trials.some(trial => !trial.correct)
    ? 1
    : 0;
}
