# Multi-property test attributes: research and decisions

Tracking issue: [#13050](https://github.com/microsoft/testfx/issues/13050).

## Problem and contract

Users build domain-specific attributes such as `[TestFeature(Feature.Checkout)]` from which several test
properties follow (component, feature, owner). Before this change a custom attribute could only derive
from `TestPropertyAttribute`, which carries exactly one name/value pair, so one attribute could emit only
one property. Repeating `[TestProperty]` works for direct use but defeats the point of a domain attribute.

Confirmed requirements (from the issue and the maintainer):

- One custom attribute can emit multiple name/value properties on a test method or test class.
- Avoid breaking or reinterpreting existing APIs; an abstract base was preferred over changing
  `TestPropertyAttribute`.
- Values are provided once, at construction ("constructor-only"); no virtual or asynchronous hook for now.

Contract:

- New public `abstract class TestPropertiesBaseAttribute : Attribute` with
  `AttributeUsage(Method | Class, AllowMultiple = true)`.
- `protected TestPropertiesBaseAttribute(params KeyValuePair<string, string>[] properties)` snapshots the
  pairs into an immutable, non-virtual `Properties` list in declaration order.
- The constructor never throws (a throwing attribute constructor fails `GetCustomAttributes` for the whole
  member): a `null` array produces no properties, entries with a `null` or empty name are dropped, and
  `null` values become `string.Empty` (matching `OwnerAttribute`).
- A parameterless protected constructor (no properties) exists because `MSTest.TestFramework` is
  CLS-compliant: CS3015 (a CLS-compliance diagnostic, an error under the repository's warnings-as-errors)
  requires a CLS-compliant attribute type to have an accessible constructor whose parameters are all valid
  attribute-argument types.
- The adapter's trait list keeps method-level pairs before class-level pairs, keeps the attribute order
  returned by reflection or source-generated discovery, keeps pair order within each attribute, and
  preserves duplicate names. Consumers keep their existing duplicate handling: VSTest and MTP filters match
  the first trait with a given name, and `TestContext.Properties` keeps the first value. Emitted pairs don't
  change built-in semantics (an emitted `Priority` doesn't set the test priority).
- Derived attributes should declare their own `AttributeUsage`. When .NET reflection collects attributes
  inherited from base classes or overridden methods it honors only the concrete attribute type's usage
  (defaulting to `AllowMultiple = false`), whereas the source generator walks the attribute type hierarchy.
  This pre-existing behavior also applies to `TestPropertyAttribute` and `TestCategoryBaseAttribute`
  subclasses; it is documented on the new type rather than changed.
- Consumers: VSTest `TestCase.Traits` and `--filter`/`TestCaseFilter`, MTP `--filter`, MTP
  `TestMetadataProperty`, `TestContext.Properties`, and `PlannedTest.TestProperties`. All of them read the
  adapter's single trait list, so only `ReflectionHelper.GetTestPropertiesAsTraits` changes.

Compatibility: additive public API only. `TestPropertyAttribute`, its subclasses, and their shipped API are
unchanged. Emitting the pairs requires an adapter that knows the new type; an older `MSTest.TestAdapter`
paired with a newer `MSTest.TestFramework` silently ignores attributes derived from the new base.

Non-goals: dynamic or asynchronous property values; analyzer coverage (MSTEST0007 placement rules) for the
new base; changing `TestPropertyAttribute`.

## Research and experiments

- 2026-12-20 — Traced every consumer of `[TestProperty]` values. All read `UnitTestElement.Traits`, which is
  produced only by `ReflectionHelper.GetTestPropertiesAsTraits`. Source generation materializes custom
  attributes by invoking their constructors, so derived attributes need no generator change. The MTP
  discovery cache allowlist matches exact attribute types, so any user-defined derived attribute already
  forces live discovery.
- 2026-12-20 — Discovery is synchronous (`TypeEnumerator` builds traits during enumeration), and filters run
  before execution, so the values must be available synchronously and must not change between discovery
  and execution. This ruled out an asynchronous hook.
- 2026-12-20 — First build failed with CS3015 for a base whose only constructor took
  `KeyValuePair<string, string>[]`. Considered `[CLSCompliant(false)]` (precedent:
  `CombinatorialValuesAttribute`), rejected because on a base class it would raise CS3009 for users'
  public derived attributes in CLS-compliant assemblies. Added a parameterless protected constructor
  instead.
- 2026-12-20 — Review found that reflection drops an inherited application of a derived attribute that
  declares no `AttributeUsage`. Verified with a probe on `net10.0` and `net472`: for
  `GetCustomAttributes(inherit: true)` on a derived class, an attribute deriving from an
  `AllowMultiple = true` base without its own usage returned only the derived application, while one with
  its own `AllowMultiple = true` usage returned both. Documented the recommendation instead of changing
  CLR-defined behavior.

## Alternatives and decision

| Option | Outcome |
| --- | --- |
| No change (repeat `[TestProperty]`) | Doesn't meet the domain-attribute use case. |
| Protected multi-pair constructor on `TestPropertyAttribute` | Binary- and source-compatible, but changes the meaning of a type whose `Name`/`Value` contract third-party tools read, and of `Owner`/`Priority`/`Description` subclasses. Rejected. |
| Concrete `TestPropertiesAttribute(params string[])` from the issue | Malformed alternating lists compile and silently emit nothing; duplicates direct use already served by `[TestProperty]`. Rejected. |
| Abstract base with a virtual or abstract property/method | Lets the adapter call user code during discovery and allows values to differ between calls. Deferred; adding a synchronous virtual hook later is non-breaking. |
| Re-parent `TestPropertyAttribute` onto the new base | Changes `BaseType`/assignability of every existing subclass for little benefit. Rejected. |
| **Abstract base, constructor snapshot (chosen)** | Additive, typed pairs, deterministic values. Discovery still runs the attribute constructors (as for any attribute) but makes no later virtual call to fetch the pairs. |

Reconsider if users need values computed from runtime context (a separate provider-style feature) or
analyzer diagnostics for misplaced derived attributes.

## Validation and demonstration

Source state: base `dcc51a668c1a69835f322ba7b0435fa325a39c85` plus this change.

| Requirement / risk | Automated evidence | Rendered check / gap |
| --- | --- | --- |
| Pairs flattened in order with `[TestProperty]`, method before class | `TestPropertyAttributeTests.GetTestPropertiesAsTraitsShouldFlattenTestPropertiesBaseAttributesInDeclarationOrder` asserts the exact 7-entry sequence. | Nonvisual. |
| Invalid entries never throw and are normalized | `...ShouldIgnoreUnnamedEntriesAndNormalizeNullValues...` and `...ShouldReturnNoTraitsForTestPropertiesBaseAttributeWithoutProperties` | Nonvisual. |
| Real MTP consumer filters on each emitted key, method- and class-level | `TestPropertiesBaseAttributeTests.DiscoverWithFilter_OnEachEmittedProperty_SelectsAnnotatedTests` (all TFMs, packed packages) asserts listed identities and counts. | Terminal list output asserted. |
| Every pair reaches `TestContext.Properties`; unannotated tests don't get them | `RunAllTests_EveryEmittedPropertyReachesTestContext` (in-asset assertions, 4 passed). | Nonvisual. |
| Source-generated (ReflectionFree) discovery emits the same pairs | `SourceGeneratedDiscovery_EmitsSamePropertiesAsReflection` (.NET TFMs) asserts the generated metadata materializes the derived attribute on the method and class (ruling out a silent reflection fallback), then runs and filters. | Nonvisual. |
| VSTest mapping | Shared trait list feeds `ToTestCase` and `TestMethodFilter`; no VSTest-hosted E2E run added. | Gap: VSTest path covered by the shared producer only. |

Red/green (unit tests, `net10.0`, `--treenode-filter "/*/*/TestPropertyAttributeTests/*"`):

- With the change: 6 executed, 6 passed (also 6/6 on `net462`).
- Adapter flattening removed, framework type and tests retained: 6 executed, 2 failed at the sequence
  assertions (`...FlattenTestPropertiesBaseAttributesInDeclarationOrder`,
  `...IgnoreUnnamedEntriesAndNormalizeNullValues...`); the empty-properties guard passed in both states.

Acceptance (packed with `.\build.cmd -pack`; runner on `net12.0`, filter
`FullyQualifiedName~TestPropertiesBaseAttributeTests|FullyQualifiedName~TestFilterTests`): 20 executed, 20 passed, covering
the new tests on `net462`, `net10.0`, and `net11.0` and the existing `TestFilterTests` unchanged. The first run failed to
build the asset because a project named `TestPropertiesBaseAttribute` made its root namespace shadow the type; the
assets were renamed. The acceptance tests were not run against a package built without the adapter change, so
their regression sensitivity relies on the unit-level red/green above.

Full `MSTestAdapter.PlatformServices.UnitTests` on `net10.0`: 2415 executed, 2415 passed.

## Open questions

- Whether MSTEST0007 should also flag derived attributes applied to non-test methods.
- Whether a synchronous virtual hook is needed once real-world usage is known.
