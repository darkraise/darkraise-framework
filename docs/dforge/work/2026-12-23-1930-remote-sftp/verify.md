# Verification: Remote part 5: SFTP

**Plan:** docs/dforge/work/2026-12-23-1930-remote-sftp/plan.md · **Branch:** feat/remote-sftp · **Head:** 60a3483ec, not pushed; the commit after it adds this file and a paragraph of the plan's log · **Date:** 2026-12-24

The asked item is built and proved on this Windows PC, under the JIT, and natively as it stood before the last three commits. Nothing of it has run on Linux or
macOS yet, and none of the three CI servers has met it. The branch does not pass the merge gates yet: the push run has not run, gate 4 waits for fuzz campaigns,
gates 6 and 13 for their dispatches, and gate 14 is red for a reason on `master` that this branch does not touch.

## Choices made for the owner

- The owner did not read this plan or its contract before they were built (the plan's `Approved` line says on what instruction it went ahead).
- **Open for the owner:** a transfer replaces a file that is there, also when it is the newer one, unless it is told not to (`Overwrite = false`). That holds
  for one file and for a tree, both ways.
- **Open for the owner** (plan, D3): an upload puts a new file in the place of the old one, so the uploading user becomes its owner. `InPlace` writes the old
  file itself, and then an upload that fails leaves it cut short.
- **Open for the owner** (plan, D2): the abstraction over the remote file system is `SftpClient` itself, without an interface.
- **Open for the owner** (plan, D5): a tree download on Windows leaves out what Windows cannot name (`a:b`, `CON`, `x.`) and reports it. It renames nothing.
- `aot-framework` of the push run is three jobs now: `framework-jit` (12 minutes), `framework-aot` (20) and `framework-agree` (5). The job `remote` gets 20.

## Asked items

| # | Asked | Result | Evidence or what is missing |
|---|---|---|---|
| 8 | SFTP (R14) | done and checked on win-x64 | A1 to A6; the three servers and linux-x64 wait for the push run |
| 18 | High performance (R7(a)), its share | memory holds; time not measured | A5; the four rows that measure it come with part 11 |

| Acceptance | Result | Evidence |
|---|---|---|
| A1 every rule has a test | not shown rule by rule | nobody has gone through the 39 rules and named the test of each. Release under the JIT at the head, the tests of the module: 4,190, of which 4,130 passed, 60 skipped (31 want a server, 27 want Unix, 1 is about ssh-agent, 1 is the client audit's) and 0 failed. Natively, the default build and `x86-64-v3`, they ran before the last three commits: 4,188, 4,129, 59 and 0. Those runs are of the module and its tests alone: the whole of `darkraise-core-tests` does not publish within ten minutes here |
| A2 one behaviour with OpenSSH's server | holds on this PC | `SftpServerProcessTests` ran the steps over the `sftp-server` of Git for Windows, as it is and without its extensions, and `SftpHabitsTests` over the scripted one. That server keeps no links and no permissions on Windows |
| A3 a transfer that breaks | holds against the scripted server | `SftpUploadCutTests`, `SftpTreeUploadProblemTests.The_connection_may_end_at_any_request_and_no_old_file_is_lost`, `SftpClientRenameTests`, `SftpDownloadResumeTests` |
| A4 the behaviour tests against three servers | **open** | 54 rows; they have met no server, and the changed image of the Dropbear server was never built |
| A5 memory | holds | `SftpAllocationTests.Moving_256_MiB_allocates_less_than_16` |
| A6 the fuzz target, guards, gates 7 and 19 | holds; the campaign has not run | `remote-sftp-replies`, 96 seeds; the dearest input took 1,436,792 bytes of heap, 68,168 of buffers and 33,986 at once, and the budgets are 2,097,152, 340,000 and 34,000 |

At the head 133 tests of `Darkraise.Tests` ran, those of the module's guards, documents and fuzz targets and the guards of core, and none failed. Of
`Darkraise.Acceptance.Tests` 577 ran by a filter: 566 passed, 9 were skipped, and two of the data module's failed, because they start `python3`, which this PC does
not have. Before the last three commits all 36,867 xUnit tests that the change can reach had passed, and 452 of 455 acceptance tests, with three skipped.

## Gates

Script gates were run on this PC at 60a3483ec with `GATES_BASE=origin/master` (`94977d8fe`, which is also `master`).

| Gate | Command | Result | Time |
|---|---|---|---|
| 1 Branch contains master | `git merge-base --is-ancestor master HEAD` | pass | 0.1 s |
| 2 No new project | `git ls-files 'src/*.csproj' \| LC_ALL=C sort \| diff --strip-trailing-cr - tools/gates/src-projects.txt` | pass | 0.1 s |
| 3 Conformance pending | `python tools/gates/conformance_pending.py` | pass, no format touched | 0.2 s |
| 4 Fuzz floor | `nightly.yml` | **open**: no campaign has run for `remote-sftp-replies`, nor for the nine older targets, which `RemoteLimits.cs` voids in any case. They run once, on the programme's last branch | - |
| 5 Push run green | `tools/ci-wait.sh --event push` | **open: the push run has not run yet** | - |
| 6 Full corpus | `nightly.yml` | **open**: it applies because of the fuzz stores and the workflow; not dispatched | - |
| 7 Untrusted input | five readers | pass; paths under `src/Darkraise/Remote/Sftp`. Sizes before the allocation: `Protocol/SftpSessionReceiver.cs:93-108` before the rent at `:194`, `:174` for the bytes of a file, `Protocol/SftpAnswers.cs:329` for each count, `:102,161` for handles and names, `:248,258` for the lengths that a server names itself; `SftpClient.Browsing.cs:703` for a listing; `Transfers/SftpTreeDownload.cs:212-219` and `Transfers/SftpTreeWalk.cs:273` for a tree. Requests and bytes under way: `Protocol/SftpSession.Requests.cs:346`, `Protocol/SftpWindow.cs:30,141`. Tokens: `SftpClient.Browsing.cs:690,712`, `SftpFileStream.cs:422,769,803`, `Transfers/SftpReadPipeline.cs:63`, `Transfers/SftpWritePipeline.cs:68`, `Transfers/SftpTreeWalk.cs:192,229`. Deadlines: none of its own by decision (rule 7); a dead connection ends by its keep-alive (`../Ssh/Transport/SshTransport.cs:950-956`) | - |
| 8 Documentation | a reader | pass: CS1591 is an error in the folder; the README's section *SFTP* with three samples that equal their test bodies | - |
| 11 Start gate | `python tools/gates/start_gate.py` | pass, no spec to judge | 3.7 s |
| 12 Ratchet held | `python tools/gates/ratchet_held.py` | pass | 0.4 s |
| 13 Scene budgets | dispatch `scenes=true` | **open**: not dispatched | - |
| 14 Last sweep green | `python tools/gates/sweep_green.py` | **fail** (at base: yes): nightly 51291086800 of `master` failed; its osx-arm64 leg of `aot` was cancelled | 2.3 s |
| 15 Core suite | the push run | **open: the push run has not run yet** | - |
| 16 Tool tests | the push run | **open: the push run has not run yet** | - |
| 19 Remote review | five readers | pass. No kernel is touched, no secret is compared, and no path completes a key exchange. The one comparison of bytes is of a file's content (`Transfers/SftpTransferContext.cs:88`). Buffers are cleared as they go back: `Protocol/SftpReply.cs:49`, `Protocol/SftpMessage.cs:165,205`, `Protocol/SftpSessionSender.cs:256`, `Transfers/SftpTransferContext.cs:102`. Text of the server is escaped in the module's messages and in the log: `Protocol/SftpAnswers.cs:240,242`, `Protocol/SftpSessionReceiver.cs:272`, `SftpClient.cs:326`, `Protocol/SftpLog.cs:165,169`, `Protocol/SftpRefusedNames.cs:37-38`. A failure of the local disk is handed on as it is, and the documentation says that its message can hold names of the server | - |

Of gate 16, on this PC and with the workflow as it is at the head: `test_remote_test_servers_qa_acceptance`, `test_push_run_split`, `test_webview_ci`,
`test_testing_framework_qa_acceptance` and the classes `RemoteServersTests` and `FrameworkAgreeTests` of `test_workflows` pass. Of its class `WorkflowTests` four
checks in two tests fail, as they do at the base. `FrameworkTestsStepsTests`, which holds the new bound of the JIT run, was left out, because it starts a real `dotnet`.

## Review

Before the wiring two readers made 14 findings and a third six more, all of them real and carried out; the plan's log has them.

Two more read the part as it was wired in: ten findings, one Medium and nine Low, all real and carried out.

- W1, Medium: when a replacement in steps stopped half way in the upload of a tree, only the result named the files that it had left, and a call that threw
  afterwards lost it. The log names them now. The test was seen to fail without the change.
- W2 to W8, Low: the documentation did not say, or said wrongly, that a problem `Failed` can leave the new content in place (W2); that the message of a local
  failure can hold names of the server as they are (W3); where an upload goes on after it was cut off, and that one with 4 MiB or less starts again (W4); which names
  no listing has, and the fixed bounds of SFTP (W5); that a server that sends no permissions has a link replaced and not followed (W6, with a test); that progress
  also comes at the end of each file (W7); and that a stream writes behind its caller (W8).
- CI-1, Low: a JIT host that hangs took its job with it, and with that the journal that names the test. The step ends after 6 minutes.
- CI-2, Low: no row had a real server copy a file. One for each server does, and the floor of the Remote suites is 94.

**Not shown:**

- Linux, macOS and arm64: nothing of this part has run there, and the 27 tests that want Unix have never run.
- OpenSSH 10.6, OpenSSH 8.9 and Dropbear: the rows were compared with the sources of `sftp-server`, except the new one for the copy.
- `darkraise-core-tests` as a whole as a native binary, with these tests in it, and the module natively with the last three commits.
- The three framework jobs, and whether they stay within their bounds.
- A server that gives neither types nor times, resolves no links and answers every READLINK with the general failure can lead a tree with `FollowLinks` down to
  `MaxDirectoryDepth`.

## Not in scope, noticed

- `master`'s nightly is red (gate 14). No branch passes the merge gates until a nightly succeeds, on `master` or dispatched on the branch at its head.
