# Testing framework review

The review started at `63236e5be`. The checks below guard the runner, the generated registry and the Microsoft Testing Platform adapter. Test names refer to [the framework suite](../tests/Darkraise.Tests/Testing). The [authoring guide](../src/Darkraise.Testing/README.md) describes the resulting behavior.

## High priority

| ID | Failure | Change | Regression check |
|---|---|---|---|
| 12 | Intentional crashes blocked Windows on an “Unknown Hard Error” dialog | Exit the child with code 42 on Windows. Keep real fail-fast coverage elsewhere and exclude both fixtures from automatic discovery. | [Windows fixture check](../tools/testing/check-windows-fixtures.ps1) and the containment, session and A8 recovery tests |
| 1 | A generic base and a concrete test class with the same name merged | Group partial declarations by qualified C# type, retaining generic parameters | `Generic_and_concrete_classes_with_the_same_name_are_distinct` |
| 2 | A hidden method could replace an inherited test body | Bind to the declaring type and preserve virtual dispatch | `Inherited_calls_preserve_the_declaring_type_and_virtual_dispatch` |
| 3 | Reused data buffers supplied the last row to earlier cases | Snapshot row slots before advancing the provider | `Member_rows_capture_slots_without_consuming_lazy_arguments` |
| 4 | Derived classes lost collection isolation and filters | Inherit the nearest collection and respect trait inheritance and multiplicity | `Inherited_metadata_respects_attribute_usage_and_nearest_collection` |
| 5 | Delayed timer delivery allowed overdue tests to pass | Check monotonic elapsed time on completion as well as cancelling active work | `Completion_checks_the_deadline_even_if_the_timer_is_delayed` |
| 6 | Saving TRX or JUnit could destroy an unrelated sibling file | Create an exclusive, randomly named sibling before atomic replacement | `Writing_a_report_preserves_an_unrelated_temporary_file` |

## Medium priority

| ID | Failure | Change | Regression check |
|---|---|---|---|
| 7 | Pair equality differed from xUnit when a key or value was a sequence | Compare both parts through typed pair overloads | `Pair_equality_compares_sequence_contents` |
| 8 | Display names consumed lazy arguments | Label sequences without enumerating them | `Member_rows_capture_slots_without_consuming_lazy_arguments` |
| 9 | A report could replace a journal or another report | Validate normalized paths in the CLI, adapter and direct runner | `Colliding_paths_are_rejected_before_writing` and `Reports_and_journal_must_use_distinct_files` |
| 10 | A second end event could turn a failure into a pass | Validate the event order for each ID | `Invalid_event_order_is_refused` |
| 11 | Recovery could block on a data provider | Bypass registry construction during replay in both generated programs | `Rebuilding_reports_bypasses_registry_construction` |

## Additional findings from verification

- The Windows NativeAOT platform fixture failed at startup with a separate “System Error” when the MSBuild extension was missing. The fixture now includes both extensions used by the generated startup code. A native run of the three passing cases also produced a journal that replayed to three passing TRX results.
- The CI summary acceptance test now invokes `python` on Windows and `python3` elsewhere. The settings test handles case variants that refer to the same directory during cleanup.
- The streaming HTTP timeout tests now send a complete first chunk before stalling. This lets the test observe the deadline during the next read even when the client buffers an incomplete response. The non-streaming case retains the original response.

## Decisions and limits

- Explicit `NotRun` events make replay exit 1, including after cancellation. Skips alone still allow success.
- An explicitly skipped member theory registers once without opening its providers. A runnable theory with a broken provider still fails.
- Row snapshots are shallow. A provider that mutates an object inside the buffer must supply a separate object for each row.
- Typed pair comparisons preserve sequence equality. Boxed and nested pairs can still use their own equality. Compare their components explicitly when structural comparison is required.
- Path checks compare normalized names, ignoring case on Windows. They do not resolve symlinks or hard links.

## Verification

Build `tests/Darkraise.Tests/Darkraise.Tests.csproj`, then run its executable with `--filter "FullyQualifiedName~Darkraise.Tests.Testing.|FullyQualifiedName~Darkraise.Tests.Acceptance.TestingFramework"`. The separate `Darkraise.Tests.Acceptance.TestingPlatformToolingAcceptance` suite also runs the core host, NativeAOT publish and coverage checks. Run those separately from other core runs.

On Windows run `tools/testing/check-windows-fixtures.ps1` after building. It checks both fixture processes twice and fails on new matching System event 26 entries or leftover fixture processes. Run it when no other checkout is launching identically named fixtures.
