# ApplicationSettings<T> — default beside the executable, corrupt files kept, class deprecated

**Execution strategy:** sequential — one short chain in two source files: the path resolution and carry-over, then the
corrupt-file copy, then the deprecation and documentation.

**Written 2026-10-13**, from a read of darkraise-framework at `56c53a5a` (`fix/register-rows-139-140`, clean; master
`6d3aea2a`), darkfoto at `d2d8b339` and darkraise-modder at its checked-out `master`. Designed in conversation with the
owner, who chose to fix the default and deprecate the class, to fix the corrupt-file overwrite but not the
write-on-first-load, and approved the design before this draft was written.

**Register.** `docs/superpowers/registers/2026-10-09-cross-platform.md`, row 137.

## 1. Why

`ApplicationSettings<TSettings>` (`src/Darkraise/Settings/ApplicationSettings.cs`) resolves a null `filePath` to
`$"{AppDomain.CurrentDomain.FriendlyName}.config"`, a relative path, so the file lands in whatever the current working
directory is at construction. An app launched from a terminal, a shortcut with another "Start in" folder, or a
scheduler reads and writes a different file each time, and appears to lose its settings. The settings user-folder spec
(`2026-10-12-settings-user-folder-design.md` §6) recorded this and left it out of scope.

Facts that shape the fix:

1. **No consumer on this machine.** No code in darkraise-framework (src, samples, tests), darkfoto or darkraise-modder
   constructs `ApplicationSettings<T>` or calls `AddApplicationSettings`. Its only caller is its own registration
   class, and it has no test.
2. **It is published.** `.github/workflows/publish.yml` pushes `Darkraise` to nuget.org (tags `v1.0.0`, `v1.0.1`), so
   outside consumers may exist and may hold a settings file in a working directory today. Their file must not be lost.
3. **A successor exists.** `SettingsStore` through `AddSettings` and `AddSettingsSection<T>`
   (`src/Darkraise/Settings/SettingsRegistration.cs`) defaults beside the executable, has the opt-in per-user folder
   with carry-over, and is NativeAOT safe. `ApplicationSettings<T>` is reflection-based.
4. **An existing data-loss path.** `Load` catches `JsonException` and returns defaults; the next `Save` atomically
   replaces the unparsable file, destroying the only copy of the user's settings.

Owner rulings, 2026-10-13: move the default beside the executable with a read-only carry-over of the old file; keep an
unparsable file aside before it can be overwritten; mark the class and its registration `[Obsolete]` in favour of
`SettingsStore`; leave the constructor's write-on-first-load unchanged; add no per-user option (`SettingsStore` has
it).

## 2. Path resolution

The constructor resolves two paths once:

- **Explicit `filePath`** (non-null): used exactly as today, with no carry-over. A relative explicit path still
  resolves against the working directory, as it does now, so no caller who chose a path has a file moved.
- **Null `filePath`**: the file is `Path.Combine(baseDirectory, $"{FriendlyName}.config")`, where `baseDirectory` is
  `AppContext.BaseDirectory`. The **old path** is `Path.Combine(workingDirectory, $"{FriendlyName}.config")`, where
  `workingDirectory` is `Directory.GetCurrentDirectory()` at construction.

The old path is considered only when it is a different file: the two paths are compared after `Path.GetFullPath`, with
`StringComparison.OrdinalIgnoreCase` on Windows (`OperatingSystem.IsWindows()`) and `StringComparison.Ordinal`
elsewhere. When they are the same file (an app launched from its own folder, the common Explorer case), behaviour is
identical to today apart from the absolute path.

## 3. Carry-over of the old file

`Load` reads, in order:

1. the resolved file, when it exists;
2. otherwise, on the null-`filePath` route, the old file when it exists and is a different file (§2);
3. otherwise nothing: defaults.

When the resolved file did not exist (cases 2 and 3), the constructor writes the starting settings — carried or
default — to the resolved file, as today's first load writes defaults. The carry-over is therefore one-time: the next
construction finds the resolved file and step 1 wins.

The old file is never written, moved, renamed or deleted, whether it parses or not. When it fails to parse, the
starting settings are defaults and the old file is left as it is (no copy is made beside it: §4 applies only to the
resolved file).

The write in the constructor keeps today's failure behaviour: an `IOException` or `UnauthorizedAccessException` from it
propagates out of the constructor (owner ruling: the write-on-first-load is unchanged). A caller who needs the old
location passes `filePath: $"{AppDomain.CurrentDomain.FriendlyName}.config"`; the CHANGELOG says so.

## 4. Unparsable resolved file

When the resolved file exists and `JsonSerializer.Deserialize` throws `JsonException`, `Load` copies it with
`File.Copy(path, $"{path}.corrupt-{utcNow:yyyyMMdd-HHmmss}", overwrite: false)` before returning defaults. The copy
holds the original bytes, so a later `Save` or `SaveAsync` replacing the resolved file loses nothing.

An `IOException` or `UnauthorizedAccessException` from the copy is swallowed. The copy fails only when the folder is not
writable, the disk is full, or a copy of the same second already exists; in the first two cases a later `Save` fails
for the same reason and the original survives, and in the third an identical-age copy already exists. The class has no
logger, so the swallow is silent; this is stated in the `<remarks>` of the class.

Today's behaviour of returning defaults on `JsonException` is otherwise unchanged; other exceptions from reading keep
propagating as they do now.

## 5. Deprecation

`[Obsolete]` goes on `ApplicationSettings<TSettings>` and on the four `AddApplicationSettings` overloads in
`ApplicationSettingsRegistration`, with this message (one constant, shared):

> ApplicationSettings<T> is superseded by SettingsStore: register AddSettings() and AddSettingsSection<T>(), which
> default beside the executable, support a per-user folder and are NativeAOT safe. The file format differs (one
> sectioned settings.json), so moving an existing file is a manual step.

`IApplicationSettings` and `IApplicationSettings<T>` stay: `SettingsStore` implements them and Win32UI and WpfEx
consume them. Obsolete members referencing each other raise no CS0618 inside the class and registration, and no
other code in `src` or `samples` uses either (§1 fact 1); the build with `TreatWarningsAsErrors` proves it.
The new test file disables CS0618 for its whole body with a `#pragma` and a one-line reason.

The XML `<param>` docs that say "Defaults to {AppName}.config" become "Defaults to `{AppName}.config` beside the
executable (`AppContext.BaseDirectory`)".

## 6. Test seams

An internal constructor `ApplicationSettings(string? filePath, string baseDirectory, string workingDirectory)` holds
the logic; the public `ApplicationSettings(string? filePath = null)` calls it with `AppContext.BaseDirectory` and
`Directory.GetCurrentDirectory()`. Tests never change the process working directory (global state under parallel
xUnit), and never write under the real base directory: each test uses its own temporary folders, deleted in
`Dispose`. `Darkraise.Tests` already sees core's internals. The timestamp is not injected; tests find the corrupt copy
by the `{name}.corrupt-*` pattern.

## 7. Out of scope

- A per-user folder option on `ApplicationSettings<T>` (`SettingsStore.UserFolderName` covers it).
- Stopping the constructor's write-on-first-load, and its exception on an unwritable folder (owner ruling).
- Automatic migration of an `ApplicationSettings<T>` file into a `SettingsStore` `settings.json`.
- Removing the class; that waits for the next major version.
- Sharing a resolver with `SettingsStore`: its carry-over runs base directory to per-user folder, this one working
  directory to base directory, and generalising it would change a class that just shipped for a deprecated one.

## 8. Acceptance

1. With no `filePath` and neither file present, the file is created at `<base>/<name>.config` and nothing is written
   in the working directory.
2. With only the old file present (working directory differs from base), the settings load its values, the resolved
   file is created holding them, and the old file is byte-identical afterward, including after a `Save`.
3. With both files present, the resolved file's values win and the old file is byte-identical afterward.
4. With the working directory equal to the base directory, the file loads normally and no carry-over path is taken;
   a Windows-only case (skipped elsewhere) shows the same when the two paths differ only in letter case.
5. With an explicit `filePath`, a file at the old path is ignored and never touched.
6. With an unparsable resolved file, settings are defaults, a `<name>.config.corrupt-*` copy holds the original bytes,
   and it still holds them after a `Save` replaced the resolved file.
7. With an unparsable old file and no resolved file, settings are defaults, the resolved file is created with
   defaults, the old file is byte-identical, and no `.corrupt-*` copy exists beside it.
8. `ApplicationSettings<T>` and the four `AddApplicationSettings` overloads carry the §5 `[Obsolete]` message (one
   reflection test).
9. CHANGELOG has a "Changed" entry for the default location (with the explicit-path escape hatch) and a "Deprecated"
   entry (with the format note); the CLAUDE.md "Application Settings" example uses `AddSettings` and
   `AddSettingsSection<T>`.
10. `tools/build.sh` reports 0 errors and 0 warnings, `tools/test.sh --project core` passes, and `tools/warnings.sh
    core` adds no warning.
11. Register row 137 is closed against this spec.
