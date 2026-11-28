# Data Module Architecture Guards Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: dforge:executing-plans. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Ship the data module's guard tests (rules G1 to G7 with their fixtures), its README and its `CLAUDE.md` entries, so that R1 and R2 fail a test from the first data type added.

**Architecture:** A reflection-based scanner in the core test project reads an assembly's types, signatures, method bodies and custom attributes and reports rule violations for the types a root namespace selects. It extends the IL walker the codec work already merged (`IlTypeReferences`) with a member-level walk instead of adding a second IL reader. The same scanner runs over `Darkraise.dll` with the production rules (zero violations, vacuous today) and over fixture namespaces in the test assembly that each break or nearly break one rule.

**Tech Stack:** C# / .NET 10 (`net10.0`), `System.Reflection` (`MethodBody`, `CustomAttributeData`, `Module.Resolve*`), xUnit v3 on Microsoft Testing Platform. No runtime code, no package added.

**Spec:** docs/dforge/specs/2026-11-29-data-architecture-design.md

**Execution:** inline — `claude --model opus --effort high` — the highest task total is 6 (Task 1), which the floor table puts on Opus at high effort

**Parallelism:** sequential — inline execution

**Task check:** `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- bash -c 'dotnet build tests/Darkraise.Tests/Darkraise.Tests.csproj -c Release -m:2 && timeout 900 dotnet tests/Darkraise.Tests/bin/Release/net10.0/Darkraise.Tests.dll --no-ansi --filter "FullyQualifiedName~Darkraise.Tests.Data.Guards|FullyQualifiedName~Darkraise.Imaging.Tests.Architecture"'; rc=$?; dotnet build-server shutdown; exit $rc` — rule 3: a namespace filter on the suite's own executable, on the dev host under the memory cap (spec decision 10)

**Integration check:** `ALLOW_PUSH=1 git push origin HEAD:feat/data-architecture && tools/ci-wait.sh`

**CI:** `.github/workflows/ci.yml .github/workflows/portable-tests.yml .github/workflows/publish.yml` — platforms: Windows Git Bash, macOS — local: `python3 -m unittest discover -s tools/tests -v`; `dotnet build tests/Darkraise.Tests/Darkraise.Tests.csproj -c Release -m:2` — uncovered: Windows Git Bash, macOS

**Worktree setup:** the plan, the spec and the register are committed on `docs/data-programme` (`git add -f`, done by the planning session's handoff; `git status --short` is empty there), and that branch is fast-forwarded into `master` in the primary checkout (`git -C ../darkraise-framework merge --ff-only docs/data-programme`, which the owner authorised at the spec review, no push); then `git worktree add ../darkraise-framework-data-architecture -b feat/data-architecture master` (spec `Worktree: worktree`). Nothing is installed; the first Task check restores and builds.

**Plan review:** 2026-11-29 — dforge:judge-opus — executability 13 / coherence 18 / coverage 18 / assumptions 14 (round 1)

## Global Constraints

- Test code only. No file under `src/` changes except the new `src/Darkraise/Data/README.md`; no package reference, native import or source generator is added anywhere.
- The test project builds with `TreatWarningsAsErrors` and `AnalysisLevel=latest-recommended`. A fixture that trips an analyzer or compiler warning by design carries a `#pragma warning disable <ids>` at the top of its own file with a one-line reason; nothing is added to the project file's `NoWarn`.
- File-scoped namespaces, one namespace per file. `csharpier format <files>` (printWidth 130) on every file touched; never `dotnet csharpier`.
- Tests never use `typeof(...)` on a type carrying `[Experimental]`: they name such fixtures by string.
- Every fixture type outside `Darkraise.Tests.Data.Guards.Fixtures.Experimental` is `internal`, so rule G6 reports nothing for it.
- Builds and tests on the dev host run only under the memory cap of the Task check line, with an explicit timeout, and are followed by `dotnet build-server shutdown`. The branch is pushed once, for the Integration check; `master` is never pushed.
- Commits: `<type>(<scope>): <subject>`, subject at most 50 characters, imperative, no attribution line. `docs/dforge` is git-ignored: new files there need `git add -f`.
- Windows Git Bash: a native program given a path built from `$PWD`, `$(pwd)` or `$TMPDIR` gets a POSIX form it cannot open; convert with `cygpath -m` first.
- Windows Git Bash: the same directory is `/c/Users/x` in the shell and `C:/Users/x` from a native tool; normalise both sides with `cygpath -m`, or compare with `-ef`.
- Windows Git Bash: files a Windows tool wrote, and native program output, end lines with `\r`; pipe through `tr -d '\r'` before comparing or parsing.
- Windows Git Bash: `awk -v name=value` processes backslash escapes in the value; pass it in the environment and read `ENVIRON["NAME"]`.
- Windows Git Bash: Node's `import()` of an absolute `D:/x/y.mjs` fails; import with `import(pathToFileURL(path).href)`.
- macOS: BSD `sed -i` requires a suffix argument; write a temporary file and `mv` it over the original.
- macOS: BSD `date` has no `date -d`; use `date -r <epoch>` or compute the value in awk.
- macOS: BSD `readlink` lacks `readlink -f` before 12.3; resolve with `cd "$(dirname "$p")" && pwd -P`.

## Contracts

**C1. Member walk.** `IlTypeReferences.Members(MethodBase method)` returns `IEnumerable<MemberInfo>`, in `tests/Darkraise.Tests/Imaging/Architecture/IlTypeReferences.cs` (namespace `Darkraise.Imaging.Tests.Architecture`). It yields, in IL order, one resolved `Type`, `FieldInfo` or `MethodBase` for each `InlineType`, `InlineMethod`, `InlineField` and `InlineTok` operand of the method's body, and nothing for a method with no body. `IlTypeReferences.Of(Type)` and `IlTypeReferences.Add(Type?, ISet<Type>)` keep their signatures and results.

**C2. Files and namespaces.** Scanner code is in `tests/Darkraise.Tests/Data/Guards/`, namespace `Darkraise.Tests.Data.Guards`: `GuardViolation.cs`, `GuardRules.cs`, `GuardScanner.cs`, `LayerTable.cs`. Fixtures are in `tests/Darkraise.Tests/Data/Guards/Fixtures/<Root>/…`, namespace `Darkraise.Tests.Data.Guards.Fixtures.<Root>…`; `F` below abbreviates `Darkraise.Tests.Data.Guards.Fixtures`.

**C3. Violation.** `internal sealed record GuardViolation(string Rule, string Type, string Member, string Position, string Target)`.
- `Rule`: `G1` to `G7`.
- `Type`: the full name of the outermost declaring type of the code that holds the reference; `""` for G7.
- `Member`: the metadata name of the method, constructor (`.ctor`, `.cctor`), field, property or event that holds it; `""` for a type-level position and for G6 and G7.
- `Position`: one of `base`, `interface`, `field`, `property`, `event`, `signature`, `local`, `constraint`, `catch`, `body`, `attribute`; `""` for G6 and G7. A generic argument, array element or pointer target is reported at the position of the type that contains it.
- `Target`: G1 to G3, `<declaring type's full name, generic definition>.<method name>` (`System.Type.MakeGenericType`, ``System.Linq.Expressions.Expression`1.Compile``), or for a `System.Reflection.Emit` type its full name; G4, the suppression's check id (its second constructor argument, `IL2026`); G5, the referenced type's full name, or the string for a string argument; G6, the diagnostic id found or `""`; G7, the assembly's simple name.

**C4. Rules.** `internal sealed record GuardRules(string Root, string Logging, string DependencyInjection, IReadOnlyDictionary<string, string> CompileAllowed, IReadOnlyDictionary<string, string> InvokeAllowed, IReadOnlyDictionary<string, string> SuppressAllowed)`. Each dictionary maps a name to its reason. `CompileAllowed` (G2) and `InvokeAllowed` (G3) are keyed by an outermost type's full name; `SuppressAllowed` (G4) by `<outermost type's full name>.<member name>`, or the type's full name for an attribute on the type. `GuardRules.Production` is `Root = "Darkraise.Data"`, `Logging = "Darkraise.Logging"`, `DependencyInjection = "Darkraise.DependencyInjection"`, `CompileAllowed = { "Darkraise.Data.Query.ParameterEvaluator": "evaluates query parameter values (spec §3.6)" }`, and the other two empty.

**C5. Scanner.** `internal static class GuardScanner` with:
- `static IReadOnlyList<GuardViolation> Scan(Assembly assembly, GuardRules rules)`: rules G1 to G6 over every type whose outermost declaring type's namespace equals `rules.Root` or starts with `rules.Root + "."`. The result holds distinct violations, ordered by `Rule`, `Type`, `Member`, `Position`, `Target` (ordinal). Task 2 creates it with G1 to G4, Task 3 adds G5, Task 4 adds G6.
- `static IReadOnlyList<GuardViolation> AssemblyReferences(IEnumerable<string> referencedAssemblyNames)`: rule G7 (Task 4).

**C6. Forbidden members.** A member reference is one that `IlTypeReferences.Members` yields from a method body (a call, a `newobj`, a method group's `ldftn`, a `ldtoken`). Matching is by the resolved member's declaring type (its generic definition) and name.
- G1: `System.Type.MakeGenericType`; `System.Reflection.MethodInfo.MakeGenericMethod`; `System.Activator.CreateInstance` when the method is not generic and its first parameter is `System.Type`; the static `System.Type.GetType` when its first parameter is `string`; and any type whose namespace is `System.Reflection.Emit`, in any position of C3.
- G2: `System.Linq.Expressions.LambdaExpression.Compile` and ``System.Linq.Expressions.Expression`1.Compile``, any overload, unless `CompileAllowed` names the outermost type.
- G3: `System.Reflection.PropertyInfo.GetValue` and `SetValue`, `System.Reflection.FieldInfo.SetValue`, `System.Reflection.MethodBase.Invoke`, `System.Reflection.ConstructorInfo.Invoke`, `System.Reflection.MethodInvoker.Invoke`, `System.Delegate.DynamicInvoke`, `System.Type.InvokeMember`, any overload, unless `InvokeAllowed` names the outermost type.
- G4: a `System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessageAttribute` on a type, method, constructor, field, property or event, unless `SuppressAllowed` names it. `Position` is `attribute`.

**C7. Layer table** (`LayerTable.cs`, used by G5). Rows are namespaces relative to `rules.Root`; a namespace takes the row with the longest prefix on a dot boundary, so `Metadata.Builders` and any deeper namespace take their parent's row, and the root row is `""`. A reference from a type in the scanned assembly to a type in the same assembly is allowed when the target's row is the source's row, or is in the source row's allowed set below (closure already applied), or the target is outside the root and its namespace equals or is under `rules.Logging` (every row but `Migrations`) or `rules.DependencyInjection` (the root row only). Any other same-assembly target is a G5 violation. A target in another assembly is never one.

| Row | May reference (rows), besides itself |
|---|---|
| `Drivers` | none |
| `Drivers.Postgres`, `Drivers.MySql`, `Drivers.SqlServer`, `Drivers.Sqlite` | `Drivers` |
| `Sql` | `Drivers` |
| `Metadata` | `Drivers` |
| `ChangeTracking` | `Metadata`, `Drivers` |
| `Query` | `Metadata`, `Sql`, `Drivers`, `ChangeTracking` |
| `Providers` | `Drivers`, `Sql`, `Metadata`, `Query`, `ChangeTracking` |
| `Providers.<X>` for `<X>` in `Postgres`, `MySql`, `SqlServer`, `Sqlite` | `Providers`, `Drivers`, `Sql`, `Metadata`, `Query`, `ChangeTracking`, `Drivers.<X>` |
| `""` (the root) | `Drivers`, `Sql`, `Metadata`, `ChangeTracking`, `Query`, `Providers` |
| `Migrations` | none, and no outside namespace either, until its epic fixes the row |

The one exception: a type declared exactly in the root namespace and named `<X>DbContextOptionsExtensions` may also reference `Providers.<X>` and `Drivers.<X>` for its own `<X>`.

Not a reference, as source or as target: a type of the scanned assembly whose outermost declaring type carries `[CompilerGenerated]`, or whose name starts with `<`, or whose namespace is `System.Runtime.CompilerServices` or `Microsoft.CodeAnalysis`. A string argument of a custom attribute that starts with `rules.Root + "."` is a reference to the namespace before its last dot, with the string as `Target`.

**C8. Positions G5 reads.** Base type; `GetInterfaces()`; field, property and event types; return and parameter types of methods and constructors; `MethodBody.LocalVariables`; generic parameter constraints of types and methods; `ExceptionHandlingClauses` catch types; the members of C1 with their declaring, field, return, parameter and generic argument types; and `GetCustomAttributesData()` on types, methods, constructors, fields, properties, events and parameters (attribute type, `Type` arguments including arrays of them, positional and named, and string arguments as C7 says).

**C9. Fixture rule sets.** `GuardFixtures.Rules(string root)` (in the test project, `tests/Darkraise.Tests/Data/Guards/GuardFixtures.cs`) returns `new GuardRules(F + "." + root, F + ".Core.Logging", F + ".Core.DependencyInjection", empty, empty, empty)`; tests add allow-list entries with `with`. `GuardFixtures.Assembly` is the test assembly, and `GuardFixtures.Root` is the constant `"Darkraise.Tests.Data.Guards.Fixtures"`, which is what `F` stands for in every test contract below: tests build names as `GuardFixtures.Root + ".Members.Forbidden"` and never repeat the literal.

## Assumptions (evidence)

- The codec work's architecture helper is on `master`: `tests/Darkraise.Tests/Imaging/Architecture/IlTypeReferences.cs` walks IL through `System.Reflection` and returns types only (read 2026-11-29). Spec §3.10 says the scanner extends it instead of duplicating it, so the scanner is reflection-based, not `System.Reflection.Metadata`-based; Task 5 updates that sentence of the spec.
- `tools/test.sh` is a Windows tool; the Linux CI leg runs the suite's dll itself (`.github/workflows/portable-tests.yml`, the comment above its Test step, read 2026-11-29). The Task check therefore runs the dll under the memory cap instead of the `tools/test.sh` the spec's §3.12 names.
- `dotnet` 10.0.404 and `systemd-run` are on the dev host (`which dotnet; dotnet --version; which systemd-run`, 2026-11-29). That this checkout restores and builds there is unverified — Task 1's first Task check verifies it.
- `Darkraise.csproj` has no `PackageReference` and no `FrameworkReference` (`src/Darkraise/Darkraise.csproj`, read 2026-11-29), so every assembly `Darkraise.dll` references should be in the shared framework directory; unverified — Task 4's production G7 test verifies it.
- The test project does not enable the trim or AOT analyzers (`tests/Darkraise.Tests/Darkraise.Tests.csproj` has no `IsAotCompatible`, read 2026-11-29), so fixtures that call `Type.MakeGenericType` or `Type.GetType(string)` compile without IL warnings; unverified — Task 2's build verifies it.
- `Migrations` gets an empty row (C7): the spec says its references are "fixed by its epic", and an empty row forces that epic to edit the table. Sub-namespaces inherit their parent's row; the spec's table lists only the top namespaces.
- Roslyn compiles lambdas, async methods and iterators into nested types of the declaring type, which is why attribution goes through the outermost declaring type (spec §3.10); Task 2's `Generated` fixtures verify it.
- Other branches may edit `tests/Darkraise.Tests/Imaging/Architecture` (the codec work created it: `git log --oneline -- tests/Darkraise.Tests/Imaging/Architecture`, 2026-11-29; whether an open branch touches it now is unverified), so Task 1 keeps its change to `IlTypeReferences.cs` inside `Walk` and one new method, to keep a later merge small.
- The test project sets `TreatWarningsAsErrors` and `AnalysisLevel=latest-recommended` (`tests/Darkraise.Tests/Darkraise.Tests.csproj`, read 2026-11-29), which is why fixtures carry their own `#pragma`.
- Plan review round 1 scored executability 13: its cause was probes and fixtures whose discarded `typeof` emits no IL. Decision: every probe and fixture now returns or stores what it names (Tasks 1 and 2), and no second round runs, since no finding was Critical and no score was 8 or below.

## Task index

1. Member walk in IlTypeReferences
2. Guard scanner with the member rules G1 to G4
3. Layer rule G5
4. Rules G6 and G7, and the production scan
5. Module README and CLAUDE.md entries

---

### Task 1: Member walk in IlTypeReferences

**Files:**
- Modify: `tests/Darkraise.Tests/Imaging/Architecture/IlTypeReferences.cs` (the `Walk` method and one new public method)
- Test: `tests/Darkraise.Tests/Imaging/Architecture/IlTypeReferencesTests.cs` (new)

**Interfaces:**
- Consumes: nothing
- Produces: C1

**Items:** 2

**Depends on:** none

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

A discarded `typeof` or a constant-folded call emits no IL (`CodecModuleBoundaryTests.cs`, the comment above `Seen = typeof(TileFormat);`), so every probe returns or stores what it names. Probe methods are private static methods of the test class, found with `typeof(IlTypeReferencesTests).GetMethod(name, BindingFlags.NonPublic | BindingFlags.Static)`.

- `tests/Darkraise.Tests/Imaging/Architecture/IlTypeReferencesTests.cs::Members_YieldsTypeConstructorFieldAndMethodInIlOrder` (unit): given a probe `static object Probe(List<object> sink)` whose body is, in this order, `sink.Add(typeof(List<int>));`, `var builder = new StringBuilder();`, `builder.Append(string.Empty);`, `sink.Add(string.Concat("a", builder.ToString()));`, `return sink;` (a discarded `typeof` emits no IL, so the probe stores it), asserts that `IlTypeReferences.Members(probe)` filtered to the four members below yields exactly them in this order: the `Type` `typeof(List<int>)`, the `ConstructorInfo` `StringBuilder..ctor()`, the `FieldInfo` `string.Empty`, the `MethodInfo` `string.Concat(string, string)`; fails today because `IlTypeReferences.Members` does not exist.
- `tests/Darkraise.Tests/Imaging/Architecture/IlTypeReferencesTests.cs::Members_YieldsAMethodGroupTarget` (unit): given a probe `static Func<string, string?> Probe()` whose body is `return string.IsInterned;`, asserts the result contains the `MethodInfo` `string.IsInterned(string)`; fails today because `Members` does not exist.
- `tests/Darkraise.Tests/Imaging/Architecture/IlTypeReferencesTests.cs::Members_OfAMethodWithoutABody_IsEmpty` (unit): given `typeof(IDisposable).GetMethod("Dispose")`, asserts the result is empty; fails today because `Members` does not exist.
- `tests/Darkraise.Tests/Imaging/Architecture/IlTypeReferencesTests.cs::Of_StillNamesDeclaringSignatureAndTokenTypes` (unit): given a private nested probe type with one method `static Type Probe(string a, string b)` whose body is `_ = string.Concat(a, b); return typeof(Uri);`, asserts `IlTypeReferences.Of(probeType)` contains `typeof(string)` and `typeof(Uri)`; it passes before the change and must still pass after it, which pins that `Of` keeps its result.

- [ ] **Step 2: Run test to verify it fails**

Run: the header's Task check command.
Expected: the build fails with CS0117, `IlTypeReferences` does not contain a definition for `Members`. This is also the first build on the dev host: a restore or build failure that is not CS0117 is the "unverified" assumption failing; stop and record it in the ledger.

- [ ] **Step 3: Implement**

1. In `IlTypeReferences`, add `public static IEnumerable<MemberInfo> Members(MethodBase method)`. It holds the loop that `Walk` holds today: read the body with `method.GetMethodBody()?.GetILAsByteArray()`, return nothing when it is null, decode each opcode through the existing `OneByte`/`TwoByte` tables with the same unknown-opcode exceptions, skip operands by `OperandType` as today, and for `InlineType`, `InlineMethod`, `InlineField` and `InlineTok` yield what `module.ResolveType`, `ResolveMethod`, `ResolveField` and `ResolveMember` return, called with the same generic type and method arguments `Walk` computes today. A resolved null is skipped.
2. Rewrite `Walk(MethodBase method, ISet<Type> found)` as a loop over `Members(method)` that passes each member to the existing `AddMember`. `AddMember`, `Add`, `Of`, `Token` and the static constructor do not change.
3. Nothing else in the file changes, and no other file under `tests/Darkraise.Tests/Imaging/Architecture` changes.

- [ ] **Step 4: Run test to verify it passes**

Run: the header's Task check command.
Expected: PASS, including the existing `Darkraise.Imaging.Tests.Architecture` tests (`CodecModuleBoundaryTests` among them), with no test failed.

- [ ] **Step 5: Commit**

```bash
csharpier format tests/Darkraise.Tests/Imaging/Architecture/IlTypeReferences.cs tests/Darkraise.Tests/Imaging/Architecture/IlTypeReferencesTests.cs
git add tests/Darkraise.Tests/Imaging/Architecture/IlTypeReferences.cs tests/Darkraise.Tests/Imaging/Architecture/IlTypeReferencesTests.cs
git commit -m "test(architecture): walk IL member references"
```

### Task 2: Guard scanner with the member rules G1 to G4

**Files:**
- Create: `tests/Darkraise.Tests/Data/Guards/GuardViolation.cs`
- Create: `tests/Darkraise.Tests/Data/Guards/GuardRules.cs`
- Create: `tests/Darkraise.Tests/Data/Guards/GuardScanner.cs`
- Create: `tests/Darkraise.Tests/Data/Guards/GuardFixtures.cs`
- Create: `tests/Darkraise.Tests/Data/Guards/Fixtures/Members/Forbidden.cs`
- Create: `tests/Darkraise.Tests/Data/Guards/Fixtures/Members/NearNeighbours.cs`
- Create: `tests/Darkraise.Tests/Data/Guards/Fixtures/Allowed/AllowListed.cs`
- Create: `tests/Darkraise.Tests/Data/Guards/Fixtures/Generated/Holders.cs`
- Test: `tests/Darkraise.Tests/Data/Guards/MemberRuleTests.cs`

**Interfaces:**
- Consumes: C1
- Produces: C3, C4, C5 (`Scan` with G1 to G4), C6, C9

**Items:** 2, 4

**Depends on:** Task 1

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 0 = 5

- [ ] **Step 1: Write the failing test**

Fixtures first; every fixture type is `internal static` unless stated, and every method is `internal static`.

`F.Members.Forbidden`, one method per forbidden member. Each method returns `object?` and its body is a single `return` of the expression that references the member (or of `null` after the call, for a `void` member), because the compiler emits no IL for a discarded `typeof`; no fixture stores into a type of another namespace:

| Method | Body references | Rule | Target |
|---|---|---|---|
| `EmitType` | `typeof(System.Reflection.Emit.DynamicMethod)` | G1 | `System.Reflection.Emit.DynamicMethod` |
| `MakeGenericType` | `typeof(List<>).MakeGenericType(typeof(int))` | G1 | `System.Type.MakeGenericType` |
| `MakeGenericMethod` | `MethodInfo.MakeGenericMethod(typeof(int))` on any generic method definition | G1 | `System.Reflection.MethodInfo.MakeGenericMethod` |
| `ActivatorCreateInstanceOfType` | `Activator.CreateInstance(typeof(object))` | G1 | `System.Activator.CreateInstance` |
| `TypeGetTypeByName` | `Type.GetType("System.Object")` | G1 | `System.Type.GetType` |
| `LambdaCompile` | `LambdaExpression.Compile()` on a `LambdaExpression` variable | G2 | `System.Linq.Expressions.LambdaExpression.Compile` |
| `ExpressionOfTCompile` | `Expression<Func<int>>.Compile()` | G2 | ``System.Linq.Expressions.Expression`1.Compile`` |
| `PropertyGetValue` | `PropertyInfo.GetValue(object)` | G3 | `System.Reflection.PropertyInfo.GetValue` |
| `PropertySetValue` | `PropertyInfo.SetValue(object, object)` | G3 | `System.Reflection.PropertyInfo.SetValue` |
| `FieldSetValue` | `FieldInfo.SetValue(object, object)` | G3 | `System.Reflection.FieldInfo.SetValue` |
| `MethodInvoke` | `MethodInfo.Invoke(object, object[])` | G3 | `System.Reflection.MethodBase.Invoke` |
| `ConstructorInvoke` | `ConstructorInfo.Invoke(object[])` | G3 | `System.Reflection.ConstructorInfo.Invoke` |
| `MethodInvokerInvoke` | `MethodInvoker.Create(method).Invoke(null)` | G3 | `System.Reflection.MethodInvoker.Invoke` |
| `DelegateDynamicInvoke` | `Delegate.DynamicInvoke()` | G3 | `System.Delegate.DynamicInvoke` |
| `TypeInvokeMember` | `Type.InvokeMember(...)` | G3 | `System.Type.InvokeMember` |
| `Suppressed` | empty body; carries `[UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "fixture")]` | G4 | `IL2026` |

`F.Members.NearNeighbours`, one method each, returning its expression the same way: `GetGenericArguments` (`typeof(List<int>).GetGenericArguments()`), `TypeOfConstructedGeneric` (`typeof(List<int>)`), `ActivatorCreateInstanceGeneric` (`Activator.CreateInstance<object>()`), `PropertyName` (`PropertyInfo.Name`), `FieldGetValue` (`FieldInfo.GetValue(null)`), `CreateDelegate` (`MethodInfo.CreateDelegate<Func<string, string?>>()`), `ConstructorInvokerInvoke` (`ConstructorInvoker.Create(constructor).Invoke()`), `ObjectGetType` (`new object().GetType()`).

`F.Allowed.AllowListed`: `Compile` (`LambdaExpression.Compile()`), `Invoke` (`PropertyInfo.GetValue(object)`), `Suppressed` (the attribute above), `MakeGenericType` (as in `Forbidden`).

`F.Generated` (file `Holders.cs`), each holder an `internal` non-static class whose one method reaches `typeof(List<>).MakeGenericType(typeof(int))`: `LambdaHolder.Run` (inside a lambda it creates and invokes), `AsyncHolder.RunAsync` (an `async Task` method, after `await Task.Yield()`), `IteratorHolder.Run` (an iterator, before its `yield return`), `NestedHolder` (inside a method of its nested class `Inner`), `MethodGroupHolder.Run` (returns the delegate `Func<Type[], Type> make = typeof(List<>).MakeGenericType;` without calling it). `AllowedAsyncHolder.RunAsync` is an `async Task` method that calls `PropertyInfo.GetValue(object)` after `await Task.Yield()`.

Tests, all in `tests/Darkraise.Tests/Data/Guards/MemberRuleTests.cs`:

- `::Scan_ReportsEveryForbiddenMemberAndNoNeighbour` (unit): given `GuardScanner.Scan(GuardFixtures.Assembly, GuardFixtures.Rules("Members"))`, asserts the result, as a set, equals exactly the 16 violations of the `Forbidden` table, each as `new GuardViolation(<Rule>, F + ".Members.Forbidden", <Method>, <Position>, <Target>)` with `Position` `attribute` for `Suppressed` and `body` for the other 15; fails today because `GuardScanner` does not exist. No violation names `NearNeighbours`, which the set equality already asserts.
- `::Scan_AllowListsExcuseOnlyTheirOwnRule` (unit): given `GuardFixtures.Rules("Allowed")` with `CompileAllowed` and `InvokeAllowed` each holding `F + ".Allowed.AllowListed"` and `SuppressAllowed` holding `F + ".Allowed.AllowListed.Suppressed"`, asserts the result equals exactly `[new GuardViolation("G1", F + ".Allowed.AllowListed", "MakeGenericType", "body", "System.Type.MakeGenericType")]`; fails today because `GuardScanner` does not exist.
- `::Scan_WithoutAllowLists_ReportsTheAllowListedFixture` (unit): given `GuardFixtures.Rules("Allowed")` unchanged, asserts the result's `(Rule, Member)` pairs equal exactly `{("G1", "MakeGenericType"), ("G2", "Compile"), ("G3", "Invoke"), ("G4", "Suppressed")}`; fails today because `GuardScanner` does not exist.
- `::Scan_AttributesCompilerGeneratedCodeToItsOutermostType` (unit): given `GuardFixtures.Rules("Generated")`, asserts that for each of `LambdaHolder`, `AsyncHolder`, `IteratorHolder`, `NestedHolder`, `MethodGroupHolder` the violations whose `Type` is `F + ".Generated.<holder>"` are not empty and all have `Rule` `G1` and `Target` `System.Type.MakeGenericType`, and that no violation's `Type` contains `+` or `<`; fails today because `GuardScanner` does not exist.
- `::Scan_AllowListCoversCompilerGeneratedCode` (unit): given `GuardFixtures.Rules("Generated")`, asserts exactly one distinct `Type` among `G3` violations, `F + ".Generated.AllowedAsyncHolder"`; and given the same rules with `InvokeAllowed` holding that name, asserts no `G3` violation; fails today because `GuardScanner` does not exist.

- [ ] **Step 2: Run test to verify it fails**

Run: the header's Task check command.
Expected: the build fails with CS0103 or CS0246 for `GuardScanner`, `GuardRules`, `GuardViolation` and `GuardFixtures`. Add the fixtures and tests first so that the only errors are those four names; any IL or analyzer warning from a fixture is fixed with the fixture file's own `#pragma` (Global Constraints).

- [ ] **Step 3: Implement**

1. `GuardViolation.cs`, `GuardRules.cs`: the records of C3 and C4, with `GuardRules.Production` as C4 states. `GuardFixtures.cs`: C9.
2. `GuardScanner.Scan(Assembly, GuardRules)`: take `assembly.GetTypes()`, keep each type whose outermost declaring type (walk `DeclaringType` to the top) has a namespace equal to `rules.Root` or starting with `rules.Root + "."`. For each kept type and each of its declared methods and constructors (`BindingFlags.DeclaredOnly | Public | NonPublic | Instance | Static`), pass every member of `IlTypeReferences.Members(method)` through the G1, G2 and G3 matchers of C6. A match yields a violation whose `Type` is the outermost type's `FullName`, `Member` the method's `Name`, `Position` `body`, `Target` as C3 states, unless the rule's allow list holds the outermost type's full name.
3. The G1 `System.Reflection.Emit` check runs on every `Type` member yielded and on the declaring type of every method and field yielded (through the type's generic definition and element type, as `IlTypeReferences.Add` unwraps them). Task 3 extends it to the other positions.
4. G4: for each kept type and each of its declared methods, constructors, fields, properties and events, read `GetCustomAttributesData()`; an attribute whose type's full name is `System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessageAttribute` yields a violation with `Member` the member's name (`""` on the type), `Position` `attribute` and `Target` the second constructor argument, unless `SuppressAllowed` holds `<outermost type full name>.<member name>` (or the type's full name).
5. Return the distinct violations in the order C5 states.
6. What must not change: `IlTypeReferences` (Task 1 finished it), and no file under `src/`.

- [ ] **Step 4: Run test to verify it passes**

Run: the header's Task check command.
Expected: PASS, with the five `MemberRuleTests` tests and Task 1's tests passing.

- [ ] **Step 5: Commit**

```bash
csharpier format tests/Darkraise.Tests/Data/Guards
git add tests/Darkraise.Tests/Data/Guards
git commit -m "test(data): add guard scanner for member rules"
```

### Task 3: Layer rule G5

**Files:**
- Create: `tests/Darkraise.Tests/Data/Guards/LayerTable.cs`
- Modify: `tests/Darkraise.Tests/Data/Guards/GuardScanner.cs`
- Create: `tests/Darkraise.Tests/Data/Guards/Fixtures/Layers/` (one file per namespace of the table below, named after its id)
- Create: `tests/Darkraise.Tests/Data/Guards/Fixtures/Core/` (`Logging.cs`, `DependencyInjection.cs`, `Entities.cs`)
- Create: `tests/Darkraise.Tests/Data/Guards/Fixtures/Positions/` (`Sql.cs`, `Drivers.cs`)
- Create: `tests/Darkraise.Tests/Data/Guards/Fixtures/CompilerOwn/Uses.cs`
- Test: `tests/Darkraise.Tests/Data/Guards/LayerRuleTests.cs`

**Interfaces:**
- Consumes: C3, C4, C5, C9
- Produces: C5 (`Scan` with G5), C7, C8

**Items:** 1, 4

**Depends on:** Task 2

**Evaluation:** files 1 - spec 2 - coupling 1 - risk 0 = 4

- [ ] **Step 1: Write the failing test**

Fixtures. Module namespaces under the root `F.Layers`, each with an id used in method names:

| Id | Namespace |
|---|---|
| `Root` | `F.Layers` |
| `Drivers` | `F.Layers.Drivers` |
| `DriversPostgres` | `F.Layers.Drivers.Postgres` |
| `DriversMySql` | `F.Layers.Drivers.MySql` |
| `Sql` | `F.Layers.Sql` |
| `Metadata` | `F.Layers.Metadata` |
| `MetadataBuilders` | `F.Layers.Metadata.Builders` |
| `ChangeTracking` | `F.Layers.ChangeTracking` |
| `Query` | `F.Layers.Query` |
| `Providers` | `F.Layers.Providers` |
| `ProvidersPostgres` | `F.Layers.Providers.Postgres` |
| `ProvidersMySql` | `F.Layers.Providers.MySql` |
| `Migrations` | `F.Layers.Migrations` |

Outside the root: `Logging` is `F.Core.Logging`, `DependencyInjection` is `F.Core.DependencyInjection`, `Entities` is `F.Core.Entities`.

Each of the 16 namespaces holds `internal static class Marker { internal static void Touch() { } }`. Each of the 13 module namespaces also holds `internal static class Calls` with one method `To<Id>()` for each of the other 15 ids, whose body is `<that namespace>.Marker.Touch();`.

Allowed targets, by source id (every other `To<Id>` is a violation):

| Source | Allowed targets |
|---|---|
| `Drivers` | `Logging` |
| `DriversPostgres` | `Drivers`, `Logging` |
| `DriversMySql` | `Drivers`, `Logging` |
| `Sql` | `Drivers`, `Logging` |
| `Metadata` | `MetadataBuilders`, `Drivers`, `Logging` |
| `MetadataBuilders` | `Metadata`, `Drivers`, `Logging` |
| `ChangeTracking` | `Metadata`, `MetadataBuilders`, `Drivers`, `Logging` |
| `Query` | `Metadata`, `MetadataBuilders`, `Sql`, `Drivers`, `ChangeTracking`, `Logging` |
| `Providers` | `Drivers`, `Sql`, `Metadata`, `MetadataBuilders`, `Query`, `ChangeTracking`, `Logging` |
| `ProvidersPostgres` | `Providers`, `Drivers`, `Sql`, `Metadata`, `MetadataBuilders`, `Query`, `ChangeTracking`, `Logging`, `DriversPostgres` |
| `ProvidersMySql` | `Providers`, `Drivers`, `Sql`, `Metadata`, `MetadataBuilders`, `Query`, `ChangeTracking`, `Logging`, `DriversMySql` |
| `Root` | `Drivers`, `Sql`, `Metadata`, `MetadataBuilders`, `ChangeTracking`, `Query`, `Providers`, `Logging`, `DependencyInjection` |
| `Migrations` | none |

Also in `F.Layers` (the root): `internal static class PostgresDbContextOptionsExtensions` with `ToProvidersPostgres`, `ToDriversPostgres`, `ToProvidersMySql`, `ToDriversMySql`, each touching that namespace's `Marker`.

Positions, root `F.Positions`. Targets in `F.Positions.Sql`: `internal class Thing` (with `internal static void Touch()`), `internal interface IThing`, `internal sealed class ThingAttribute : Attribute`, `internal sealed class ThingException : Exception`, `internal delegate void ThingHandler();`. Sources in `F.Positions.Drivers`, with `PositionMarkerAttribute` (an `internal sealed` attribute there with constructors `(Type type)` and `(string name)`); in the table `…X` abbreviates `F.Positions.Sql.X`:

| Source type | Shape | Member | Position | Target |
|---|---|---|---|---|
| `BaseTypePosition` | `: Thing` | `""` | `base` | `F.Positions.Sql.Thing` |
| `InterfacePosition` | `: IThing` | `""` | `interface` | `F.Positions.Sql.IThing` |
| `FieldPosition` | `internal Thing? Value;` | `Value` | `field` | `…Thing` |
| `PropertyPosition` | `internal Thing? Value { get; set; }` | `Value` | `property` | `…Thing` |
| `EventPosition` | `internal event ThingHandler? Raised;` | `Raised` | `event` | `…ThingHandler` |
| `SignaturePosition` | `internal static void Take(Thing? value) { }` | `Take` | `signature` | `…Thing` |
| `GenericArgumentPosition` | `internal List<Thing>? Values;` | `Values` | `field` | `…Thing` |
| `LocalPosition` | `internal static object? Run(bool flag, object? source)` whose body declares `Thing? local = null;`, assigns `local = (Thing?)source;` inside `if (flag)`, and returns `local` | `Run` | `local` | `…Thing` |
| `ConstraintPosition<T>` | `where T : Thing` | `""` | `constraint` | `…Thing` |
| `CatchPosition` | a method `Run(Action action)` with `try { action(); } catch (ThingException) { }` | `Run` | `catch` | `…ThingException` |
| `CallPosition` | `Run()` calls `Thing.Touch()` | `Run` | `body` | `…Thing` |
| `CreationPosition` | `Run()` returns `(object)new Thing()` | `Run` | `body` | `…Thing` |
| `CastPosition` | `Run(object value)` returns `value is Thing` | `Run` | `body` | `…Thing` |
| `TypeOfPosition` | `Run()` returns `typeof(Thing)` | `Run` | `body` | `…Thing` |
| `AttributeTypePosition` | carries `[Thing]` | `""` | `attribute` | `…ThingAttribute` |
| `AttributeTypeOfPosition` | carries `[PositionMarker(typeof(Thing))]` | `""` | `attribute` | `…Thing` |
| `AttributeStringPosition` | carries `[PositionMarker("Darkraise.Tests.Data.Guards.Fixtures.Positions.Sql.Thing")]` | `""` | `attribute` | that string |

`F.CompilerOwn.Uses` (`internal static`): a `string?` property, `internal static ReadOnlySpan<byte> Bytes => "abc"u8;`, `internal static IReadOnlyList<int> Numbers => [1, 2, 3];` and `internal static ReadOnlySpan<int> Table => [1, 2, 3, 4, 5, 6, 7, 8, 9];`.

Tests, all in `tests/Darkraise.Tests/Data/Guards/LayerRuleTests.cs`:

- `::Scan_ReportsExactlyTheCallsTheTableForbids` (unit): given `GuardScanner.Scan(GuardFixtures.Assembly, GuardFixtures.Rules("Layers"))`, takes the `G5` violations whose `Type` ends with `.Calls`, maps each to `(source id, Member)`, and asserts the set equals exactly: for every source id, `To<Id>` for each of the other 15 ids that the allowed table above does not list for it. The expected set is built in the test from a literal copy of that table, not from `LayerTable`; fails today because `Scan` reports no `G5`.
- `::Scan_ExtensionTypeReachesOnlyItsOwnProvider` (unit): same scan; asserts the `G5` violations whose `Type` is `F + ".Layers.PostgresDbContextOptionsExtensions"` have exactly the `Member`s `ToProvidersMySql` and `ToDriversMySql`; fails today because `Scan` reports no `G5`.
- `::Scan_ReportsAReferenceInEveryPosition` (unit, a theory with one row per line of the positions table): given `GuardFixtures.Rules("Positions")`, asserts the result contains `new GuardViolation("G5", F + ".Positions.Drivers.<source type, with `1 for the generic one>", <Member>, <Position>, <Target>)`; fails today because `Scan` reports no `G5`.
- `::Scan_DoesNotReportTheCompilersOwnTypes` (unit): given `GuardFixtures.Rules("CompilerOwn")`, asserts the result is empty, and asserts `GuardFixtures.Assembly.GetTypes()` holds at least one type whose name starts with `<` (so the fixture did make the compiler emit its own types); fails today only once G5 exists without the exemption, so write it with the others and expect it to pass after Step 3.
- `::Scan_ReportsAnEmitTypeOutsideAMethodBody` (unit): given one more fixture, `F.Positions.Drivers.EmitFieldPosition` with the field `internal System.Reflection.Emit.OpCode Value;`, asserts the `Positions` scan contains `new GuardViolation("G1", F + ".Positions.Drivers.EmitFieldPosition", "Value", "field", "System.Reflection.Emit.OpCode")`; fails today because G1 reads method bodies only.

- [ ] **Step 2: Run test to verify it fails**

Run: the header's Task check command.
Expected: FAIL in `LayerRuleTests`: the three G5 tests and the Emit test report missing violations; `Scan_DoesNotReportTheCompilersOwnTypes` passes.

- [ ] **Step 3: Implement**

1. `LayerTable.cs`: `internal static class LayerTable` holding the rows of C7 as data (row name to allowed row names, closure already applied as the C7 table shows it), the four provider names, and `static bool Allows(GuardRules rules, Type source, Type target)` implementing C7: the same-assembly test, the compiler's-own-types exemption for source and target, the longest-prefix row lookup on dot boundaries, the `Logging` and `DependencyInjection` namespaces, the `Migrations` row, and the `<X>DbContextOptionsExtensions` exception (the source's outermost type is declared exactly in `rules.Root` and has that name). A second method classifies a string argument: `static bool AllowsName(GuardRules rules, Type source, string typeName)`, with the namespace taken as the text before the last dot.
2. In `GuardScanner.Scan`, add a pass that, for each kept type, visits every position of C8 (a new walk, on purpose: the `References` walk in `CodecModuleBoundaryTests` is private, records no position, and reads neither locals, catch clauses nor attribute strings; that file is not touched) and, for each type found there (unwrapped as `IlTypeReferences.Add` unwraps: element types, generic arguments, then the generic definition), yields a `G5` violation when `LayerTable.Allows` is false, with `Member` and `Position` as C3 states and `Target` the type's `FullName`. A reference a type makes to itself or to its own nested types is never a violation.
3. Feed the same visited types to the G1 `System.Reflection.Emit` check, so that it covers every position; a body reference keeps `Position` `body`.
4. Interfaces come from `type.GetInterfaces()`; a local from `MethodBody.LocalVariables`; a catch type from `ExceptionHandlingClauses` whose `Flags` is `Clause`. Custom attributes are read on the type and on its declared methods, constructors, fields, properties, events and each method's parameters.
5. What must not change: the results of Task 2's five tests.

- [ ] **Step 4: Run test to verify it passes**

Run: the header's Task check command.
Expected: PASS, with `LayerRuleTests`, `MemberRuleTests` and Task 1's tests passing.

- [ ] **Step 5: Commit**

```bash
csharpier format tests/Darkraise.Tests/Data/Guards
git add tests/Darkraise.Tests/Data/Guards
git commit -m "test(data): guard the data module's layer table"
```

### Task 4: Rules G6 and G7, and the production scan

**Files:**
- Modify: `tests/Darkraise.Tests/Data/Guards/GuardScanner.cs`
- Create: `tests/Darkraise.Tests/Data/Guards/Fixtures/Experimental/Types.cs`
- Test: `tests/Darkraise.Tests/Data/Guards/ModuleGuardTests.cs`

**Interfaces:**
- Consumes: C3, C4, C5, C7, C9
- Produces: C5 (`Scan` with G6, `AssemblyReferences`)

**Items:** 1, 2, 4

**Depends on:** Task 3

**Evaluation:** files 1 - spec 2 - coupling 1 - risk 0 = 4

- [ ] **Step 1: Write the failing test**

Fixtures in `F.Experimental` (file `Types.cs`): `[Experimental("DRDATA001")] public sealed class Marked` with a nested `public sealed class Inner` that carries no attribute; `public sealed class Unmarked`; `[Experimental("OTHER001")] public sealed class WrongId`; `internal sealed class Hidden`.

Tests, all in `tests/Darkraise.Tests/Data/Guards/ModuleGuardTests.cs`:

- `::Scan_ReportsPublicTypesWithoutTheExperimentalMarking` (unit): given `GuardScanner.Scan(GuardFixtures.Assembly, GuardFixtures.Rules("Experimental"))`, asserts the result equals exactly `[new GuardViolation("G6", F + ".Experimental.Unmarked", "", "", ""), new GuardViolation("G6", F + ".Experimental.WrongId", "", "", "OTHER001")]`; fails today because `Scan` has no G6.
- `::AssemblyReferences_ReportsNamesOutsideTheSharedFramework` (unit): given the fixed names `System.Runtime`, `System.Collections`, `System.Linq.Expressions`, `Newtonsoft.Json` and `Microsoft.Extensions.Logging.Abstractions`, asserts the result equals exactly the two `new GuardViolation("G7", "", "", "", <name>)` for the planted names, in ordinal order; fails today because `AssemblyReferences` does not exist.
- `::Core_ReferencesOnlyTheSharedFramework` (integration): given the names of `typeof(Darkraise.DependencyInjection.ServiceContainer).Assembly.GetReferencedAssemblies()`, asserts `GuardScanner.AssemblyReferences(names)` is empty, printing the names found on failure; fails today because `AssemblyReferences` does not exist.
- `::DataModule_HasNoViolation` (integration): given `GuardScanner.Scan(typeof(Darkraise.DependencyInjection.ServiceContainer).Assembly, GuardRules.Production)`, asserts the result is empty, printing every violation on failure. It passes as soon as it compiles, because the module holds no type yet; it is the test every later data epic must keep green.
- `::EveryFixtureRoot_IsCoveredByATest` (unit): asserts the distinct first namespace segments after `F + "."` among the test assembly's types equal exactly `Allowed`, `CompilerOwn`, `Core`, `Experimental`, `Generated`, `Layers`, `Members`, `Positions`, so a fixture folder nobody scans fails here. It is a fixture-hygiene check and passes on its first run.

- [ ] **Step 2: Run test to verify it fails**

Run: the header's Task check command.
Expected: the build fails with CS0117 for `GuardScanner.AssemblyReferences`; once that compiles as an empty stub, `Scan_ReportsPublicTypesWithoutTheExperimentalMarking` and `AssemblyReferences_ReportsNamesOutsideTheSharedFramework` fail on their assertions.

- [ ] **Step 3: Implement**

1. G6 in `Scan`: for each kept type that is top-level (`DeclaringType` is null) and public (`IsPublic`), find the custom attribute whose type's full name is `System.Diagnostics.CodeAnalysis.ExperimentalAttribute`; when it is missing, or its first constructor argument is not `DRDATA001`, yield `new GuardViolation("G6", type.FullName, "", "", <the id found, or "">)`. Nested and non-public types are skipped.
2. `AssemblyReferences(IEnumerable<string>)`: the shared framework directory is `Path.GetDirectoryName(typeof(object).Assembly.Location)`; a name with no file `<name>.dll` there yields `new GuardViolation("G7", "", "", "", name)`. The result is distinct and in ordinal order of `Target`.
3. If `Core_ReferencesOnlyTheSharedFramework` fails, the failing names are the "unverified" assumption failing: stop, record them in the ledger and send the item to the ruling seat. Do not add an exception list.
4. What must not change: the results of the earlier tasks' tests. `Scan` over the `Members`, `Allowed`, `Generated`, `Layers`, `Positions` and `CompilerOwn` roots reports no `G6`, because their fixture types are internal.

- [ ] **Step 4: Run test to verify it passes**

Run: the header's Task check command.
Expected: PASS, every test of `Darkraise.Tests.Data.Guards` and of `Darkraise.Imaging.Tests.Architecture`.

- [ ] **Step 5: Commit**

```bash
csharpier format tests/Darkraise.Tests/Data/Guards
git add tests/Darkraise.Tests/Data/Guards
git commit -m "test(data): guard experimental marking and references"
```

### Task 5: Module README and CLAUDE.md entries

**Files:**
- Create: `src/Darkraise/Data/README.md`
- Modify: `CLAUDE.md` (the Core Library list under "Project Architecture", and "Namespace Conventions")
- Modify: `docs/dforge/specs/2026-11-29-data-architecture-design.md` (§3.10's first paragraph and its last paragraph)

**Interfaces:**
- Consumes: C4, C6, C7 (the README restates them)
- Produces: nothing a later task consumes

**Items:** 3, 4

**Depends on:** Task 4

**Evaluation:** files 1 - spec 1 - coupling 1 - risk 0 = 3

- [ ] **Step 1: No new test, because the README and the `CLAUDE.md` entries are prose no script reads (spec A10 is a `demo` statement), and the rules they describe are pinned by `tests/Darkraise.Tests/Data/Guards/ModuleGuardTests.cs::DataModule_HasNoViolation`**

- [ ] **Step 2: Write `src/Darkraise/Data/README.md`**

Sections, in this order, each written from the spec section named and nothing else:

1. `# Darkraise.Data` — two sentences: what the module is, and that it holds no types yet; every public type will carry `[Experimental("DRDATA001")]` (spec §3.1).
2. `## Layers` — the namespace table of spec §3.1 verbatim (namespace, what it holds, what it may reference), followed by the rules under it as a list, including the `<Provider>DbContextOptionsExtensions` exception and the sentence that a row's list includes what its listed namespaces may reference. Add the two plan decisions the table needs: a sub-namespace takes its parent's row, and `Migrations` has an empty row until its epic fixes it.
3. `## How entity types reach the module` — the bullets of spec §3.5, shortened to one line each.
4. `## Guard rules` — the table G1 to G7 of spec §3.10 with one added column, "Enforced by", naming `tests/Darkraise.Tests/Data/Guards`; then the three allow lists and where each is edited (`GuardRules.Production` in `tests/Darkraise.Tests/Data/Guards/GuardRules.cs`), and the known limit (the scanner selects by namespace and cannot see folders).
5. `## Suppressions` — a table with the header `| Member | Rule id | Justification |` and no rows, and the sentence that a row is added here and to `SuppressAllowed` in one change (R2).
6. `## Design` — the path `docs/dforge/specs/2026-11-29-data-architecture-design.md`.

- [ ] **Step 3: Edit `CLAUDE.md`**

1. In "### Core Library (`Darkraise`)", after the `- **Imaging/**` item, add one item: `- **Data/** - the data module (namespaces `Darkraise.Data.*`): it holds no types yet. Its layer table, driver contract direction and guard rules G1 to G7 are in `src/Darkraise/Data/README.md`; `tests/Darkraise.Tests/Data/Guards` enforces them from the first type added.`
2. In "## Namespace Conventions", in the list of the root's key sub-namespaces, add `Data` (planned: `.Drivers`+providers, `.Sql`, `.Metadata`, `.ChangeTracking`, `.Query`, `.Providers`+providers, `.Migrations`; none exists yet).
3. Change nothing else in `CLAUDE.md`: its CI section and its standing rule on how plans are executed are the owner's to update.

- [ ] **Step 4: Update the spec's §3.10**

Replace "A scanner reads an assembly with `System.Reflection.Metadata` (every position G5 lists) and reports violations" with "A scanner reads an assembly through reflection (every position G5 lists), extending the codec work's `IlTypeReferences` helper with a member-level walk, and reports violations", and replace the section's last paragraph ("The scanner is test code … instead of duplicating it.") with "The scanner is test code and may use reflection freely. It extends `tests/Darkraise.Tests/Imaging/Architecture/IlTypeReferences.cs`, which the codec work merged."

- [ ] **Step 5: Verify**

Run: `rg -c "^\| G[1-7]\." src/Darkraise/Data/README.md` — expected `7` (the rule table's rows). Run: `rg -n "Data/\*\*|src/Darkraise/Data/README.md" CLAUDE.md` — expected at least one line naming the README. Run: the header's Task check command — expected PASS (the build still succeeds with the new folder, which holds no `.cs` file).

- [ ] **Step 6: Commit**

```bash
git add src/Darkraise/Data/README.md CLAUDE.md
git add -f docs/dforge/specs/2026-11-29-data-architecture-design.md
git commit -m "docs(data): add the data module README"
```
