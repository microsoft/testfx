import assert from 'node:assert/strict';

export function validateTrialSet(manifest, trials) {
  assert.ok(Number.isInteger(manifest.repeats) && manifest.repeats > 0, 'Invalid repeat count');
  assert.ok(Array.isArray(manifest.scenarios) && manifest.scenarios.length > 0
    && manifest.scenarios.every(s => typeof s === 'string' && s.length > 0)
    && new Set(manifest.scenarios).size === manifest.scenarios.length, 'Invalid scenario set');
  const expected = new Set();
  for (let arm = 1; arm <= 10; arm++)
    for (const scenario of manifest.scenarios)
      for (let repeat = 1; repeat <= manifest.repeats; repeat++)
        expected.add(JSON.stringify([arm, scenario, repeat]));
  assert.equal(manifest.plannedTrials, expected.size, 'Manifest planned trial count disagrees with tuple set');
  const seen = new Set();
  for (const trial of trials) {
    const tuple = JSON.stringify([trial.arm, trial.scenario, trial.repeat]);
    assert.ok(expected.has(tuple), `Unexpected trial tuple ${tuple}`);
    assert.ok(!seen.has(tuple), `Duplicate trial tuple ${tuple}`);
    seen.add(tuple);
  }
  const missing = [...expected].filter(tuple => !seen.has(tuple));
  assert.equal(missing.length, 0, `Missing trial tuples: ${missing.join(', ')}`);
}
