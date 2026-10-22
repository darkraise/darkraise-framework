# Fable review of cross-platform spec 2 (first draft, c4cec610)

**Date:** 2026-10-10. **Seat:** dr-superpowers:judge-fable, read-only, against the code at `c4cec610`, the build
output of `src/Darkraise` at `AnalysisLevel=latest-recommended`, and the darkfoto and modder repositories.
Every finding below was folded into the spec (§9 of
`docs/superpowers/specs/2026-10-10-cross-platform-2-core-warnings-design.md`).

**Verdict.** The spec is sound in structure and its counts are accurate (680 distinct warnings, 41 rules, 19 CA2016,
6 CA1001, 60 culture sites, 274 Epub nullable all reconcile with the build output; every rule in the output has a
path under §3.2, §3.3 or §4). Two things need correcting before a plan is written: §3.3 suppresses a `private` method
as if it were public, and §4.3's wording sends the implementer to look only in catch blocks while the one real
strand-in-Processing risk is on JobWorker's normal path. The lane split can stand; one cross-lane edge (Text/Ini to
Git) should be named.

## Major

1. **§3.3 CA1068 on `PkgBuilder.BuildDirectoryAsync`: it is `private static`, not public**
   (`Games/SpaceRanger/Res/Formats/Pkg/PkgBuilder.cs:69`). The justification "reordering breaks callers" is false.
   Move it to §4.1 alongside `InvokeTyped`, which is also `private static` (`JobExecutor.cs:188`), not internal.
2. **§4.3 misses the one CA2016 site where forwarding strands a job, and it is not in a catch block.**
   `Jobs/Server/JobWorker.cs:76-89`: `FetchNextJobAsync` claims the job (Processing), `AddHistoryEntryAsync` at :79,
   then `ExecuteAsync(job, cancellationToken)` at :89. A shutdown between :76 and :89 today reaches `ExecuteAsync`
   with the cancelled token, which re-enqueues at `JobExecutor.cs:143`. If :79 forwards an already-cancelled token,
   the write throws, :89 is never reached, and the job sits in Processing until the abandoned-job sweep. The
   ScheduledJobPoller sites (:60, :64, :80, :89, :92) are normal-path and safe to forward. Name `JobWorker.cs:79` as
   `CancellationToken.None` and list the remaining sites as "forward".

## Minor

3. **§2 "about 470 are code-analysis rules" is wrong:** 328 CA, 318 nullable (one line emitted twice, hence 681 raw),
   31 doc-comment (24 CS1573, 6 CS1574, 1 CS0419), CS0414, CS0219, SYSLIB0060.
4. **§5 lane counts do not subtract the three CA1822 sites `api_surface = private, internal` removes:**
   `HtmlNodeCollection.SelectNodes` (public), `IniFileSerializer.Serialize<T>` (public), `DarkraiseScreen.Dialog`
   (protected). After §3.2: A 290, B 141, C 110, D 97. The other ten CA1822 sites are all private.
5. **Cross-lane dependency C to D via Git.** `Git/GitConfigFile.cs` (lane D) reads `IniFile.Sections[...]`,
   `IniPropertyCollection.this[string]` and `IniSection.Properties`, which lane C annotates `T?`. GitConfigFile already
   treats them as nullable, so new warnings are unlikely, but neither lane can observe it. Other edges checked and
   safe: Net/ProxyProviders to Text.Html, Text/Utils and TextServiceFactory to Text.Structured, Epub to Html (no use),
   Extensions/Helpers CA1859 sites are non-public. Have the final task re-run the count on the merged tree.
6. **§4.2 log timestamps:** `Logging/SimpleTextFormatter.cs:46` (`Timestamp.ToString(TimestampFormat)`) and the SMTP
   `Date:` header (`DefaultSmtpClient.cs:434`) should be machine-facing, invariant.
7. **§6.5 "the 11 existing ones"** are all `[UnconditionalSuppressMessage]` trimming attributes
   (`IniFileSerializer.cs:52`, `ApplicationSettings.cs` x8, `SettingsStore.cs` x2); there are zero `[SuppressMessage]`
   and zero `#pragma warning disable`. Final count 11 + 2 crypto + 3 CA1001 = 16 once finding 1 drops CA1068.
8. **Consumer strictness:** `Darkraise.Imaging.Editor.Testing` and `.Editor.Tests` are strict and reach core
   transitively but use no core namespace; `Darkraise.Imaging.Editor` uses only `Darkraise.Mvvm`. The modder's
   `DarkraiseModder.csproj` references core directly and is not strict. darkfoto is strict and uses only `Mvvm`,
   `DependencyInjection`, `Dialogs`.

## Nit

9. **§4.6 "one per DOM node":** `HtmlNode` owns an `HtmlChildNodeList` and `HtmlElement` an `HtmlAttributeCollection`,
   so an element carries two locks. The swap is safe: no upgradeable locks, no recursion, every enumerator snapshots
   under the lock, no awaits or yields under a lock.
10. **§4.4 verified:** the obsolete constructor plus `GetBytes(32)` equals `Pbkdf2(password, salt, 100_000, SHA256,
    32)`. `EpubParseException` (`EpubException.cs:14`) prefixes "EPUB parsing error: ", so the message changes too.
11. **Lane D should name the Text-root files it owns** (`TextEncryptor.cs`, `TextServiceFactory.cs`, `Text/Utils/**`).
12. **§4.5 wording:** "no runtime null check is added" and "the code reading it handles null" read as contradictory;
    say "no new argument validation or throw; `?.`, `??` and `is null` branches handle the new `T?`".
