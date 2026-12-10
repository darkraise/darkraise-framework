# Native-reference ratchet — design

**Execution strategy:** sequential — inline execution
**Depth:** light — approach

Epic M1 #4 of the framework improvement programme (`docs/dforge/specs/2026-12-06-framework-improvement-design.md`),
requirement R5. Roadmap: `docs/dforge/roadmaps/framework-improvement.md`. Register:
`docs/dforge/registers/2026-12-10-native-reference-ratchet.md`. The platform folders and the contracts the count
measures progress toward are those of `docs/dforge/records/2026-12-10-ui-platform-architecture.md` (approved
2026-12-10).

## Decisions

Each line is a question asked on 2026-12-10 and the owner's answer, quoted.

- Process for this epic: "Full dforge flow (Recommended)".
- How the ratchet counts native references: "Roslyn semantic (Recommended)" — compile Win32UI's sources inside the
  test and count every name that resolves to a native declaration.
- What happens when a count falls below the baseline: "Fail until lowered (Recommended)" — the commit that removes
  native references also lowers the committed baseline.
- Where the test lives: "Portable core suite (Recommended)" — `tests/Darkraise.Tests`, beside
  `CorePortabilityTests`, so it runs on every `feat/**` push on Linux.
- Run CI early on the pushed branch: "No early run (Recommended)".
- Where the run executes: "Work in place (Recommended)".

Early CI: none

Worktree: in-place

Finish: keep

The finish follows `CLAUDE.md`'s standing rule (end of a plan: commit locally, keep the branch, no merge and no push
unless told).

## 1. Goal

A test that fails whenever a change adds a native reference to `src/Darkraise.Win32UI` outside the platform
folders, and whenever a change removes one without lowering the recorded count. M6's contract epics drive the count
to zero (R29); this epic only measures and holds it.

## 2. Scope

In scope: the counting rules, the test, the committed baseline, the rule tests, and a `CLAUDE.md` line on updating
the baseline.

Out of scope:

- Moving any file to `Platform/Windows/` or changing any Win32UI code (M6).
- A CI job-summary report of the counts (R7, M1 #6). The test prints its totals, which R7 can read.
- Counting inside `Automation/` or `AutomationApp/` (they get their own contracts in R28, and are platform folders
  until then).
- Any change to `InteropDeclarationTests`, which checks that each native declaration exists once, not where it is
  used.

## 3. Design

### 3.1 What counts

**Native declarations** are the symbols declared in the *declaration homes*, which today are:

- `Core/NativeMethods*.cs`, `Core/NativeConstants.cs`, `Core/NativeStructs*.cs`, `Core/OleInterfaces.cs`,
  `Core/VirtualKeys.cs` (Win32), and
- every file under `Graphics/Direct2D/` (Direct2D and DirectWrite).

**A native reference** is a simple name (an identifier or a generic name) in a counted file whose bound symbol is
one of these, in one of four categories:

| Category | The name binds to |
|---|---|
| `pinvoke` | a method declared in a Win32 home that is `extern` or static (the imports and their managed wrappers) |
| `constant` | a `const` or static field, or a static property, declared in a Win32 home |
| `type` | a type declared in a Win32 home (struct, enum, interface, delegate), except a static class |
| `direct2d` | a type, a static method, or a static field or property declared under `Graphics/Direct2D/` |

Not counted: the static container classes themselves (`NativeMethods`, `NativeConstants`), so a qualified call
`NativeMethods.SendMessage(...)` counts once; and instance members of native types (`rect.Left`, a COM interface
method on a local), because the name that produced the instance was counted where it was written. An extension
method is classified by its declaration (`ReducedFrom`).

**Counted files** are every `*.cs` under `src/Darkraise.Win32UI` except `bin/`, `obj/`, the declaration homes and
the platform folders of the architecture record: `Platform/Windows/`, `Automation/`, `AutomationApp/` and
`Imaging/`. The homes and the platform folders are one list in the test, which M6 edits when it moves the homes
into `Platform/Windows/`.

### 3.2 Compilation

The test parses every `*.cs` under `src/Darkraise.Win32UI` (all of them, so names bind across folders) and builds
one `CSharpCompilation` the way the project does: C# latest, nullable on, unsafe allowed, the SDK's implicit
usings, and the `NET` preprocessor symbols `CallSiteCensus` uses. References are the test host's trusted platform
assemblies and the `Darkraise.dll` beside the test. Source generators are not run; the compile errors that leaves
(interop stubs with no body, JSON contexts with no generated members) do not stop binding.

**No silent undercount.** A name in a counted file that binds to nothing fails the test and is listed when its text
equals the name of a type declared in a declaration home, or when it is the member of an access whose left side binds
to such a type (`NativeMethods.Missing`). Any other unbound name (`nameof`, a generated member such as a JSON
context's `Default`) is ignored.

### 3.3 Baseline and failure

The baseline is `tests/Darkraise.Tests/Portability/win32ui-native-references.json`, read from the repository like the sources:

```json
{
  "schemaVersion": 1,
  "files": {
    "Controls/Window.cs": { "constant": 179, "direct2d": 42, "pinvoke": 85, "type": 43 }
  }
}
```

Paths are relative to `src/Darkraise.Win32UI` with `/` separators; files and categories are sorted ordinally; a zero
count and a file with no count are omitted.

The test passes only when the measured counts equal the baseline exactly. Otherwise it fails and lists every
difference as `<file> <category>: baseline <b>, measured <m>`. A rise and a new file read "added native reference";
a fall and a vanished file read "lower the baseline". On any difference it writes the full measured baseline to a
file under the system's temporary directory and names that path, so lowering the baseline is a copy. The test writes
nothing under the repository.

On every run it prints the totals per category and the number of files with a count, through `ITestOutputHelper`.

### 3.4 Where it runs

`tests/Darkraise.Tests/Portability/Win32UINativeReferenceTests.cs`, an xUnit class of the portable core suite, with
its counter in a small internal class beside it. It finds the repository through `CallSiteCensus.RepositoryRoot()`
and needs no Windows API, so it runs in every Linux push job and in the Windows and macOS dispatches through
`tools/test.sh --project core`.

## Acceptance

A1. [test, high] The test compiles `src/Darkraise.Win32UI`'s sources on Linux and counts, per counted file, the names that bind to native declarations in the four categories of §3.1, and passes when the counts equal the committed baseline.
A2. [test, neg, high] One added `NativeMethods` call, `NativeConstants` constant, native struct type or Direct2D type in a counted file makes the test fail, naming the file, the category, the baseline and the measured count.
A3. [test, neg, high] One removed native reference makes the test fail with "lower the baseline", naming the file, until the baseline is lowered.
A4. [test, neg, high] A new counted file with a native reference fails as a rise from zero; a baseline entry whose file no longer exists, or no longer has that count, fails as stale.
A5. [test, neg, high] Native references inside the declaration homes and the platform folders of §3.1 (`Platform/Windows/`, `Automation/`, `AutomationApp/`, `Imaging/`) are not counted.
A6. [test, neg, high] The container class name in `NativeMethods.X` and `NativeConstants.X`, and an instance member of a native type (`rect.Left`), are not counted; the method or constant `X` and the type name are.
A7. [test, neg, high] A name in a counted file that binds to nothing fails the test and is listed when its text equals a native type's name or it is a member accessed through a native type; a generated member such as `JsonContext.Default` is not listed.
A8. [test, neg, high] The test creates, changes or deletes no file under the repository; on a difference it writes the measured baseline to a file under the system's temporary directory and names its path.
A9. [test, high] On every run the test prints the totals per category and the number of counted files with a non-zero count.
A10. [test, high] The committed baseline makes the test pass at the commit that adds it, and its totals match the counter's run on that tree.
A11. [test, high] The test runs in the portable core suite (`tools/test.sh --project core`) and finishes in under 60 seconds on the dev host in a Debug build.
A12. [demo, high] `CLAUDE.md` says where the baseline is, what a failure means, and how to lower the baseline from the file the failure names.

## Riskiest assumption

That a compilation of Win32UI's sources inside the Linux test host, without the project's source generators, binds
every native reference. Evidence: a throwaway probe on 2026-12-10 (Roslyn 5.9.0, `net10.0` console, Release, the
references and options of §3.2) parsed 1,074 files and compiled them in 6.5 s with 325 errors, all from generators
not run (CS8795 partial methods with no body ×168, CS0170 and CS0165 definite assignment that follows from them,
JSON contexts' missing members); the semantic walk took 13.5 s in all. It found 530 `pinvoke`, 736 `constant`, 274
`type` and 179 `direct2d` references in 111 counted files. The 190 names that bound to nothing were `nameof` (180),
`notnull` (4), a JSON context's `Default` (2), `PointF`, `LayoutPadding`, `StackPanel` and `AutomationClipboard`:
none is a native type's name or a member reached through a native type. `Default` is also the name of a member of
native structs, so the plan's rule for an unbound name looks only at type names and native-qualified members.
