# Combinatorial data recommendations

## Contract and decision

MSTEST0092 validates existing combinatorial tests. Add independently configurable
informational rules: MSTEST0095 recommends `[CombinatorialData]` when plain
`[DataRow]` declarations match the inferred Cartesian product in order, and
MSTEST0096 recommends removing an explicit `[CombinatorialValues]` that matches
the inferred sequence.

The framework's `CombinatorialValuesUtilities` is the contract: it infers
`bool`, `int` (only `0` and `1`), enums, and their nullable forms. Match typed
values, multiplicity, and order, not just row counts. Do not recommend substituting for
partial, duplicate, or customized rows, competing data sources or providers,
or enum aliases (which inference enumerates separately).

Leaving the patterns unchanged is valid. Inferring arbitrary per-column sets
from data rows would require introducing explicit providers and could obscure
the purpose of the data. Limit this recommendation to built-in inference.
These are suggestions, not code fixes. Review found that the adapter assigns
discovered test IDs by row index, so set equality alone can silently reassign
an existing ID to different test inputs. Both rules now compare the exact
sequence, including `Enum.GetNames` unsigned order, with negative cases for
reordered rows and values. The framework and existing diagnostics are unchanged.

## Validation

The Roslyn verifier cases assert diagnostic identities and locations and cover
partial products, duplicates, row metadata, and differing explicit domains.
The consumed surface is the compiler/IDE diagnostic; there is no test runner
output or code-action UI change.

In the initial implementation on baseline `fa34c29e0a975b2c8af5da45063fadd81e12ee43`, the
repository-pinned Roslyn compiler (`12.0.100-alpha.1.26609.104` SDK, C# 12)
compiled a four-method consumer against the built net10.0 framework with
both rule severities explicitly set to warning. It exited 0 with MSTEST0095
on the exhaustive method, MSTEST0096 on the redundant attribute, and neither
on the two selective controls. The same compiler command with a separate
analyzer build that skips the two reporting paths exited 0 and produced neither
diagnostic. No IDE rendering was inspected.

The repository-pinned SDK built the analyzer unit-test project with
`.\.dotnet\dotnet.exe build test\UnitTests\MSTest.Analyzers.UnitTests\MSTest.Analyzers.UnitTests.csproj`
(Debug, zero warnings/errors). The Arcade wrapper could not invoke Windows
PowerShell to install runtimes; the direct build reused the bootstrapped SDK,
and the test hosts used the installed runtimes.

Before the order-preservation review, invoking each built test host with
`--filter "FullyQualifiedName~CombinatorialDataRecommendationsAnalyzerTests|FullyQualifiedName~CombinatorialDataShouldBeValidAnalyzerTests"`
executed 49 tests on each of `net472`, `net10.0`, and `net11.0`: 49 passed,
none skipped, exit 0 on each. Reusing the exact .NET 11 test binaries and
selection with only the analyzer DLL swapped into an isolated output layout
gave exit 2: 44 passed, none skipped, and all five positive cases failed at
the expected diagnostic-count assertion (one expected, zero actual).
The first comparison layout outside the checkout could not resolve the
verifier's `NuGet.config` and does not count as evidence. The green and red
.NET 11 runs both used method-level scheduling with 32 workers.

After review, the same build and selection passed 51/51 on all three targets
(no skips, exit 0). In separate .NET 11 output with the same test binaries:

| Analyzer variant | Results | Assertion |
| --- | --- | --- |
| Pre-review, order-insensitive analyzer | 49 passed, 2 failed, exit 2 | `ReorderedCartesianProduct_IsNotRecommended` and `Reordered boolean values` each saw one unexpected diagnostic. |
| Both recommendations disabled | 46 passed, 5 failed, exit 2 | The five cases that expect a recommendation each saw zero diagnostics instead of one. |

`.\.dotnet\dotnet.exe pack src\MSTest\MSTest.Analyzers.Package\MSTest.Analyzers.Package.csproj --no-build -c Debug`
produced the `MSTest.Analyzers.5.0.0-dev.nupkg` shipping layout. The packaged
analyzer DLL matched the built analyzer by hash. Compiling a C# 12 consumer
with that DLL and the matching built .NET 10 MSTest framework produced exactly
MSTEST0095 on the ordered exhaustive method and MSTEST0096 on the ordered
redundant attribute. Neither rule reported on the four partial or reordered
controls. The compiler exited 0 with both severities configured to warning.

Regenerating the 13 analyzer catalogs with `UpdateXlf` added four new labels
per catalog. The untranslated-target baseline increases by the 48 new
non-Czech entries; the localization guard then passed for all 364 catalogs.
