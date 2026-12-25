# The panel's findings on plan.md, 2026-12-26 (one reviewer: requirements, design, feasibility, verification, risk)

The words are the reviewer's, its evidence shortened to the place. CI plan is `docs/dforge/work/2026-12-25-2243-remote-ci-time`.

- F1 [High] [requirements] plan.md D9, phase 3 ("the publish step 9 minutes and `framework-aot` 16"): the plan lengthens a job that the owner, one day earlier, asked to be mended "not by a longer job", and neither "Left from before" nor "Decisions for the owner" says so. The reader's note advised the longer limit "only when a
  push needs it"; the plan does it unconditionally. — An auto run changes the workflow, the guide and four pins against a standing owner decision, and the owner approves without knowing it is reversed. Keeping the job at 15 is not open either: 9 + 4 + 3 = 16 breaks `test_a_hang_in_framework_aot_leaves_time_for_its_journal`, so the
  choice is the owner's. — evidence: CI plan, plan.md, Asked 6: "the steps of `framework-aot` may take 17 minutes and the job 15 … Mended by shorter steps, not by a longer job", and Asked 1: "15 is the aim, 30 the hard limit"; `evidence/draft-server.md`, "Room": "Take this one, and only when a push needs it."
- F2 [Medium] [design] contract.md rule 3 (amended) against rules 4, 23, 24 (amended) and 28 (c); plan.md phase 5 ("The three sentences of rule 3 are made in one place"): rule 3 says the message ends "in one of three sentences", but the other amended rules need at least two more, and the first sentence has nothing to name in two
  cases. Missing: rule 4's "the system's policy stands in the way" and rule 23's "no profile takes it and that the device needs a new key". Empty list of names: when `LegacyWouldHelp` is true only by the order of the ciphers (rule 4), and for a host key of 1,024 to 2,047 bits that signs with SHA-2 (rule 28 c). Wrong remedy for
  `ssh_config`: for the short key the line to add is `RequiredRSASize`, which is no name. — A medium session builds "It needs what only SshAlgorithms.Legacy allows: " followed by nothing. N11 to N16 pin the other cases; none pins these two.
- F3 [Medium] [verification] plan.md A6 ("at the three modern servers that nothing is said — rows C10, C17, L3 and L12"): no row of flows.md holds a server test that connects with the whole `Legacy` to a modern server and asserts silence. C17 and L12 are peer tests only; C10 and L3 are the set-ups of rule 28. The draft's
  `Each_legacy_algorithm_that_a_server_has_works` narrows each list to an old member. A6 also asks the Warning, `LegacyAlgorithms` and `UsesLegacy` at "the three set-ups of rule 28", and set-up (b) never connects. If the test is written as A6 words it, rule 2 (c) makes it depend on time at `dropbear-2026.94`.
- F4 [Medium] [design] contract.md rule 21, table rows 3 and 5; N21; L6: under `Legacy` these rows still spend three tries on each RSA key the server does not know, so two such keys are the six refusals at which sshd hangs up, and one key is the three of a device. N21 and L6 claim the opposite without naming a row or a profile.
  Row 5 is the very server of rule 28 (a). — Phase 6 can only write N21 green against a convenient row (6 or 7), and the general claim stays false at the kind of server the part builds on CI; nothing in the README's list says so.
- F5 [Medium] [feasibility] contract.md rule 28 (b), (c); N42; plan.md phases 3 and 10: only set-up (a) names its server. For (b) and (c) no version is given, yet N42 demands that each "starts at the version it is for". Nothing says what happens when a set-up cannot start at a version (for example `Ciphers aes256-cbc` alone at
  10.6p2). Phase 10 forbids skipping any row "but those that `flows.md` names", and flows.md names only L3.
- F6 [Medium] [feasibility] plan.md D9 ("the phase that reads it makes `Remote/Ssh/**` a part of its own") against deferred.md 5: splitting the native build into a third part is given to whichever of phases 4, 8 or 10 reads a run over 300 s, on top of a phase already at 70 to 75 KB, with no entry under Changes and no budget.
  deferred.md lists the same work as "Kind: later". — evidence: `evidence/draft-server.md`, "Room" 2, names the project, the matrix, the floors, the downloads of `framework-agree` and four pinning test files.
- F7 [Medium] [risk] plan.md D3 ("puts the files back however it ends"): that holds for a normal end and for SIGINT or SIGTERM only. While the planted program builds (through the shared queue, which can wait minutes), the sources hold every `Planted.On("F…")` switch and `src/Darkraise/Remote/Planted.cs`. A kill there leaves them in
  the tree until the script is started again. Nothing stops a commit in between: `tools/remote-check.sh` stays green because the switches are off, and `work_check.py` does not look. — Switches that an environment variable turns on can be committed and pushed with a phase's work. — evidence: part 8's `planted.py`, "the last run was
  killed: its files are put back first", the only repair; `git grep -n "Planted" -- tests tools src` finds no guard.
- F8 [Medium] [feasibility] plan.md phase 1 ("Merge `feat/remote-certificates` as it stands") and decision 7: the step does not say where that branch comes from, and in this checkout it does not exist. Part 8 is built in another checkout and has pushed only twice, so its commits since push 2 are in neither a local nor a remote ref
  here. — The second step of an unattended run fails, or merges an old ref and runs the trial on a base without part 8's phases 11 and 12. — evidence: `git branch -a`; `git log origin/feat/remote-certificates` gives "unknown revision".
- F9 [Low] [design] plan.md D7 against contract.md rules 6 and 22: `UsesLegacy` becomes true for "the RSA key that logged in" being short, but no Warning and no entry of `LegacyAlgorithms` names it. — An application shows its mark and neither `Info` nor the log says why.
- F10 [Low] [design] contract.md rule 21 (c) against (d), and (e) against rule 26: (d) takes `server-sig-algs` as the word of a server when it names no RSA, while (c) forbids `ssh-rsa` "whatever the list says" once the KEXINIT names `rsa-sha2-`. A server since 9.6 with an RSA host key whose list is `ssh-rsa` alone is then reached by
  no RSA key under any profile, and `LegacyMightHelp` is false. Separately, (e) puts "no RSA certificate, `NotTried`" under the condition "`UserKeys` has no `RsaSha1`", while rule 26 and L11 want the same under `Legacy`. How common such a server is the reviewer could not show.
- F11 [Low] [feasibility] plan.md phases 3 and 4: `compose.yml` is JSON and takes no comment (the note sends it to the Dockerfile); phase 3 adds theories but does not list `T/remote-test-servers.acceptance.cs`, whose exact count the local check asserts; it changes three pinned places of `test_workflows.py` and its Check names five other
  files; `job_times.py` looks limits up by `framework-aot (remote)` and `framework-aot (others)`; phase 4 says "Needs: phase 2" but reads push 1's run; phase 4's Changes omit the scripted server, which N3 needs changed (`D/SshServerPeerOptions.cs:35-37` has one list for both directions).
- F12 [Low] [verification] contract.md "Limits, fuzzing…" against plan.md Approvals 4, 5 and Known: the contract demands "one campaign of 61 minutes for each, at the end of the part" for every Remote target, while the plan runs two targets for 20 minutes. A4 claims "a shell" at the old server, and O1 names no shell theory, though the
  draft moves `SshSessionTests.A_shell_sees_how_large_its_terminal_is` to `AllIds`.
- F13 [Low] [requirements] plan.md "Left from before"; D10: item 4 of the CI plan's deferred.md, "Kind: not done", bears on A10, and the plan names only item 5. D10 lets work go on after a run cancelled at 30 minutes, where the root `CLAUDE.md` says "that part is made faster before other work goes on". The reader's gap 10 (a jump host or
  a tunnel through the old server) is in no row of flows.md, gaps.md or deferred.md.

Not checked, by the reviewer: the old contract against the new one rule by rule; the sources of OpenSSH 10.6p2 and 8.9p1 and of Dropbear 2013.60 (whether 10.6p2 starts with `Ciphers aes256-cbc` alone it could not show either way); nothing was compiled or run; whether the draft's tests prove their rows; whether each fault's place in
`planted.md` exists in the draft; the time of the local check with the draft in.

## The judge, and what became of each

**Changed after the panel, by the owner's answer of 2026-12-26:** no time limit is raised, no step's and no job's. F1's new limits are gone, and what F6 kept out is planned with a budget of its own: phase 2 splits the Remote half before the first push (D9).

A judge read that change and found four more, all mended: a third block of helpers, `FiniteFieldServer`, was missing in the split's list; the guard of the limits was red for a split under new names and silent about new limits; A10 claimed more than `job_times.py` checks; two places that say "two" or "eight" were not named. Of the mends it found one
fault, mended too: a job that keeps its name while work leaves it stays held to its limit.

All 13 confirmed, F5 and F7 lowered to Low; no further round.

- F1: each half of `framework-aot` got its own step limits, 10 and 2 for the Remote half, and the job kept its 15 minutes; replaced by the owner's change above
- F2: rule 3 has a table of endings; N46
- F3: row C3 gets a server test at the two OpenSSH servers, and A6 names the rows
- F4, F10: rule 21 is one table of seven rows, and N21 to N23 go by them
- F5: rule 28 names the versions and what follows when a set-up does not start; `openssh.md`
- F6: no phase split a job on the side; replaced by the owner's change above
- F7: `work_check.py` looks for switches of `planted.py` in the files and in the last commit
- F8: phase 1 and decision 7 say where part 8's branch and `origin` come from
- F9: rule 22 has a Warning for a short RSA key that logged in; N31, F47
- F11 to F13: the phases, the gates and the tables say it as found; a tunnel through the old server is in row O1

A fresh judge read the fixes and found two more, both mended as it said, with no further round:

- N1 [Medium]: row 5 of rule 21 offered `ssh-rsa` alone to an OpenSSH 7.4 that has no RSA host key, although it takes SHA-2. The row offers 512 first now
- N2 [Low]: the README's list still spoke of three cases of rule 3, and the ending about the system's policy was in no clause. Both say it now, the second in N16
