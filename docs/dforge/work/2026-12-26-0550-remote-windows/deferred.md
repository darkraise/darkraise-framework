## 1. A real serial adapter

- Kind: your check
- Judged: dforge:judge-opus
- Why: no computer of the project has a port. `SerialHardwareTests` does the whole check when `DARKRAISE_SERIAL_PORT` names one: ten minutes of a person who pulls the adapter out and puts it back, best with TX tied to RX and `DARKRAISE_SERIAL_LOOP=1`, which sends 20,000 bytes and wants them back, once with an FTDI or CP210x chip and once with a board that has USB of its own
- Affects: nothing

## 2. A type of the module for a login that keeps its password

- Kind: later
- Why: the README shows it as a sample class of 90 lines. Part 11 builds an application that uses it, and that shows whether a public type is worth its upkeep
- Affects: nothing

## 3. What only a person can look at

- Kind: your check
- Judged: dforge:judge-opus
- Why: gpg-agent's window with `enable-putty-support`; the button "no" of Pageant's question; the touch of a security key in Windows' agent; an elevated program beside a Pageant that is not, and the other way; an entry edited in the Control Panel; a store in a logon over SSH. Each has a test against a stand-in or a sentence in the README, and part 11's sample app is the easy way to look
- Affects: nothing

## 4. Core asks nobody who owns the pipe of an agent

- Kind: later
- Why: `SshAgentPipeConnector`, which an `IdentityAgent` line and the default agent use, connects at the level of identification and does not look at the owner. Windows' own agent runs as another user, so a rule needs a list of owners that are let in, for each name. The READMEs say what it means; `PageantConnector` does check
- Affects: nothing

## 5. A guard of Win32UI is red on `master`, and not by this part

- Kind: later
- Why: `InteropDeclarationTests.EachNativeEntryPointHasOneDeclaringType` names seven imports that `src/Darkraise.Win32UI/Controls/Window.Driven.cs` declares (since 8e28e1c9d, 2026-12-15) and `NativeMethods` has too: `GetCurrentThreadId`, `CallNextHookEx`, `GetAncestor`, `GetKeyboardState`, `SetKeyboardState`, `SetWindowsHookEx`, `UnhookWindowsHookEx`. This branch changes neither. The mend is to take those of `NativeMethods` there, on a branch of Win32UI. Until then `before_push.sh` and the `windows=true` dispatch show this one red
- Affects: nothing

## 6. Fourteen more tests are red in the Windows suite, and not by this part

- Kind: later
- Why: run 51922390670 (`windows=true`, on 3cd15b2f7) shows them in files that this part does not change. TIFF metadata, 4: `WicEncodeCodecTests`, `CodecArchitectureAcceptanceTests`, `MetadataPreserveTests`, `RegistryExportTests`, mended on the imaging branch by 0d4de5727. The repository's folder in a CI build, 4: `FrameCountersDocumentationAcceptanceTests` (3) and `AssetControlsReadmeTests`, mended there by bf1ff3f4d. `ClipTimeline` missing in the focus sweeps, 3: `FocusRingSweepTests` and `Ep05FocusDialogsSweepAcceptanceTests` (2), also mended there. `AvifCorpusLicenceTests`, 2: cause not known, green on this PC. `AnimCorpusIndexTests.A_root_listed_but_missing_…`, 1: believed to be the elevated user's `SeBackupPrivilege`. They should go when the imaging work is in `master` and `master` is merged here; until then each `windows=true` dispatch is red. The second one, run 51929442124 on 9660c5a1e, shows the same fourteen
- Affects: nothing

## 7. The Linux jobs of the push run on the last head

- Kind: approval
- Why: push 5's run 51936452950 on a02598756 was cancelled after 30.2 minutes in GitHub's queue. Its two Windows jobs are green; `tools`, `remote`, `test-remote`, `framework-jit`, the three `framework-aot`, `framework-agree` and `aot-app` never got a runner. All five approved pushes are used, and no line of the Approvals names a run that is started again. The same nine were green on 3cd15b2f7 (run 51922391618), since which the module's own code has changed in its documents alone, and its tests in `SecretStoreSampleTests`, `ReconnectHost` and `SshServerPeer`
- Affects: gates 5, 15 and 16, no later phase
- Closing it takes: a yes to `gh run rerun 51936452950`, which starts all jobs of that run again; then its result

## 8. `framework-aot (others)` has little room in its limits

- Kind: later
- Why: in run 51922391618 its publish step took 401 s of its 480 s, 10.7 of 8 minutes at 1.6 times, and the job comes to 14.9 of 15. It is the native build of core's other tests, not of the Remote half. By the rule of asked 32 it gets faster or is split, as part 9 split the Remote build (`FrameworkTestsPart` in `Darkraise.Core.Tests.csproj`)
- Affects: nothing
