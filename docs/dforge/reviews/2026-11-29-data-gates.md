# Review record: 2026-11-29-data-gates

Plan: docs/dforge/plans/2026-11-29-data-gates.md
Retained: 2026-11-29

Review depth: standard (spec,task-risk:3)
Acceptance QA: complete — 6 pass, 0 fail, 0 flaky, 0 cannot-test, 5 demo
final review lens security — 0 Critical, 0 Important, 0 Minor; fixed 0, rejected 0
final review lens silent-failures — 0 Critical, 0 Important, 0 Minor; fixed 0, rejected 0
final review lens test-quality — 0 Critical, 1 Important, 0 Minor; fixed 0, rejected 1
final review lens code-quality — 0 Critical, 0 Important, 0 Minor; fixed 0, rejected 0; parts lang-csharp=0,lang-python=0,type-design=0,docs-comments=0
Test ratio: 680 test / 20 code lines (f2bcded..11e9f87)
Final review: clean (commits f2bcded..11e9f87)

## Amendments

## A1 — Task 1
Reason: Replacing gate 5's final period with `;` changes existing text of gates 1 to 6, against the Global Constraint and spec A3.
Cost if wrong: The appended clause begins "For" where the spec writes "for", which is cosmetic and checked by nothing.
### Old
````text
4. Gate 5's Why: its final period becomes `;` followed by ` for the data module the run also holds the guard rules and the namespace guard of \`src/Darkraise/Data/README.md\` (data R1, data R2), the origin-header scan over data ports (data R6), and the \`Category=Database\` tests and the NativeAOT data test app against the same servers with matching counts (data R3 on linux-x64).`
````
### New
````text
4. Gate 5's Why: its final sentence and period stay unchanged; after them, a space and `For the data module the run also holds the guard rules and the namespace guard of \`src/Darkraise/Data/README.md\` (data R1, data R2), the origin-header scan over data ports (data R6), and the \`Category=Database\` tests and the NativeAOT data test app against the same servers with matching counts (data R3 on linux-x64).` — spec §3.2's clause, capitalised as a new sentence so that no existing character of gates 1 to 6 changes (A3). In the diff, a Why's old last line may reappear with new text after it; that is appended text, not a change.
````

## A2 — Task 3
Reason: Preflight-11's ruling makes Task 3 change `gates-declared.acceptance.cs`, which its Files list does not name.
Cost if wrong: One extra line in the Files list.
### Old
````text
- Modify: `tests/Darkraise.Tests/Imaging/Architecture/PortedFileHeaderTests.cs` (`HeaderFault`, `Every_origin_header_is_complete_and_noticed`, `Convicted`, two new tests)
````
### New
````text
- Modify: `tests/Darkraise.Tests/Imaging/Architecture/PortedFileHeaderTests.cs` (`HeaderFault`, `Every_origin_header_is_complete_and_noticed`, `Convicted`, two new tests)
- Modify: `tests/Darkraise.Tests/Imaging/gates-declared.acceptance.cs` (`a15_the_scan_passes_every_current_origin_header`: files under `src/Darkraise/Data/` skip its five-line check)
````

## A3 — Task 3
Reason: `GatesDeclaredAcceptance.a15_the_scan_passes_every_current_origin_header` repeats the five-line check for every `// Origin: ` file, so the first three-line data port allowed by spec §3.6 would fail the core suite.
Cost if wrong: If an earlier spec's acceptance file must not be edited, revert the one-line skip and open a register row; without the skip, epic 10's first port fails a15.
### Old
````text
- [ ] **Step 4: Run test to verify it passes**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- bash -c 'set -o pipefail; timeout 1800 dotnet build tests/Darkraise.Tests/Darkraise.Tests.csproj -c Release -m:2 && timeout 900 dotnet tests/Darkraise.Tests/bin/Release/net10.0/Darkraise.Tests.dll --no-ansi --filter "FullyQualifiedName~Darkraise.Tests.Data.Guards|FullyQualifiedName~PortedFileHeaderTests"'; rc=$?; dotnet build-server shutdown; exit $rc`
Expected: PASS, `Every_origin_header_is_complete_and_noticed` included.

- [ ] **Step 5: Commit**

```bash
git add tests/Darkraise.Tests/Imaging/Architecture/PortedFileHeaderTests.cs src/Darkraise/Data/README.md
git add -f docs/dforge/specs/2026-11-29-data-architecture-design.md
git commit -m "test(data): accept the three-line origin header"
```
````
### New
````text
6. `tests/Darkraise.Tests/Imaging/gates-declared.acceptance.cs`, test `a15_the_scan_passes_every_current_origin_header`: directly after `string name = Path.GetRelativePath(repository, file);` in its loop (so after `scanned++`, and the file still counts toward the floor), add `if (name.Replace('\\', '/').StartsWith("src/Darkraise/Data/", StringComparison.Ordinal)) continue;`. The `Every_origin_header_is_complete_and_noticed()` call at the top of the same test holds the three-line rule for those files. Nothing else in the file changes. Then `csharpier format tests/Darkraise.Tests/Imaging/gates-declared.acceptance.cs` in its own command.

- [ ] **Step 4: Run test to verify it passes**

Run: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- bash -c 'set -o pipefail; timeout 1800 dotnet build tests/Darkraise.Tests/Darkraise.Tests.csproj -c Release -m:2 && timeout 900 dotnet tests/Darkraise.Tests/bin/Release/net10.0/Darkraise.Tests.dll --no-ansi --filter "FullyQualifiedName~Darkraise.Tests.Data.Guards|FullyQualifiedName~PortedFileHeaderTests|FullyQualifiedName~GatesDeclaredAcceptance.a15"'; rc=$?; dotnet build-server shutdown; exit $rc`
Expected: PASS, `Every_origin_header_is_complete_and_noticed` and both `GatesDeclaredAcceptance.a15_*` tests included.

- [ ] **Step 5: Commit**

```bash
git add tests/Darkraise.Tests/Imaging/Architecture/PortedFileHeaderTests.cs tests/Darkraise.Tests/Imaging/gates-declared.acceptance.cs src/Darkraise/Data/README.md
git add -f docs/dforge/specs/2026-11-29-data-architecture-design.md
git commit -m "test(data): accept the three-line origin header"
```
````

## A4 — Task 4
Reason: Two earlier acceptance tests assert that publish.yml passes no `database` input, which is the rule spec §3.7/A8 reverses, so Step 4's full tool-suite run cannot pass unless they change with it.
Cost if wrong: Two test edits to revert and a register row to open, if earlier specs' acceptance tests are meant to stay frozen.
### Old
````text
- Modify: `tools/tests/test_workflows.py` (`DatabaseServersTests.test_servers_start_after_the_suites_and_always_stop`)
- Modify: `docs/dforge/specs/2026-11-29-data-ci-services-design.md` (§3.6), `docs/dforge/specs/2026-11-29-data-architecture-design.md` (§3.11, §3.15 row 10), `docs/dforge/registers/2026-11-28-data-programme.md` (row 8), `CLAUDE.md` (section `## CI`)

**Interfaces:**
- Consumes: C1 (the gate numbers the register note names)
- Produces: none

**Items:** 4

**Depends on:** Task 1

**Evaluation:** files 2 - spec 1 - coupling 0 - risk 2 = 5

- [ ] **Step 1: Extend the test `tools/tests/test_workflows.py::DatabaseServersTests::test_servers_start_after_the_suites_and_always_stop`**

- The assertion `self.assertEqual([line for line in read("publish.yml") if re.match(r"^\s*database:", line)], [])` becomes `self.assertIn("      database: true", jobs(read("publish.yml"))["portable"])`, beside the unchanged `ci.yml` assertion (A8); fails today because `publish.yml`'s `portable` job passes only `macos: true`.

- [ ] **Step 2: Run test to verify it fails**

Run: `timeout 600 python3 -m unittest tools/tests/test_workflows.py`
Expected: FAIL in `test_servers_start_after_the_suites_and_always_stop` (`'      database: true' not found`).

- [ ] **Step 3: Implement**

1. `.github/workflows/publish.yml`, job `portable`: under `with:`, after `macos: true`, the line `      database: true` (six spaces). Nothing else in the file changes; the macOS leg ignores the input.
2. CI services spec §3.6: after the paragraph ending `needs a test which does not exist yet.` (below the numbered list, so the list stays with its lead-in), a blank line and `Note, 2026-11-29 (data gates spec): \`publish.yml\`'s \`portable\` job now passes \`database: true\`, so a \`master\` or tag publish runs the Data tests, the NativeAOT data run and \`Data runs agree\` before \`publish\`, which needs \`portable\`, packs.`
3. Architecture spec §3.11: below the bullet `- **Epic 8** declares the data gates in \`docs/dforge/gates.md\`.`, an indented line `  Note, 2026-11-29 (data gates spec): done; gates 7 and 8 cover both modules and gate 9, "Data review", is new.` §3.15 row 10's cell ends with `; the default TLS mode of each driver, since data R5 asks validation on by default whenever TLS is used and R13 lists the modes without a default (Note, 2026-11-29, data gates spec)`.
4. `docs/dforge/registers/2026-11-28-data-programme.md` row 8: its State stays `doing`; its Note `-` becomes `gates 2, 4, 5, 7, 8 and the new 9 of docs/dforge/gates.md (Note, 2026-11-29, data gates spec)`.
5. `CLAUDE.md`, section `## CI`: `and stops them; \`publish.yml\` does not.` becomes `and stops them; \`publish.yml\` does too.`

- [ ] **Step 4: Run test to verify it passes**

Run: `timeout 600 python3 -m unittest discover -s tools/tests`
Expected: PASS (one skip, as before).

Then the A10 demo, recorded in the task's report: `rg -n "Note, 2026-11-29 \(data gates spec\)|data gates spec\)" docs/dforge/specs/2026-11-29-data-architecture-design.md docs/dforge/specs/2026-11-29-data-ci-services-design.md docs/dforge/registers/2026-11-28-data-programme.md` lists §3.11, §3.13, §3.15 row 10, §3.6 and row 8; `rg -n "publish.yml. does too" CLAUDE.md` prints one line; `rg -n "^\| G8\.|^## Ports and review" src/Darkraise/Data/README.md` prints two lines.

- [ ] **Step 5: Commit**

```bash
git add .github/workflows/publish.yml tools/tests/test_workflows.py CLAUDE.md
````
### New
````text
- Modify: `tools/tests/test_workflows.py` (`DatabaseServersTests.test_servers_start_after_the_suites_and_always_stop`)
- Modify: `tools/tests/test_data_aot_test_app_acceptance.py` (`PortableWorkflowTests.test_A9_publish_yml_does_not_pass_database_and_no_other_workflow_sets_either_variable`, renamed)
- Modify: `tools/tests/test_data_ci_services_acceptance.py` (`WorkflowTests.test_A10_ci_passes_database_true_and_publish_does_not_pass_database`, renamed)
- Modify: `docs/dforge/specs/2026-11-29-data-ci-services-design.md` (§3.6), `docs/dforge/specs/2026-11-29-data-architecture-design.md` (§3.11, §3.15 row 10), `docs/dforge/registers/2026-11-28-data-programme.md` (row 8), `CLAUDE.md` (section `## CI`)

**Interfaces:**
- Consumes: C1 (the gate numbers the register note names)
- Produces: none

**Items:** 4

**Depends on:** Task 1

**Evaluation:** files 2 - spec 1 - coupling 0 - risk 2 = 5

- [ ] **Step 1: Extend the test `tools/tests/test_workflows.py::DatabaseServersTests::test_servers_start_after_the_suites_and_always_stop`**

- The assertion `self.assertEqual([line for line in read("publish.yml") if re.match(r"^\s*database:", line)], [])` becomes `self.assertIn("      database: true", jobs(read("publish.yml"))["portable"])`, beside the unchanged `ci.yml` assertion (A8); fails today because `publish.yml`'s `portable` job passes only `macos: true`.

- [ ] **Step 2: Run test to verify it fails**

Run: `timeout 600 python3 -m unittest tools/tests/test_workflows.py`
Expected: FAIL in `test_servers_start_after_the_suites_and_always_stop` (`'      database: true' not found`).

- [ ] **Step 3: Implement**

1. `.github/workflows/publish.yml`, job `portable`: under `with:`, after `macos: true`, the line `      database: true` (six spaces). Nothing else in the file changes; the macOS leg ignores the input.
2. CI services spec §3.6: after the paragraph ending `needs a test which does not exist yet.` (below the numbered list, so the list stays with its lead-in), a blank line and `Note, 2026-11-29 (data gates spec): \`publish.yml\`'s \`portable\` job now passes \`database: true\`, so a \`master\` or tag publish runs the Data tests, the NativeAOT data run and \`Data runs agree\` before \`publish\`, which needs \`portable\`, packs.`
3. Architecture spec §3.11: below the bullet `- **Epic 8** declares the data gates in \`docs/dforge/gates.md\`.`, an indented line `  Note, 2026-11-29 (data gates spec): done; gates 7 and 8 cover both modules and gate 9, "Data review", is new.` §3.15 row 10's cell ends with `; the default TLS mode of each driver, since data R5 asks validation on by default whenever TLS is used and R13 lists the modes without a default (Note, 2026-11-29, data gates spec)`.
4. `docs/dforge/registers/2026-11-28-data-programme.md` row 8: its State stays `doing`; its Note `-` becomes `gates 2, 4, 5, 7, 8 and the new 9 of docs/dforge/gates.md (Note, 2026-11-29, data gates spec)`.
5. `CLAUDE.md`, section `## CI`: `and stops them; \`publish.yml\` does not.` becomes `and stops them; \`publish.yml\` does too.`
6. `tools/tests/test_data_aot_test_app_acceptance.py`, class `PortableWorkflowTests`: rename `test_A9_publish_yml_does_not_pass_database_and_no_other_workflow_sets_either_variable` to `test_A9_publish_yml_portable_passes_database_true_and_no_workflow_sets_either_variable`, and replace its two lines `for job in publish["jobs"].values():` / `self.assertNotIn("database", job.get("with", {}))` with the one line `self.assertIs(True, publish["jobs"]["portable"]["with"]["database"])`. The `for name in ("ci.yml", "publish.yml"):` loop over the two variables stays unchanged.
7. `tools/tests/test_data_ci_services_acceptance.py`, class `WorkflowTests`: rename `test_A10_ci_passes_database_true_and_publish_does_not_pass_database` to `test_A10_ci_and_publish_pass_database_true`; delete the line `publish = "\n".join(read_lines("publish.yml"))`; replace `self.assertNotRegex(publish, r"\bdatabase\b")` with `publish_callers = jobs_calling(read_lines("publish.yml"), "portable-tests.yml")`, then `self.assertTrue(publish_callers, "no job of publish.yml calls portable-tests.yml")`, then `for body in publish_callers:` with the body `self.assertRegex(body, r"(?m)^    with:\n(?:      .*\n)*?      database: true\s*$")`. The ci.yml assertions above it stay unchanged.

- [ ] **Step 4: Run test to verify it passes**

Run: `timeout 600 python3 -m unittest discover -s tools/tests`
Expected: PASS (one skip, as before), the renamed `test_A9_publish_yml_portable_passes_database_true_and_no_workflow_sets_either_variable` and `test_A10_ci_and_publish_pass_database_true` included.

Then the A10 demo, recorded in the task's report: `rg -n "Note, 2026-11-29 \(data gates spec\)|data gates spec\)" docs/dforge/specs/2026-11-29-data-architecture-design.md docs/dforge/specs/2026-11-29-data-ci-services-design.md docs/dforge/registers/2026-11-28-data-programme.md` lists §3.11, §3.13, §3.15 row 10, §3.6 and row 8; `rg -n "publish.yml. does too" CLAUDE.md` prints one line; `rg -n "^\| G8\.|^## Ports and review" src/Darkraise/Data/README.md` prints two lines.

- [ ] **Step 5: Commit**

```bash
git add .github/workflows/publish.yml tools/tests/test_workflows.py tools/tests/test_data_aot_test_app_acceptance.py tools/tests/test_data_ci_services_acceptance.py CLAUDE.md
````
