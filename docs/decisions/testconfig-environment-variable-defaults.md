# testconfig.json environment variable defaults: research and decisions

Tracking issue: [#13084](https://github.com/microsoft/testfx/issues/13084).
Builds on [RFC 002](../microsoft.testing.platform/002-TestConfig-EnvironmentVariables.md) and
[MTP-006](../specifications/mtp.md#mtp-006--configured-child-environment).

## Problem and contract

`environmentVariables` always overrides the inherited environment in the test host child. Teams that
commit a placeholder for a local run (for example `"AZURE_WORKSPACE": "CHANGE_ME"`) overwrite the value
CI passes as a pipeline variable. They need a committed fallback that never wins over an inherited value.

Contract of the new `environmentVariableDefaults` section:

- Same flat, scalar-only object schema and name rules as `environmentVariables`.
- A default is written to the child environment only when the variable is absent from the environment
  the controller inherited. An inherited empty value counts as set.
- Resulting precedence (highest first): later providers (user providers, VSTest bridge runsettings,
  locked extension values), `environmentVariables`, the inherited environment, `environmentVariableDefaults`.
- A non-empty section enables the test host controller exactly like `environmentVariables`, whether or
  not any default ends up being applied.
- Defaults apply only to the test host child. They never change the controller's process environment,
  so controller-side extensions and environment-based configuration there do not observe them. The
  entries remain readable as ordinary JSON configuration keys (for example
  `environmentVariableDefaults:FOO`) in both processes. `--list-tests` skips the controller path, so
  discovery through the CLI does not see them either (same as `environmentVariables`).
- Configuration errors fail the run before the child is launched:
  - JSON `null` values (a default without a value is meaningless; it also avoids the existing
    System.Text.Json/Jsonite `null` divergence);
  - the reserved `TESTINGPLATFORM_DEADLINE`, `TESTINGPLATFORM_DEADLINE_STOP_MARGIN` and
    `TESTINGPLATFORM_DEADLINE_DUMP_MARGIN` names (the controller always reserves and locks them, so a
    default could never apply);
  - a name also declared in `environmentVariables` (the default could never apply).
- Name matching against the inherited environment follows the OS: case-insensitive on Windows,
  case-sensitive elsewhere. JSON keys themselves are case-insensitive in both parsers, so a section
  cannot declare both `FOO` and `foo` on any OS.
- Values must not be secrets; they are stored in plain text in a committed file.

Non-goals: a user-local overlay file, `${VAR:-default}` expansion, an MSBuild item for defaults,
required-variable validation, and changing the existing trace logging of overwritten values.

## Research and experiments

- 2026-12-21: multi-model design review of the issue (three independent reviewers plus code reading).
  All reviewers agreed with the precedence and flagged the same risks:
  - making controller activation depend on which variables are missing would change process topology
    between CI and local runs (debugger target, JSON-RPC passive-node relay, controller-side logic), and
    would compare the process environment in `IsEnabledAsync` against the provider bag in `UpdateAsync`;
  - `SystemEnvironmentVariableProvider` always reserves the deadline variables as locked, so a default
    for them would silently do nothing;
  - two separate providers both registered with `AddEnvironmentVariableProviderFirst` would run in
    reverse registration order, which is easy to get wrong.
- 2026-12-24: confirmed in `TestHostControllersTestHost.ProcessConfiguration.cs` that the inherited
  environment is applied first and the testconfig provider is the first configured provider. When it
  runs, the bag holds only inherited and reserved variables, so "not in the bag" equals "not inherited"
  once reserved names are rejected.

## Alternatives and decision

| Option | Outcome |
| --- | --- |
| No change (keep entries commented out) | Rejected: personal values live in the shared file and need a commit guard. |
| Let inherited values win over `environmentVariables` | Rejected: breaking, and forcing values such as `DOTNET_ENVIRONMENT` is a valid use. |
| `${VAR:-default}` expansion | Rejected for now: new syntax, escaping, and platform questions. |
| Separate provider for defaults | Rejected: ordering depends on reverse insertion; one provider with two passes is explicit. |
| Start the controller only when a default is missing | Rejected: nondeterministic process topology. Can be revisited with measurements. |
| Same key in both sections: forced value wins silently | Rejected in favor of an error, because the default is dead configuration. Relaxing later is non-breaking. |
| **Chosen:** `environmentVariableDefaults` handled by the existing provider in a second pass | Smallest change, mirrors `commandLineOptionDefaults`. |

Reconsider if users ask for per-developer values without editing a committed file (an overlay file or
an MSBuild item would address that better).

## Validation and demonstration

All runs on Windows from this branch, with the repo-pinned SDK (12.0.100-alpha.1.26609.104), Debug.

| Run | Command (abridged) | Result |
| --- | --- | --- |
| Focused unit tests, System.Text.Json parser | `dotnet run --project test\UnitTests\Microsoft.Testing.Platform.UnitTests -f net10.0 -- --filter "FullyQualifiedName~TestConfigurationEnvironmentVariableProviderTests"` (also `-f net462`) | 20/20 passed on each TFM (after review fixes) |
| Full platform unit tests (initial commit) | same project, no filter, `net10.0` / `net462` (Jsonite parser) | 5126 passed, 5 skipped / 5006 passed, 4 skipped; 0 failed |
| Acceptance, packaged MTP (`eng\build.ps1 -pack` first) | `dotnet run --project test\IntegrationTests\Microsoft.Testing.Platform.Acceptance.IntegrationTests -f net12.0 -- --filter "FullyQualifiedName~TestConfigEnvironmentVariablesTests"` | 21/21 passed (7 cases × net462, net10.0, net11.0 assets, after review fixes) |
| Mutation (a): defaults always override (`TryGetVariable` guard replaced by `true`) | focused unit tests, net10.0 | exit 2; `UpdateAsync_DefaultsApplyOnlyToVariablesThatWereNotInherited` and `UpdateAsync_InheritedEmptyValueCountsAsSet` fail at value equality |
| Mutation (b): defaults pass removed | focused unit tests, net10.0 | exit 2; `UpdateAsync_DefaultsApplyOnlyToVariablesThatWereNotInherited` fails at the missing-default assertion |

The mutations are behavior-removal checks on the new code, not a pristine pre-feature baseline: before
this change the section did not exist, so the new tests cannot express a behavioral failure against
the old code beyond "section ignored", which mutation (b) represents. The acceptance tests were not
run against a mutated package.

Acceptance coverage: the default reaches the child when not inherited; with the variable inherited,
the child sees the inherited value while an `environmentVariables` entry still overrides another
inherited variable; the controller is used in both cases; a name in both sections fails the run with
the documented message and the child never runs.

The output is nonvisual (environment of the child process); no media applies. Not exercised: Linux
case sensitivity, VS Test Explorer/server mode, Retry, custom launchers, and `dotnet test -e`; they reuse
the unchanged controller path and inherited-environment seeding.

## Open questions

- Pre-existing parser behavior shared by every `testconfig.json` section, left unchanged here
  (code review, 2026-12-24):
  - the netstandard (Jsonite) parser trims `"` characters from both ends of decoded string values, so
    `"\"quoted\""` reaches a .NET Framework child as `quoted` but a modern .NET child as `"quoted"`;
  - `GetSection` enumerates flattened keys by prefix, so a root key literally named
    `environmentVariableDefaults:B` is treated as an entry of the section.
  Fixing either changes all configuration, so it needs its own change.
- Also pre-existing and shared with `environmentVariables` (code review round 6): the Jsonite parser
  converts numbers through `double`, so a .NET Framework child can see a rounded value for large
  numeric literals (`9007199254740993.0` becomes `9007199254740992`); quote numeric values to keep
  them exact. A value containing a NUL character cannot be assigned to a process environment, so the
  launch fails when the default is applied (and the default is silently unused when the variable is
  inherited).
- Should the platform stop tracing overwritten values in plain text (`EnvironmentVariables` logs the old
  and new value)? Pre-existing and independent of this feature; worth a separate issue.
- MSBuild item symmetry with `TestingPlatformCommandLineOptionDefault`: wait for demand.
