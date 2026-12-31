## 1. Host and user keys of `ssh-mldsa44-ed25519`

- Kind: later
- Why: it needs a second lattice kernel with its proofs, .NET has it on no platform that all targets share, and a login of today cannot be forged later. An authority with such a key breaks nothing (rule 3)
- Affects: nothing

## 2. Expired certificates of an agent behind the valid ones

- Kind: later
- Why: an agent that collects short-lived certificates uses up the six tries of `sshd` with those that ran out. OpenSSH's own client offers them in the agent's order too
- Affects: nothing

## 3. A login with a real security key

- Kind: later
- Why: every signature in the tests is made in software, OpenSSH's own agent and authenticator included; a device that has to be touched needs a person. The sample app of part 11 is the easy way to try it
- Affects: nothing

## 4. Two rare IPv6 forms are written otherwise than OpenSSH writes them

- Kind: later
- Why: `HostKeyContext.CanonicalHost` and `KnownHostsFileName.TextOf` write some forms in two ways off Windows; the SSH part listed it. Such a host is asked about again and never trusted wrongly
- Affects: nothing

## 5. The start gate is red for two guides of an earlier plan

- Kind: later
- Why: `python tools/gates/start_gate.py` names `src/Darkraise/Data/CLAUDE.md` and `src/Darkraise/Imaging/CLAUDE.md`, which commit 9a4ec0cf1 (plan 2026-12-25-2244-small-claude-md) added to folders of the data and media programmes. This part changed nothing there, and the gate says the same at its base. It takes the owner's word: a line for each programme in `tools/gates/finished-programmes.txt`, or that the gate passes over a guide
- Affects: nothing here; the gate has to be green before the programme lands

## 6. The database drivers escape a text through a formatter too

- Kind: later
- Why: `src/Darkraise/Data/Drivers/LogText.cs:55` writes each escaped character as `RemoteText` did until 95bce7d3d, so a server's text costs up to 24 bytes more a character in a process that has run long. It is the data programme's file and older than this part; no test is red for it
- Affects: nothing

## 7. Push the mended head and start its runs

- Kind: push or release
- Why: the owner approved one more push in the session, but line 1 of the plan's Approvals is used up and the plugin's guard refuses it. The pushed head is babccf70e; 95bce7d3d (the mend of the red heap budget) and the commits behind it are only here
- Affects: no asked item and no later phase; the gates Push run, Rest of the suite and On CI
- Closing it takes: `ALLOW_PUSH=1 git push -u origin feat/remote-certificates`, which starts the push run and cancels the rerun of 51867696816. Then `gh workflow run ci.yml --ref feat/remote-certificates -f rest=true`, which does not need this checkout on the branch; both runs green, `Data runs agree` and `Webview tests (JIT)` among the steps. Worth it beside them, as `RemoteText.cs` is a source of all three targets: the campaigns of Approvals 4 to 6, once more each. `tools/ci-wait.sh --event push` cancels a push run after 30 minutes, also one that only waits in the queue
- State: dropped — settled: pushed as 68842e8a2, 95bce7d3d and documents alone; push run 51875148629 and rest run 51875371124 are green on it, `Data runs agree` and `Webview tests (JIT)` among the steps
