# Flaky reproduction prototype

An isolated MTP data-consumer sample, not a new shipping MSTest/SDK option.
The sample intentionally has an order-dependent defect. Normal execution
records all tests in memory, runs each once, and writes **one** JSON recipe
only if failures occurred. Successful runs do no hashing and leave no recipe.

Build with the repository-pinned SDK after bootstrap. The default
`samples/public` package pins (MSTest 4.5.3) and locally packed
5.0.0-dev packages were both validated:

```powershell
.\build.cmd -projects samples\public\FlakyRepro\FlakyRepro.csproj
```

Run the built executable (find its output with the build log):

```powershell
FlakyRepro.exe --output .\repro-output
FlakyRepro.exe --repro .\repro-output\<recipe>.json
FlakyRepro.exe --repro .\repro-output\<recipe>.json --find-polluter
FlakyRepro.exe --repro .\repro-output\<recipe>.json --repro-test <failed-uid> --find-polluter
pwsh -File .\samples\public\FlakyRepro\validate.ps1 -Executable <built-executable> -EvidenceDirectory <new-directory>
```

| Exit | Meaning |
| --- | --- |
| 0 | Normal run passed, or search observed a deterministic failing pair. |
| 2 | Normal run had failures, or replay saw the target fail again with identical prefix outcomes. |
| 8 | Normal run selected zero tests (MTP). |
| 40 | Inconclusive: not reproduced, prefix diverged, fails alone, joint dependency, or disagreeing controls. |
| 41 | Invalid or unsupported input, recipe or option. |
| 42 | Run budget, overall deadline or 30-second per-child cap exhausted; no verdict. |
| 43 | Infrastructure failure, including a child whose execution does not match the selection. |

A search verdict means: the target passed alone twice, failed after the
candidate twice, interleaved, in fresh processes. It is evidence of a
deterministic pair, not proof of unique causality. Skipped tests are never
candidates. Replay checks that the target failed again; it does not check that
the failure is the same assertion.

Only a **single class, serial, name-ordered** recipe is supported. MSTest
orders by method name; `--filter-uid` argument order is a selection, not a
schedule. Filtering with the same random seed is not equivalent to replaying
explicit order. Parallel scheduling, retries, shards, isolation attributes,
parameterized rows, failure fingerprints, other frameworks, report attachments
and SDK/IDE integration are not implemented. Each probe is a fresh process, so
state persisted outside the process (files, registry, databases) can make a
target fail alone and yield a conservative inconclusive result. The timeline
records message-receive times; it does not claim scheduler-exact start/end
times. Environment values and arbitrary launch commands are never serialized
or executed. Ambient MSTest/runsettings configuration is rejected, regardless
of variable-name casing.

Probe selections reach the child through a temporary file, not the command
line. Ordinary artifact-write errors are explicit warnings and preserve the
test-host exit code. The deadline kills a running child process tree
(validated); Ctrl+C uses the same cancellation path but was not exercised
interactively, and forced parent termination is not covered. The sample does
not capture crashes or statistical repeatability.

`--prototype-observation`, `--prototype-selection`, `--prototype-delay-seconds`
and `--prototype-child-delay-seconds` are internal parent/child and test hooks.
An observation file is written even for passing children; it is never the
user-facing recipe.

See [research, experiments and review dispositions](../../../docs/decisions/flaky-reproduction-prototype.md).
