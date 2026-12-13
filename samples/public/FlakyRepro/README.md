# Flaky reproduction prototype

An isolated MTP data-consumer sample, not a new shipping MSTest/SDK option.
The sample intentionally has an order-dependent defect. Normal execution
records all tests in memory, runs each once, and writes **one** JSON recipe
only if failures occurred. Successful runs leave no recipe.

Build with the repository-pinned SDK after bootstrap:

```powershell
.\build.cmd -projects samples\public\FlakyRepro\FlakyRepro.csproj
```

Run the built executable (find its output with the build log):

```powershell
FlakyRepro.exe --output .\repro-output
FlakyRepro.exe --repro .\repro-output\<recipe>.json
FlakyRepro.exe --repro .\repro-output\<recipe>.json --find-polluter
FlakyRepro.exe --repro .\repro-output\<recipe>.json --repro-test <failed-uid> --find-polluter
.\samples\public\FlakyRepro\validate.ps1 -Executable <built-executable> -EvidenceDirectory <new-directory>
```

Replay exit 2 means the target failed again. Search exit 0 means an independently
confirmed failing pair, not proof of unique causality. Exit 3 means invalid,
unsupported, infrastructure failure, deadline/run-budget exhaustion, or
inconclusive evidence. Normal runs preserve the host exit code.

Only a **single class, serial alphabetical** recipe is supported. Filtering
with the same random seed is not equivalent to replaying explicit order.
Parallel scheduling, retries, shards, isolation attributes, parameterized
rows, failure fingerprints, other frameworks, report attachments and SDK/IDE
integration are not implemented. The timeline records message-receive times;
it does not claim scheduler-exact start/end times. Environment values and
arbitrary launch commands are never serialized or executed.
Replay has a 30-second per-child cap as well as `--budget-seconds` and
`--max-runs`. Ordinary artifact-write errors are explicit warnings and preserve
the test-host exit code; invalid child observations cannot yield a polluter.
Ambient MSTest/runsettings configuration is explicitly rejected. Ctrl+C
requests child-tree cancellation; forced parent termination is not covered.
The sample does not capture crashes, statistical repeatability or exact
failure fingerprints.

See [research, experiments and review dispositions](../../../docs/decisions/flaky-reproduction-prototype.md).
