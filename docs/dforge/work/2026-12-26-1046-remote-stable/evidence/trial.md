# The draft, tried whole on today's branch

`trial/remote-stable` at 23b53fd9a: 2bb72eac8 cherry-picked onto ca942ada7, on 2026-12-26, on this PC. Never pushed; the owner's to delete.

- **Conflicts:** five files and not three, because part 10 had come in: the README (*Where each kind of test goes*: both sides kept) and `test_workflows.py` (`remote-windows` beside `remote-sample`) too. Solved by `ci.md` section 1; the commands, the job and the project went into the three guides.
- **Compile errors:** none. The sample, the benchmarks, the xUnit suites and the module's tests build. **Analyzer findings:** none.
- **Red tests of the module (`tools/remote-check.sh`):** none. 5,940 passed and 124 skipped, the Windows half 381 and 41; the sample has no test in it before phase 12. 74 s with everything compiled anew.
- **`before_push.sh`:** all is well, 9 minutes. `Darkraise.Tests` 36,789, the acceptance tests 101, the core tests 5,958, the lists of rows 167 and 35, none failed.

| Red | Cause | Phase |
|---|---|---|
| `test_workflows.RemoteSampleJobTests.test_it_runs_where_the_remote_job_runs` | C-1: the job would run in no push run | 2 |
| `test_workflows.RemoteSampleJobTests.test_its_steps_and_their_bounds` | C-4: the image's .NET is moved today and not deleted | 2 |

The other red tool tests are red here without the draft: `tool-tests-windows-baseline.txt` names them, but for `test_workflows.CapturesJobTests`, which needs the Python package `yaml`. No Linux is at hand on this PC (no WSL system, Docker is off), so `SampleRunTests` is seen by the push run alone.

**Not tried:** the native publish of the sample, and a real server: push 1.

The ten slowest tests of the module, of `artifacts/remote-check/tests.journal`: SftpServerProcessTests.Every_step_holds_with_an_installed_server 10.1 s, SftpServerProcessWithoutExtensionsTests.Every_step_holds_with_an_installed_server_without_extensions 10.0, OpenSshClientTests.It_exchanges_keys_with_every_method 8.2, OpenSshClientTests.It_talks_under_every_mac 5.0,
RemoteReadmeTests.A_login_with_whatever_the_server_takes 4.9, Ed25519OpenSshTests.The_kernel_verifies_a_signature_of_ssh_keygen_and_refuses_it_altered 4.9, SftpDownloadResumeTests.A_download_goes_on_behind_what_an_earlier_one_has_left 4.6, SftpDownloadTests.A_download_has_every_byte_and_leaves_nothing_beside_it 4.5,
SecretStoreSampleTests.A_passphrase_is_asked_for_only_when_the_stored_one_does_not_open_the_key 4.1, SftpTreeDownloadTests.A_link_back_is_no_way_round_on_any_kind_of_server 4.0.
