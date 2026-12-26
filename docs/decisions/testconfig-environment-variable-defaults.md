# testconfig.json environment variable defaults: research and decisions

Tracking issue: [#13084](https://github.com/microsoft/testfx/issues/13084).
Builds on [RFC 002](../microsoft.testing.platform/002-TestConfig-EnvironmentVariables.md) and
[MTP-006](../specifications/mtp.md#mtp-006--configured-child-environment).

## Problem and contract

`environmentVariables` always overrides the inherited environment in the test host child. Teams that
commit a placeholder for a local run (for example `"AZURE_WORKSPACE": "CHANGE_ME"`) overwrite the value
CI passes as a pipeline variable. They need a committed fallback that never wins over a non-empty inherited value.

Contract of the new `environmentVariableDefaults` section:

- Same flat, scalar-only object schema and name rules as `environmentVariables`.
- A default is written to the child environment when the variable is absent from the environment the
  controller inherited, or inherited with an empty value (`${VAR:-default}` semantics). An empty value
  is what CI typically passes for a withheld secret or an unset compose variable, and most tests read
  it like a missing one, so the committed fallback is more useful than `""`.
- A default must have a non-empty value; `""` is rejected because it could not be told apart from the
  inherited empty value it replaces. Use `environmentVariables` to force an empty value.
- Resulting precedence (highest first): later providers (user providers, VSTest bridge runsettings,
  locked extension values), `environmentVariables`, the non-empty inherited environment,
  `environmentVariableDefaults`.
- A non-empty section enables the test host controller exactly like `environmentVariables`, whether or
  not any default ends up being applied.
- Defaults apply only to the test host child. They never change the controller's process environment,
  so controller-side extensions and environment-based configuration there do not observe them. The
  entries remain readable as ordinary JSON configuration keys (for example
  `environmentVariableDefaults:FOO`) in both processes. `--list-tests` skips the controller path, so
  discovery through the CLI neither sees nor validates them (same as `environmentVariables`); a
  successful `--list-tests` run does not prove the section is valid.
- Defaults reach only children that receive the controller-built environment. Browser WebAssembly
  does not register the provider and ignores both sections; WASI fails because it cannot restart into
  a child process; packaged MSIX activation forwards only platform protocol variables, so neither
  section reaches the activated app. All three limitations are shared with `environmentVariables`.
- A name in both sections is an error even though `commandLineOptions` plus `commandLineOptionDefaults`
  silently lets the explicit value win. This is deliberate: an environment default shadowed by a forced
  value is dead configuration, the error names the fix, and relaxing it later is not breaking. Tools that
  generate configuration must drop the default when promoting a variable to `environmentVariables`.
- Configuration errors fail the run before the child is launched:
  - JSON `null` and empty string values (a default without a value is meaningless; rejecting `null`
    also avoids the existing System.Text.Json/Jsonite divergence, where `null` becomes `""` or
    `"null"`). `null` is detected on the raw JSON token and emptiness on the flattened value, so no empty
    default is ever applied. Because Jsonite trims quote characters, a quote-only string such as
    `"\""` flattens to empty and is rejected on .NET Framework while .NET applies `"`
    (the same Jsonite quirk affects `environmentVariables`);
  - values containing a NUL character (.NET throws at launch, and .NET Framework silently truncates
    the child environment after that variable);
  - the reserved `TESTINGPLATFORM_DEADLINE`, `TESTINGPLATFORM_DEADLINE_STOP_MARGIN` and
    `TESTINGPLATFORM_DEADLINE_DUMP_MARGIN` names (the controller always reserves and locks them, so a
    default could never apply);
  - a name also declared in `environmentVariables` (the default could never apply).
- Name matching against the inherited environment follows the OS: case-insensitive on Windows,
  case-sensitive elsewhere. JSON keys themselves are case-insensitive in both parsers, so a section
  cannot declare both `FOO` and `foo` on any OS; for the same reason a name in both sections is
  detected case-insensitively on every OS. Reserved names are matched case-insensitively for the same
  reason, so name validation gives the same result on every OS.
- "Inherited" means present in the environment of whatever launched the run: a shell, CI agent,
  `dotnet test -e`, a launch profile, or an IDE (which does not load shell profiles and keeps the
  environment it started with). `export X=` in bash, a GitHub Actions `${{ secrets.X }}` withheld on a
  fork PR, docker compose `X: ${X}` with `X` unset, PowerShell `$env:X=''` and cmd `set X=` all end up
  applying the default, so the result no longer depends on the shell. Prefer placeholders that fail
  fast over plausible values.
- CLI `--list-tests` skips the controller, while IDE discovery over JSON-RPC goes through it, so
  environment-dependent dynamic data can list differently in the two.
- Variables the platform writes itself are outside the contract: UI-language variables written into
  the controller when Visual Studio sets `VSLANG` count as inherited, and variables added after the
  environment is assembled (`TRACEPARENT`, Retry's orchestrator chain) override any default. Locked
  VSTest bridge runsettings values (IDE only) win as documented.
- Values accept the same JSON scalars as `environmentVariables` (string, number, boolean), deliberately
  keeping the same constraints and quirks: booleans become `True`/`False`, and Jsonite (.NET Framework)
  normalizes numbers (`8.0` becomes `8`). Quote values to keep them identical to what CI provides.
- Values must not be secrets; they are stored in plain text in a committed file, and diagnostic
  (`--diagnostic`) trace logs include the configuration file content, so a default appears there even
  when the inherited value wins.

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
| Inherited empty value counts as set (presence semantics) | Initially chosen, then reversed on 2026-12-24 after the adversarial review: an empty value usually comes from a withheld CI secret, bash and Windows shells disagree on whether `X=` sets or removes, and `${VAR:-default}` is the familiar model. Changing it after shipping would be breaking. |
| Restrict defaults to JSON strings | Rejected: keep the exact value constraints of `environmentVariables` so both sections behave the same, including their formatting quirks. |
| **Chosen:** `environmentVariableDefaults` handled by the existing provider in a second pass | Smallest change, mirrors `commandLineOptionDefaults`. |

Reconsider if users ask for per-developer values without editing a committed file (an overlay file or
an MSBuild item would address that better).

## Validation and demonstration

All runs on Windows from this branch, with the repo-pinned SDK (12.0.100-alpha.1.26609.104), Debug.

| Run | Command (abridged) | Result |
| --- | --- | --- |
| Focused unit tests (net10.0 = System.Text.Json parser, net462 = Jsonite parser) | `dotnet run --project test\UnitTests\Microsoft.Testing.Platform.UnitTests -f net10.0 -- --filter "FullyQualifiedName~TestConfigurationEnvironmentVariableProviderTests"` (also `-f net462`) | 25/25 passed on each TFM (final head; the wider `FullyQualifiedName~Configuration` selection also passed, 255/255 on each TFM) |
| Full platform unit tests (initial commit) | same project, no filter, `net10.0` / `net462` (Jsonite parser) | 5126 passed, 5 skipped / 5006 passed, 4 skipped; 0 failed |
| Acceptance, packaged MTP (`eng\build.ps1 -pack` first) | `dotnet run --project test\IntegrationTests\Microsoft.Testing.Platform.Acceptance.IntegrationTests -f net12.0 -- --filter "FullyQualifiedName~TestConfigEnvironmentVariablesTests"` | 24/24 passed (8 cases × net462, net10.0, net11.0 assets, final head) |
| Mutation (a): defaults always override (`TryGetVariable` guard replaced by `true`) | focused unit tests, net10.0 | exit 2; `UpdateAsync_DefaultsApplyOnlyToVariablesThatWereNotInherited` and `UpdateAsync_InheritedEmptyValueCountsAsSet` (since replaced by `UpdateAsync_InheritedEmptyValueIsReplacedByDefault`) fail at value equality |
| Mutation (c): inherited-empty check removed (only `!TryGetVariable` kept) | focused unit tests, net10.0 | exit 2; `UpdateAsync_InheritedEmptyValueIsReplacedByDefault` fails at value equality |
| Mutation (b): defaults pass removed | focused unit tests, net10.0 | exit 2; `UpdateAsync_DefaultsApplyOnlyToVariablesThatWereNotInherited` fails at the missing-default assertion |

The mutations are behavior-removal checks on the new code, not a pristine pre-feature baseline: before
this change the section did not exist, so the new tests cannot express a behavioral failure against
the old code beyond "section ignored", which mutation (b) represents. The acceptance tests were not
run against a mutated package.

Acceptance coverage: the default reaches the child when not inherited and when inherited empty; with the variable inherited,
the child sees the inherited value while an `environmentVariables` entry still overrides another
inherited variable; the controller is used in both cases; a name in both sections fails the run with
the documented message and the child never runs.

The output is nonvisual (environment of the child process); no media applies. Not exercised: Linux
case sensitivity, VS Test Explorer/server mode, Retry, custom launchers, and `dotnet test -e`; they reuse
the unchanged controller path and inherited-environment seeding.

## Open questions

- Translations: the six new resource strings add 72 unfinished targets (6 strings x 12 non-Czech
  locales), so this change raises the `src/MTP/Microsoft.Testing.Platform` entry in
  `.github/scripts/localization-untranslated-target-baseline.json` from 23 to 95 as an approved
  addition. OneLoc provides the translations after merge, and the baseline should be lowered again
  once they land. The provider description was reworded to lock only `testconfig.json`, so existing
  translations of that string remain valid while they await review.

- The Learn page for testconfig.json still needs the precedence clarification and the new section that
  the issue asks for; that lives in dotnet/docs and needs a follow-up there once this ships.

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
  them exact. In `environmentVariables`, a value containing a NUL character fails the launch on .NET
  and silently truncates the child environment on .NET Framework; defaults reject it upfront, and the
  forced section deserves the same fix separately. On .NET Framework, Jsonite also collapses duplicate JSON keys (last wins) before the
  provider sees them, so `{"FOO":null,"FOO":"x"}` is accepted there but rejected as a duplicate on .NET.
- Final review follow-ups not taken in this change (product calls, all relaxable or addable later):

  - name-only trace lines for applied and skipped defaults to ease `--diagnostic` troubleshooting;
  - on Windows, .NET's `OrdinalIgnoreCase` folds some non-ASCII names (for example final sigma) that
    the OS keeps distinct, so such a default can be skipped; `ProcessStartInfo` merges them anyway.
- Should the platform stop tracing overwritten values in plain text (`EnvironmentVariables` logs the old
  and new value)? Pre-existing and independent of this feature; worth a separate issue.
- MSBuild item symmetry with `TestingPlatformCommandLineOptionDefault`: wait for demand.
