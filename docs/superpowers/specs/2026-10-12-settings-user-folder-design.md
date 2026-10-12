# SettingsStore — an opt-in per-user settings folder

**Execution strategy:** sequential — one short chain: the core option, its path resolution and carry-over first, then
the Win32UI configuration pass-through that consumes it, then the documentation.

**Written 2026-10-12**, from a read of darkraise-framework at `91550f85` (`master`, clean) and darkraise-modder at
`master`. Designed in conversation with the owner, who ruled that the per-user folder is opt-in with the default left
beside the executable, chose a folder-name option with carry-over of the old file, and approved the design before this
draft was written.

**Register.** `docs/superpowers/registers/2026-10-09-cross-platform.md`, rows 8 and 103.

## 1. Why, and what changed from the register

`SettingsStore` resolves a null `SettingsOptions.FilePath` to `AppContext.BaseDirectory/settings.json`
(`src/Darkraise/Settings/SettingsStore.cs`, `EnsureLoaded`). An app installed under `Program Files` cannot write
there, so its saves fail; `SaveCore` logs the failure and returns, and every setting is lost silently.

Row 103 asked to move the default to a per-user folder and migrate the old file. Two facts changed that:

1. **The modder does not use the default.** Spec 6 §1 ruling 2 says the modder "sets no `SettingsFilePath` and relies
   on the default". It sets `FilePath = Path.Combine(AppContext.BaseDirectory, "settings.json")` itself in
   `App.ConfigureServices` (`darkraise-modder/src/DarkraiseModder/App.cs`), and `AppSettings` documents the file as
   the portable `settings.json` beside the exe. darkfoto does not use `SettingsStore`. The default is used only by the
   Win32UI Demo and the Draml Demo (`PersistTheme`, `PersistZoom`) and by outside consumers of the unreleased 2.0.0.
2. **Owner ruling 2026-10-12:** the per-user folder is **opt-in**; the default stays
   `AppContext.BaseDirectory/settings.json`. An app that opts in carries its old file over.

No app changes behaviour unless it opts in, so the modder needs no change and no modder-repo session follows.

## 2. API

`SettingsOptions` gains one property:

```csharp
/// Opts the store in to a per-user settings file and names its folder: ApplicationData/<UserFolderName>/settings.json.
/// Null (the default) keeps the file beside the executable. FilePath, when set, wins over this.
public string? UserFolderName { get; set; }
```

The setter validates a non-null value and throws `ArgumentException` (parameter name `value`) when the name is empty or
whitespace, is `.` or `..`, contains `/` or `\` (on every OS), or contains any character of
`Path.GetInvalidFileNameChars()`. A valid name is therefore always one path segment directly under `ApplicationData`.
Setting null is always allowed.

`Darkraise.Win32UI.Application.ApplicationConfiguration` gains `public string? SettingsUserFolderName { get; set; }`.
`SettingsBootstrap.EnsureStore` copies it to `SettingsOptions.UserFolderName` when it is not null, in both branches
(a store it registers, and a store the app registered), exactly as it copies `SettingsFilePath` today.

## 3. Path resolution

`EnsureLoaded` resolves the file once, in this order:

1. `FilePath`, when set. No carry-over.
2. `UserFolderName`, when set: `Path.Combine(<user data root>, UserFolderName, "settings.json")`, where the user data
   root is `Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData)` (`%APPDATA%` on Windows,
   `$XDG_CONFIG_HOME` or `~/.config` on Linux and macOS, the folder `ApplicationPaths.ExportPresetPath` already uses).
   If that root is an empty string (no home directory, as in some containers), the store logs a warning naming the
   fallback and resolves as in step 3, without carry-over (§4 applies to step 2 only).
3. `Path.Combine(<base directory>, "settings.json")`, where the base directory is `AppContext.BaseDirectory`.
   Unchanged from today.

`ResolvedPath` reports the resolved file, which is the file every save writes.

## 4. Carry-over of the old file

Carry-over runs only when step 2 resolved the file. On the first load, when the per-user file does not exist and
`<base directory>/settings.json` does:

- the store reads the old file as its starting document, through the same parse and the same catch as a normal load
  (an unreadable old file gives defaults and the existing "unreadable" warning, naming the old path);
- it logs one information line naming both files;
- it writes nothing at load. `ResolvedPath` is the per-user file, so the first `Save` creates it there (`SaveCore`
  already creates the directory), and every later load reads it;
- it never modifies, moves or deletes the old file: an installed app cannot write beside its executable, and leaving
  it keeps a portable install's copy intact.

When the per-user file exists, it is read and the old file is ignored. `Contains` reports the sections of whichever
document was loaded.

## 5. Test seams

Two internal properties on `SettingsStore`, in the style of `SaveRefusedForTest`, set before the first load:
`UserDataRootForTest` (replaces the `ApplicationData` lookup; an empty string exercises the fallback) and
`BaseDirectoryForTest` (replaces `AppContext.BaseDirectory` for step 3 and for carry-over). No test writes under the
real `ApplicationData` or the test binary folder. `Darkraise.Tests` and `Darkraise.Win32UI.Tests` already see core's
internals.

## 6. Out of scope

- Changing the default location (ruled out, §1).
- The modder: it pins its own path and is unaffected.
- `ApplicationSettings<T>` defaults to `{AppDomain.CurrentDomain.FriendlyName}.config` relative to the current working
  directory, which is worse than the base directory. Recorded as a new register row, not fixed here.
- A per-user root other than `ApplicationData` (for example `~/Library/Application Support` on macOS): the store
  follows the folder the engine's export presets already use.

## 7. Acceptance

1. `SettingsOptions.UserFolderName` exists with the validation of §2; a test covers each rejected form and null.
2. Resolution follows §3: a test per step, including `FilePath` winning over `UserFolderName`, and the empty-root
   fallback logging a warning and using the base directory.
3. Carry-over follows §4: with only the old file present, a section's values load from it, `ResolvedPath` is the
   per-user file, a `Save` creates the per-user file holding those values, and the old file is byte-identical
   afterward; with both present, the per-user file's values win; with `FilePath` set, no carry-over happens.
4. `ApplicationConfiguration.SettingsUserFolderName` reaches `SettingsOptions.UserFolderName` through both branches of
   `SettingsBootstrap.EnsureStore` (a Win32UI test).
5. The default is unchanged: a store with neither option set resolves to `<base directory>/settings.json` (the
   step 3 test of item 2), and the existing `SettingsStoreTests` cases pass unmodified.
6. Doc comments on `SettingsOptions.FilePath`, `UserFolderName` and `ApplicationConfiguration.SettingsFilePath` /
   `SettingsUserFolderName` state the order of §3; CHANGELOG has an "Added" entry.
7. `tools/test.sh --project core` and `tools/test.sh --project win32ui` (filtered to `Settings`) pass, and
   `tools/warnings.sh core` and `win32ui` add no warning.
8. Register rows 8 and 103 are closed against this spec, and the `ApplicationSettings<T>` row of §6 is added.
