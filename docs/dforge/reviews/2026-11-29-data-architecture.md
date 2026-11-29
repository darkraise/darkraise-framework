# Review record: 2026-11-29-data-architecture

Plan: docs/dforge/plans/2026-11-29-data-architecture.md
Retained: 2026-11-29

Review depth: full (spec)
Acceptance QA: complete — 10 pass, 0 fail, 0 flaky, 0 cannot-test, 1 demo
final review lens security — 0 Critical, 0 Important, 0 Minor; fixed 0, rejected 0
final review lens silent-failures — 0 Critical, 1 Important, 0 Minor; fixed 1, rejected 0
final review lens test-quality — 0 Critical, 3 Important, 0 Minor; fixed 3, rejected 0
final review lens code-quality — 0 Critical, 1 Important, 0 Minor; fixed 1, rejected 0; parts lang-csharp=1,type-design=0,docs-comments=0
Test ratio: 4176 test / 83 code lines (52eefa2..0d3255b)
Final review: clean (commits 52eefa2..0d3255b, 1 parked)

## Amendments

## A1 — Task 2
Reason: "as `IlTypeReferences.Add` unwraps them" can be read as reimplementing the unwrap, which duplicates the helper that spec §3.10 says to extend.
Cost if wrong: none; calling `Add` gives the same types the wording describes.
### Old
````text
3. The G1 `System.Reflection.Emit` check runs on every `Type` member yielded and on the declaring type of every method and field yielded (through the type's generic definition and element type, as `IlTypeReferences.Add` unwraps them). Task 3 extends it to the other positions.
````
### New
````text
3. The G1 `System.Reflection.Emit` check runs on every `Type` member yielded and on the declaring type of every method and field yielded: pass each to `IlTypeReferences.Add(type, scratch)` with a scratch `HashSet<Type>` and check every type the set then holds. The scanner does not write its own element-type or generic-argument unwrap (spec §3.10: extend the helper, do not duplicate it). Task 3 extends it to the other positions.
````

## A2 — Task 3
Reason: the G5 walk's "unwrapped as `IlTypeReferences.Add` unwraps" invites a second copy of `Add` in `GuardScanner`.
Cost if wrong: none; `Add`'s skip of generic parameters and its element/argument/definition order are what C3 and C8 require.
### Old
````text
2. In `GuardScanner.Scan`, add a pass that, for each kept type, visits every position of C8 (a new walk, on purpose: the `References` walk in `CodecModuleBoundaryTests` is private, records no position, and reads neither locals, catch clauses nor attribute strings; that file is not touched) and, for each type found there (unwrapped as `IlTypeReferences.Add` unwraps: element types, generic arguments, then the generic definition), yields a `G5` violation when `LayerTable.Allows` is false, with `Member` and `Position` as C3 states and `Target` the type's `FullName`. A reference a type makes to itself or to its own nested types is never a violation.
````
### New
````text
2. In `GuardScanner.Scan`, add a pass that, for each kept type, visits every position of C8 (a new walk, on purpose: the `References` walk in `CodecModuleBoundaryTests` is private, records no position, and reads neither locals, catch clauses nor attribute strings; that file is not touched) and, for each type found there (unwrapped by calling `IlTypeReferences.Add(type, scratch)` with a scratch `HashSet<Type>` per position, so the element-type, generic-argument and generic-definition unwrap stays the helper's and is not written a second time), yields a `G5` violation when `LayerTable.Allows` is false, with `Member` and `Position` as C3 states and `Target` the type's `FullName`. A reference a type makes to itself or to its own nested types is never a violation.
````

## A3 — Task 2
Reason: an `object?` method with an empty body does not compile, and the table's preamble requires every `Forbidden` method to return `object?`.
Cost if wrong: none; `Member` `Suppressed` and `Position` `attribute` are unchanged.
### Old
````text
| `Suppressed` | empty body; carries `[UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "fixture")]` | G4 | `IL2026` |
````
### New
````text
| `Suppressed` | `return null;` (it references no member); carries `[UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "fixture")]` | G4 | `IL2026` |
````

## A4 — Task 3
Reason: "the test assembly holds a type named `<…`" is always true, so it cannot show that the `CompilerOwn` fixture exercises the exemption.
Cost if wrong: one extra `typeof` on an internal, non-experimental fixture type; Global Constraints allow it.
### Old
````text
- `::Scan_DoesNotReportTheCompilersOwnTypes` (unit): given `GuardFixtures.Rules("CompilerOwn")`, asserts the result is empty, and asserts `GuardFixtures.Assembly.GetTypes()` holds at least one type whose name starts with `<` (so the fixture did make the compiler emit its own types); fails today only once G5 exists without the exemption, so write it with the others and expect it to pass after Step 3.
````
### New
````text
- `::Scan_DoesNotReportTheCompilersOwnTypes` (unit): given `GuardFixtures.Rules("CompilerOwn")`, asserts the result is empty, and asserts that `IlTypeReferences.Of(typeof(Uses))` (with a `using` of the fixture's namespace) holds at least one type whose `Assembly` is `GuardFixtures.Assembly` and whose name starts with `<` (the `u8` literal's `<PrivateImplementationDetails>` or the collection expression's synthesized list), so this fixture's own bodies reference a compiler-emitted type and the empty result proves the exemption; fails today only once G5 exists without the exemption, so write it with the others and expect it to pass after Step 3.
````

## A5 — Header
Reason: C7 exempts compiler-owned types "as source", which lets a hand-written `file` type (metadata name `<…>F…__Name`, namespace kept) in the root skip G5; spec §3.10 exempts only the compiler's own types.
Cost if wrong: a compiler- or generator-emitted top-level type in a named namespace outside the root, other than the two listed, is reported as a G5 false positive until the rule names its namespace.
### Old
````text
Not a reference, as source or as target: a type of the scanned assembly whose outermost declaring type carries `[CompilerGenerated]`, or whose name starts with `<`, or whose namespace is `System.Runtime.CompilerServices` or `Microsoft.CodeAnalysis`. A string argument of a custom attribute that starts with `rules.Root + "."` is a reference to the namespace before its last dot, with the string as `Target`.
````
### New
````text
Not a reference: a target of the scanned assembly whose outermost declaring type is outside the root and either is in the global namespace with a name that starts with `<` or carries `[CompilerGenerated]`, or is in namespace `System.Runtime.CompilerServices` or `Microsoft.CodeAnalysis` (the compiler's own types, spec §3.10). No source is exempt: a type `Scan` selects is in the root, where the compiler emits no top-level type of its own, so a C# `file` type there (metadata name `<…>F…__Name`, its namespace kept) or a type carrying `[CompilerGenerated]` by hand is checked like any other. A string argument of a custom attribute that starts with `rules.Root + "."` is a reference to the namespace before its last dot, with the string as `Target`.
````
