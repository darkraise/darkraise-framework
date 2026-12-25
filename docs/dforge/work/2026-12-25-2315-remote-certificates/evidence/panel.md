# The panel's findings on plan.md, 2026-12-25 (one reviewer: requirements, design, feasibility, verification, risk)

Line numbers are those of the plan as the reviewer read it. The reviewer found no phase that cannot compile on what the earlier ones leave (names searched, nothing compiled), no broken row of the
layer table, and the phases' rows in agreement with `flows.md`.

- F1 [High] [feasibility] Phases 21 to 24 and the pushes: the server tests cannot run in the phase that writes them, and no phase is left to get them green. Phase 22 ends without a push of its 11 new rows. Phase 23's
  8 rows first run in the push that phase 24, the documents, reads; it also takes the floor from that run. A red first run leaves one more push before Verify; the native file list of the server tests cannot be built
  locally. — evidence: plan.md:193, 197, 210, 64, 68; `CLAUDE.md` "CI only, never on the dev host"; `RemoteServerTestsOnly` named only in `Darkraise.Core.Tests.csproj`, `CoreTestsPartsTests.cs`, `test_workflows.py`, `portable-tests.yml`
- F2 [Medium] [feasibility] Phase 21's trial (plan.md:192) tries three things, but phase 23 also rests on `ssh-agent` loading the software authenticator, a key added with `ssh-add -h`, and an `sshd` whose host key is a
  security key; phase 22 needs `puttygen` storing a certificate (P4). — evidence: plan.md:192; `ssh-agent` 10.6p2 prints `[-P allowed_providers]`, default `/usr/lib*/*,/usr/local/lib*/*`; the image installs under `--prefix=/opt/openssh`
- F3 [Medium] [feasibility] Phases 14 to 20: seven phases between the pushes of 13 and 21, so no run holds the guards, the native compile, Linux or the Linux-only agent test there; phase 21's run is the image trial too, and
  one read has to sort eight phases of never-compiled code from the trial's result. — evidence: plan.md:62-63, 161; `SshAgentOpenSshTests.cs:26-27`
- F4 [Medium] [verification] D3 (plan.md:53-54) and A1: "breaks the clause once, sees the test fail" cannot be done for any `server` level (26 rows, 17 new) or for the Linux-only `tool 14` of A3, and nothing stands in for it. A
  refusal test at a server that passes for the wrong reason (U8, K7, K8, H5, H7, H8) is never seen to fail. — evidence: plan.md:193, 221
- F5 [Medium] [design] contract rule 41 as amended, U7, C2: the mend covers only the key-file method on a host without a `CertificateFile` line. Both agent methods keep the list read once at resolve, and so does a host with
  such a line. After a renewal the reconnect offers the stale certificate from the agent, then asks for the passphrase when the key file finds the new one; with `CertificateFile` a renewal is never found and an old encrypted PEM
  file still asks early. — evidence: contract.md:234-235; the draft's `SshHostResolverLogin.cs` `AddAgent(methods, agent, files, …)`; `SshAuthenticatorKeyFiles.cs` "if (certificates is not null) return (…)"; `SshReconnectingConnection.cs:190`; plan.md:23
- F6 [Medium] [feasibility] Phases 2, 9, 14, 15: "about 75 KB" is the changes of the whole files alone (2: 75 plus parts of 31; 14: 74 + 9; 15: 67 + 35; 9: 59 + 39), without the rules, the area's note (4 to 6 KB) and `flows.md`
  (10.8 KB). — evidence: `draft-phases.md`
- F7 [Medium] [verification] A7 and `draft_left.py` exempt 82 of the draft's 169 files outside the fuzz stores, among them all 59 test files of the module. A test file left out or cut down passes. — evidence: `draft-files.md`,
  its folder lines for the module's tests, `tools/remote/`, `tools/tests/`
- F8 [Medium] [verification] Phase 24's check leaves out `tools/remote-check.sh` and one of the two tool tests that pin the floor, and stands after the push. Phases 10, 11 and 21 also change that test or what it reads and run
  only `test_remote_offers_record.py`. — evidence: plan.md:213; `minimum-expected-tests 127` in `test_workflows.py` and `test_remote_test_servers_qa_acceptance.py`
- F9 [Low] [requirements] "Left from before" (plan.md:26-27) misses part 6's Low 8 (`SshAgentForwarderChannel.cs`, phase 14) and Low 10 (`OpenSshClientTests.cs`, phases 12, 13); Lows 4 and 11 lie in files the draft does not change;
  the two IPv6 forms of `2026-12-23-0110-remote-ssh/verify.md` are not named. — evidence: `2026-12-23-1930-remote-forwarding/verify.md:100,103`
- F10 [Low] [requirements] Items under "To mend" of the readers' notes stand in no phase and not in `deferred.md`: `SshPrivateKey.cs:403-404` (a stored certificate read and verified twice), `SshCertificate.cs:313` (a NUL in an option's
  name), the IPv6 forms, `WaitForWarningsAsync`. — evidence: `draft-keys.md`, `draft-host.md`; plan.md:38 "all sources but one"
- F11 [Low] [design] contract.md:9-10: rule 32 is named as amended, but its text is unchanged and carries no mark; U5's "once when the method has the same one" stands in no rule.
- F12 [Low] [verification] Phases 19 and 20: moving `CASignatureAlgorithms` and `CertificateFile` in `ConfigurationKeywords` turns `ReadmeOptionsTests.Each_list_has_the_options_of_its_group` red until the README's lists follow, and
  no such phase names the README.
- F13 [Low] [verification] Gate 7 is judged at Verify, but its Green text needs gate 4, which the plan puts off; the 20-minute campaigns meet neither. — evidence: `gates.md` gate 7; `fuzz_floor.py` `FLOOR = 3600`
- F14 [Low] [feasibility] The plan rests on things `tools/remote-check.sh` is not promised to have: a trait it leaves out (phase 5), a journal that shows skips (A5), core's warnings as errors. — evidence: the CI-time plan's D7;
  `src/Darkraise/Darkraise.csproj`

Not checked by the reviewer: `api-changes.md` beyond part 8's section; whether the rules match OpenSSH's and PuTTY's behaviour; rule 37 with two different agents; `puttygen` 0.78, `sk-dummy.so` in 8.9 and an `sshd` of the user's; how the
CI jobs grow; whether the draft's tests prove their rows and every clause of a rule has one; the draft's sources for secrets and constant time; the guards.

## The judge's rulings, round 1

All 14 confirmed, none refuted, no severity changed; three more risks named. What became of each, in the plan as it stands now (30 phases; the numbers above are those of the first cut):

- F1, F3: ten phases push, each phase after one reads that run first; phase 29 does nothing but get the servers green and takes the floor from that run. The files of the native server tests are compiled here by `tools/remote-check.sh --servers` (D9, D10).
- F2: phase 10 puts the programs into the image and tries each of the seven things by itself, sixteen phases before the first test that rests on them.
- F4: D3: a server or Linux test carries its own control and asserts the exact reason; `faults.md` records it, `flows_check.py` demands the line. (The judge counted 28 rows with a `server` level, 19 of them new.)
- F5, and the judge's risk on `OnlyKeys`: rule 41 rewritten: an internal `ReadFiles` reads public halves and certificates again at each login, for the agent and the key files; D11, flows U7 and U19, gap N63. What stays, an encrypted PEM file without `.pub` under a
  `CertificateFile` line, is said in the rule and goes into the README.
- F6: the phases over the line are split, 24 phases became 30; `draft-phases.md` measures each.
- F7: `draft-files.md` names files and no folders, `draft_left.py` refuses a folder and looks for each of the draft's 257 new test methods.
- F8: the checks of phases 10, 14, 15, 29 and 30 run both tool tests, phase 30's stands before its push.
- F9, F10: named under "Left from before"; the mends have phases 4, 8, 12, the IPv6 forms are `deferred.md` 4.
- F11: rule 32 says it now and is marked. F12: phases 24 and 25 name the README's lists. F13: under Known. F14: phase 1 adds the three things.
- The judge's risk on numbers: `flows.md`, `gaps.md`, `draft-phases.md`, the phases and the commands were renumbered by script and compared with each other: no difference.
- The judge's risk on gaps: `gaps.md` has the 63, and `flows_check.py` holds them.

# Round 2, on what was reshaped (one reviewer: design, feasibility, verification)

The numbers are those of the cut with 30 phases. Behind each finding stands what was changed for it before the judge ruled. The plan has 31 phases now, and `flows_check.py` and `draft_left.py` are one script, `work_check.py`.

- G1 [High] [verification] The checks of phases 29 and 30 run `test_workflows.py`, which cannot pass on this PC (it starts `bash`, which is WSL's here): 35 failures. The other three tool test files pass here. — Taken out of both checks; the push run's `tools` job runs it, and phase 30 closes only on a green run.
- G2 [Medium] [verification] With `--servers` in place of the whole, phases 10, 26, 27 and 28 never run the module's suite, and `remote-test-servers.acceptance.cs:19` pins the number of server tests (42), so their push runs go red by construction. `Servers/AnnouncedServersTests.cs` is outside
  the native list. — These phases have the check of every phase now, `--servers` is a build before the push, and each names the count.
- G3 [Medium] [verification] `flows_check.py` counts entries and not tests, and takes any `name(` in the file for a test, a comment among them. — `work_check.py` takes only methods under `[Fact]` or `[Theory]`, a different one for each entry of a level, and a line of 20 characters of its own in `faults.md`. Tried
  with a good case and the reviewer's five tricks: the first passes, the five are refused.
- G4 [Medium] [verification] `draft_left.py` finds a draft's test by its method name in any class, so five tests of `PuttyKeyFileTests` can vanish; its count is not the plan's 257. — Compared by class and method; a moved test needs its `- moved` line. The number left the plan.
- G5 [Medium] [feasibility] D3 asserts a refusal by `sshd`'s log, which goes to the container's output, where no test can read it. — Phase 10 writes the log to a file too, which the tests' user can read, and tries that it names the reason.
- G6 [Medium] [feasibility] Phases 7, 12, 20 and 25 are over the line when shared files are read whole; phase 25 leaves out four files it changes. — `draft-phases.md` gives the lines of each shared file; shares were moved from 7 to 8 and from 12 to 13; phase 25 is split, `ReadFiles` is phase 26 with its four files.
- G7 [Medium] [feasibility] The first push is at phase 9, and phases 11 to 17 are again seven in one run. — Sixteen pushes, the first at phase 3, never more than three phases in one.
- G8 [Low] [design] Rule 41: a login method exists only when something was there at resolve, and nothing says so. — The rule says what is found by resolving again, and that the README says it.
- G9 [Low] [design] The key-file method says "use `ssh-add`" although an agent had the security key and was refused or declined. — Rule 41: then the file adds no attempt; gap N64, phase 22.
- G10 [Low] [verification] `unit 9` and `unit 30` are xUnit tests of the big build, whose failing nobody can see here. — Both rows are proved in the module's own suite (phase 1's replay of the stores, the README's tests); the script looks nowhere else.
- G11 [Low] [verification] `draft_left.py` runs in the last phase only. — `work_check.py --phase <n>` judges each file once its last phase is reached.
- G12 [Low] [feasibility] Phase 9 needs phase 8; `SshAgentStreams` belongs to 18; the floor's files to the phase that changes them. — Done.
- G13 [Low] [feasibility] No rule for a run that was cancelled for its queue alone. — D10 and Approval 4 (`gh run rerun`).
- The reviewer's note that gate 11 may apply (two specs change): it does, by the gate's `Paths:`; it stands under Gates now.

## The judge's rulings, round 2

All 13 confirmed; twelve mends hold, that of G13 did not. Two findings of the judge's own. Mended since, each in a few lines, and no further round was asked for:

- G13: a rerun keeps the age of its push, so the 30-minute rule would cancel it at once. D10 pushes an empty commit now, and the approval for `gh run rerun` is gone.
- J1 [Medium]: `AnnouncesHostBound` and its test (`SshTransportCertificateTests.cs:597-619`) stood in phase 17, while phase 15 needs the one and phase 16's check asks for the other. Both are in phase 15.
- J2 [Low]: phase 22 did not name `OfferFileAsync` of `SshAuthenticatorKeyFiles` nor rules 10 and 41, which gap N64 needs. It does, and rule 10 names the exception.

# The rework of 2026-12-26

The owner answered the six questions (all as recommended) and asked for the rework: far fewer sessions by dforge's new rule for phases, the scripts of `feat/remote-ci-time` as they are, two faults of this plan mended, five things taken over from the other two plans. What stands above speaks of the plan before it.

- Mended: gap N32 and the cut of the key id are gone (`RemoteText.Escape` cuts at 256 by itself); a test of today that the draft changes comes with that change in one commit (D2), which `OpenSshKeyFileTests.cs:142-147` needed.
- Taken over: the trial branch; the lost `agent-forward` (this plan had it) and the limits, seeds and campaign of `remote-ssh-keys-private`; `no-touch-required` (K13) and the forwarded agent with a key held to two hosts (A6) at the real servers; planted faults run by one script; four pushes and one in reserve.
- Gone with it: `faults.md`, `draft-files.md`, `draft-phases.md` and the comparison with the draft in `work_check.py`; the changes to the local check that the old phase 1 planned (the replay of fuzz stores and `--servers`), whose work the push run's `test-remote` and the command of D11 do.

## What the fresh reader found missing or wrong (one judge-opus, the plan before beside the plan after)

All 69 old flows were there, 63 of 64 gaps, every gate, the contract and the owner's answers. Eleven findings, each mended in a few lines; the owner asked for no second panel.

- L1 [Medium] The warning for a CI job near its limit was gone. Phase 4 reads push 1's run with `job_times.py`; the "Not tried" line is back.
- L2 [Medium] D11's filter ran neither the replay of the fuzz stores nor the acceptance assembly. Its text is mended, phase 4 runs it too, and A7 says that no Remote store is skipped as empty.
- L3 [Medium] An image that fails in push 1 would be seen again only with phase 10's tests. The push in reserve may then go out after phase 4.
- L4 [Medium] Nothing demanded the control of a server or Linux test. `controls.md` with a line for each, which `work_check.py` asks for, and A4 has the reviewer name them.
- L5 [Low] Three rules that protect something had no fault: 21, 28, 40. F51 to F53; the reviewer's ten clauses come first from the rules without one.
- L6 [Low] No phase named rule 42. Phases 7 and 12 do.
- L7 [Low] The floors had no source when push 3 is red. The number that it executed, proved by push 4.
- L8 [High] `planted.py` refuses a changed tree, and the phases called it before their commit. It runs after the commit, with no edit meanwhile.
- L9 [Medium] `work_check.py` could not read an entry in the form of D3. It parses the script now; tried with both forms.
- L10 [Low] F42 named the wrong test, and F1 stayed green as written. Both rows are mended.
- L11 [Low] K1 claimed a proof with `known_hosts` that no test gives. It is to be written in phase 5.
