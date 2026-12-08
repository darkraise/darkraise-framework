# Remote crypto spike Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: dforge:executing-plans. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Measure whether hand-written X25519, Ed25519, ChaCha20-Poly1305 (OpenSSH's construction) and ML-KEM-768 are correct, constant-time in emitted code and fast enough under the JIT and NativeAOT, and record four verdicts for row 4's spec.

**Architecture:** One throwaway console project on the unmerged branch `feat/remote-spike`, with one command per job (`vectors`, `probe`, `cost`, `throughput`, `warm`). Windows x64 runs on the dev host; Linux x64 and the OpenSSH references run in a workflow that exists only on the spike branch. The result is one findings note that reaches `feat/remote`; the code never does.

**Tech Stack:** C# on .NET 10 (`net10.0`, no package reference, `System.Runtime.Intrinsics`, `System.Text.Json` `JsonDocument`), NativeAOT publish, bash and Python 3 scripts, GitHub Actions, `gh`.

**Spec:** docs/dforge/specs/2026-12-08-remote-crypto-spike-design.md

**Execution:** inline — `claude --model opus --effort high` — the kernels and the emitted-code reading need careful arithmetic; the floor for the highest total (6) is opus high

**Parallelism:** sequential — inline execution

**Task check:** `dotnet run --project spikes/remote-crypto -c Release -- vectors` — rule 2: this plan's whole suite is that one command and it runs in seconds

**Integration check:** `dotnet run --project spikes/remote-crypto -c Release -- vectors`

**CI:** `.github/workflows/ci.yml, .github/workflows/portable-tests.yml, .github/workflows/publish.yml` — platforms: ubuntu-24.04, windows-latest, macos-latest — local: `dotnet build tests/Darkraise.Tests/Darkraise.Tests.csproj -c Release -m:2`; `dotnet build tests/Darkraise.Core.Tests/Darkraise.Core.Tests.csproj -c Release -m:2` — uncovered: macOS

**Early CI:** after task 1 — consented 2026-12-08

**Worktree setup:** none

**Plan review:** 2026-12-08 — dforge:judge-opus — executability 9 / coherence 12 / coverage 14 / assumptions 12 (round 1)

## Global Constraints

- The run's branch is `feat/remote-spike`, cut from `feat/remote` in this worktree (`scripts/auto-run setup-branch feat/remote-spike`). Every task commits there. It is never merged; `Finish: keep`. The one commit made elsewhere is the document transfer of Task 7 Step 5.
- The Early CI consent covers pushes of `feat/remote-spike` (`ALLOW_PUSH=1 git push -u origin feat/remote-spike`) and reruns of its workflow `Remote crypto spike` (`gh run rerun`). `ci.yml` is never dispatched for this plan, and no other branch is pushed.
- Pushes are kept to: one in Task 1, one in Task 6, one more in Task 6 only if its Step 4.5 builds the vector Poly1305, and one per correction a failed run needs.
- Every `Run:` line that starts `dotnet` is run under `timeout 900` and followed by `dotnet build-server shutdown`.
- Nothing is added under `src` or `tests`, to `Darkraise Framework.slnx`, to `CLAUDE.md` or to `docs/dforge/gates.md`. The project has no package reference and no reference to `Darkraise.csproj`.
- `docs/dforge` is git-ignored: stage its files with `git add -f`.
- Every `dotnet build`, `run` and `publish` takes an explicit `timeout` and is followed by `dotnet build-server shutdown`. Never run a `dotnet` command with `DOTNET_JitStdOutFile` set except the spike's own executable: a build server that inherits it locks the file.
- NativeAOT on Windows needs `vswhere` on `PATH` (`C:\Program Files (x86)\Microsoft Visual Studio\Installer`).
- A failed bar is a finding, recorded with its evidence. Do not tune a kernel past the candidates the spec's §3.2 names to turn a fail into a pass.
- A vector that fails in one environment and passes in another stops the plan (spec §8).
- Commit messages: `<type>(remote-spike): <subject>`, subject at most 50 characters, imperative, no attribution line.
- After finishing keeps the branch, repeat Task 7 Step 5's document transfer and leave the worktree on `feat/remote`.
- macOS: BSD `sed -i` requires a suffix argument, so GNU's `sed -i 's/a/b/' file` fails. Write a temporary file and `mv` it over the original.
- macOS: BSD `date` has no `date -d`. Use `date -r <epoch>` for epoch input, or compute the value in awk or Node.
- macOS: BSD `readlink` lacks `readlink -f` before macOS 12.3. Resolve the directory with `cd "$(dirname "$p")" && pwd -P`.

## Contracts

- **C1 Project.** `spikes/remote-crypto/RemoteCryptoSpike.csproj`, assembly name `remote-crypto-spike`, `AllowUnsafeBlocks`, `InvariantGlobalization`, `IlcGenerateMapFile`, `StripSymbols=false`; the ACVP files are copied to the output and the publish directory and found beside the executable (`AppContext.BaseDirectory`). The MSBuild property `Wide` (`BigMul`, the default, `UInt128` or `Bmi2`) defines the constant `WIDE_<FORM>` that selects `Field51`'s wide product. Run prefix `RUN` = `dotnet run --project spikes/remote-crypto -c Release --`. `spikes/remote-crypto/Directory.Build.props` is an empty `<Project/>` so the repository's props do not apply. Unknown command: exit 2.
- **C2 Environments.** `W-JIT`, `W-AOT`, `W-AOT-v3` (dev host); `L-JIT`, `L-AOT`, `L-AOT-v3` (runner). AOT is `dotnet publish -c Release -r <rid> -p:PublishAot=true`; `-v3` adds `-p:IlcInstructionSet=x86-64-v3`.
- **C3 `vectors`.** One line per group, `<group>: <n> ok`, then `vectors: ok`, exit 0. On a mismatch `<group>: FAIL <case>` and exit 1. A group the environment cannot run prints `<group>: skipped <reason>`; cases a group counts and does not run print `<group>: <n> not run`. `--corrupt <group>` flips one byte of that group's first expected value before checking; in a group whose expectation is not a byte string it does this instead: `ed25519-reject` and `openssh-reject` leave their first input unaltered (so it is accepted and the group fails), `aead-platform`, `chacha20-paths` and `poly1305-agree` flip one byte of the first reference output before comparing. Groups: `x25519-51`, `x25519-26`, `ed25519`, `ed25519-reject`, `chacha20-scalar`, `chacha20-v128`, `chacha20-v256`, `chacha20-paths`, `poly1305-64`, `poly1305-26`, `poly1305-agree`, `aead`, `aead-platform`, `openssh-reject`, `mlkem768-keygen`, `mlkem768-encap`, `mlkem768-decap`, and `poly1305-vec` only if Task 6 Step 4.5 builds it.
- **C4 `probe`.** `key=value` lines: `MLKem`, `ChaCha20Poly1305`, `SHA3_256`, `SHA3_512`, `Shake128`, `Shake256`, `Vector128`, `Vector256`, `Vector512`, `Avx2`, `Bmi2`, `runtime`, `os`, `aot` (`true` when `RuntimeFeature.IsDynamicCodeSupported` is false).
- **C5 `cost`.** JSON `{"ops":[{"op":"<name>","medianMicros":n,"minMicros":n,"maxMicros":n}]}` on stdout; five batches of at least 0.5 s after one warm-up batch. Ops: `x25519-51.keygen`, `x25519-51.agree`, `x25519-26.keygen`, `x25519-26.agree`, `ed25519.sign`, `ed25519.verify`, `mlkem768.keygen`, `mlkem768.encap`, `mlkem768.decap`, and `mlkem768-platform.*` where `MLKem` is supported. `cost --cold` prints the same shape with one first-call timing per op and no warm-up.
- **C6 `throughput`.** JSON `{"rows":[{"combo":"<chacha path>+<poly candidate>","sealMiBs":n,"openMiBs":n}]}`, one row per runnable combination plus `"combo":"platform"`; 32,768-byte payloads, at least 1 GiB per batch, median of five.
- **C7 Units and entries.** `spikes/remote-crypto/units.txt`: one `Type:Method` per line, the units of spec §5; no unit carries `NoInlining`. `spikes/remote-crypto/entries.txt`: the entry methods whose call closure holds every unit (`X25519:ScalarMult51`, `X25519:ScalarMult26`, `MlKem768:KeyGen`, `MlKem768:Encaps`, `MlKem768:Decaps`). `spikes/remote-crypto/callees.txt`: runtime-library methods the reading found called from that closure. A listing covers the entries, the units that have code of their own, and every function they call, to a leaf; an inlined unit is thereby read where it landed, without being located.
- **C8 Tools.** In `spikes/remote-crypto/tools/`: `reference.sh <out.json>` (starts the loopback `sshd`, times `ssh` and `sftp`, stops `sshd`); `disasm.sh jit <executable> <out.txt>` (runs `<executable> warm`; a second pass with `DOTNET_ReadyToRun=0` over `callees.txt` writes `<out>.r2r0.txt`) and `disasm.sh aot <binary> <out.txt>` (`objdump -d -M intel --no-show-raw-insn` on Linux, `dumpbin -disasm:nobytes` on Windows); `scan.py <listing> <os> <compiler> <form>` writing TSV rows `function	compiler	tier	os	form	kind	instruction`, `kind` one of `listed` (one row per function listing, always), `inlined` (a unit with no code of its own in that listing), `jcc`, `div`, `indexed`, `call`; it exits 1 with `scan: no listing for <entry>` when an entry has no listing and with `scan: no optimised listing for <entry>` when a `jit` listing holds an entry at Tier0 only. `check-run.sh <run id> <attempt> reference|full` reads `spikes/remote-crypto/results/<run id>-<attempt>/`, downloading it first with `gh run download <run id> -n remote-crypto-spike-<attempt> -n remote-crypto-spike-macos-<attempt> -D <that directory>` when absent; `check-run.sh <run id> spread` prints `spread: download <n>% upload <n>%` (each the difference of the two attempts' medians over the lower one) and exits 3 when either exceeds 20. `verdicts.py <attempt 1 dir> <attempt 2 dir> <secret-rows.tsv>` prints the four verdict rows of Task 7 Step 2.
- **C9 `reference.json`.** `{"sshVersion":s,"sshMs":{"median":n,"min":n,"max":n,"samples":[30 numbers]},"sftpDownloadMiBs":{"median":n,"samples":[5]},"sftpUploadMiBs":{"median":n,"samples":[5]}}`.
- **C10 Workflow.** `.github/workflows/remote-crypto-spike.yml`, `name: Remote crypto spike`, `on: push: branches: [feat/remote-spike]`; jobs `linux` (`ubuntu-24.04`) and `macos` (`macos-latest`). Artifacts are named with the attempt, `remote-crypto-spike-${{ github.run_attempt }}` (`reference.json`, `host.txt`, and from Task 6 `vectors-<env>.txt`, `probe-<env>.txt`, `cost-<env>.json`, `cost-cold-L-JIT.json`, `throughput-<env>.json`, `jit-linux-x64.txt`, `jit-linux-x64.txt.r2r0.txt`, `aot-linux-x64.txt`, `scan-linux-x64.tsv`) and `remote-crypto-spike-macos-${{ github.run_attempt }}` (`probe-macos.txt`). Downloaded to `spikes/remote-crypto/results/<run id>-<attempt>/`.
- **C12 Windows results.** `spikes/remote-crypto/results/windows/`: `vectors-<env>.txt`, `probe-<env>.txt`, `cost-<env>.json`, `throughput-<env>.json` for W-JIT, W-AOT and W-AOT-v3, all taken at one commit in Task 5 Step 3.7; `jit-windows-x64-<form>.txt`, `aot-windows-x64-<form>.txt`, `scan-windows-x64.tsv`, `classification-windows-x64.md`, and `decision.md` naming the chosen `Wide` form and field. `spikes/remote-crypto/results/secret-rows.tsv`: every row either classification marks secret (`function	compiler	os	form`), header line only when there is none.
- **C11 Note.** `docs/dforge/notes/2026-12-08-remote-crypto-spike.md`, the seven parts of spec §7.

## Assumptions (evidence)

- The JIT's code can be listed on the release runtime with `DOTNET_JitDisasm`, `DOTNET_JitDisasmSummary=1` and `DOTNET_JitStdOutFile`; a short run lists Tier0 alone. Evidence: scratch probe on the dev host, 2026-12-08 (spec, Riskiest assumption).
- NativeAOT code can be listed by symbol on Windows with `dumpbin -disasm:nobytes` beside the PDB; the symbol form is `<assembly>_<Type>__<Method>`, and the default build turns a `UInt128` product into a call to `Math.BigMul`'s software fallback. Evidence: the same probe.
- A hosted runner's OpenSSH numbers are steady enough to judge the bars: unverified — Task 1 verifies it, with the stop rule of the spec (medians of two runs more than 20% apart).
- `gh run download -n <name>` returns the artifact of the attempt whose number is in the name, because each attempt uploads under its own name: unverified — Task 1 verifies it (the two downloaded `reference.json` files differ).
- `sshd` can run as the runner's user on a loopback port, `sftp` can download to `/dev/null`, and a workflow that exists only on the pushed branch runs: unverified — Task 1 verifies it.
- `objdump -d` lists NativeAOT symbols of an unstripped linux-x64 binary: unverified — Task 6 verifies it.
- The ACVP files hold ML-KEM-768 groups for key generation, encapsulation and decapsulation in `internalProjection.json`: unverified — Task 4 verifies it by reading the files; key-check groups, if present, are counted and not run.
- dforge's task close and final review work on `feat/remote-spike` while the run's base is `feat/remote`: unverified — Task 1 verifies it at its close.
- The repository's own suite is not this plan's integration check: no file under `src` or `tests` changes, and register row 27 records that suite red on this host independent of this work.

- Plan review round 1 scored executability 9, coherence 12 and assumptions 12 (borderline) with no Critical finding; all 15 Important findings were fixed in the plan (report: `.dforge/sdd/2026-12-08-remote-crypto-spike/plan-review-round-1-report.md`), and depth light caps the review at one round. The panel returned no list (agy: quota; codex: plugin not enabled), so the fallback judge ran the round.

## Task index

1. Reference measurements on the hosted runner
2. Curve25519 field, X25519 and Ed25519
3. ChaCha20, Poly1305 and the OpenSSH construction
4. ML-KEM-768
5. Emitted-code listings and the scan
6. Final measurements on the hosted runner
7. Findings note and the register row

---

### Task 1: Reference measurements on the hosted runner

**Files:**
- Create: `spikes/remote-crypto/RemoteCryptoSpike.csproj`
- Create: `spikes/remote-crypto/Directory.Build.props`
- Create: `spikes/remote-crypto/README.md`
- Create: `spikes/remote-crypto/Program.cs`
- Create: `spikes/remote-crypto/Probe.cs`
- Create: `spikes/remote-crypto/tools/reference.sh`
- Create: `spikes/remote-crypto/tools/check-run.sh`
- Create: `.github/workflows/remote-crypto-spike.yml`
- Modify: `.github/workflows/ci.yml`

**Interfaces:**
- Consumes: nothing
- Produces: C1, C3 (the bare `vectors` command), C4, C8 (`reference.sh`, `check-run.sh` modes `reference` and `spread`), C9, C10 (without the Task 6 files)

**Depends on:** none
**Evaluation:** files 2 - spec 2 - coupling 0 - risk 1 = 5

- [ ] **Step 1: Write the failing test**

Write `check-run.sh` first, with its assertions, so Step 2 can run it.

- `spikes/remote-crypto/tools/check-run.sh::reference` (integration): given a run id of `Remote crypto spike` and an attempt, asserts that the downloaded `reference.json` has 30 `sshMs.samples` and 5 samples in each sftp list, that `host.txt` and the macOS `probe-macos.txt` exist and `probe-macos.txt` holds an `MLKem=` line, and that `gh run list --commit <the run's head sha> --json workflowName` names `Remote crypto spike` and no `CI`; exits 0 printing `check-run: ok`, else 1 naming what is missing; fails today because no such workflow or run exists.

- [ ] **Step 2: Run test to verify it fails**

Run: `bash spikes/remote-crypto/tools/check-run.sh 0 1 reference`
Expected: exit 1 (no run with that id).

- [ ] **Step 3: Implement**

1. The project per C1 and `Program.cs` dispatching on `args[0]`; `probe` (C4) and a `vectors` that registers no group yet and prints `vectors: ok`, exit 0, so the Task check passes from this task on. `README.md` carries the throwaway notice of spec §3.1.
2. `reference.sh`: generate an Ed25519 host key and user key in a temporary directory; write an `sshd_config` (`Port 2222`, `ListenAddress 127.0.0.1`, `HostKey`, `AuthorizedKeysFile`, `PubkeyAuthentication yes`, `PasswordAuthentication no`, `UsePAM no`, `StrictModes no`, `PidFile`, `Subsystem sftp internal-sftp`); start `"$(command -v sshd)" -f <config>` by absolute path; a `trap` stops it by its pid file on exit. Time, with `date +%s%N`: 3 discarded then 30 runs of `ssh -p 2222 -o BatchMode=yes -o StrictHostKeyChecking=yes -o UserKnownHostsFile=<file> -o KexAlgorithms=curve25519-sha256 -o HostKeyAlgorithms=ssh-ed25519 -o PubkeyAcceptedAlgorithms=ssh-ed25519 -i <key> 127.0.0.1 true`; then, with a 1 GiB file of random bytes in `/dev/shm`, 5 downloads `sftp -P 2222 -c chacha20-poly1305@openssh.com <same -o options> 127.0.0.1:/dev/shm/spike-src /dev/null` and 5 uploads to `/dev/shm/spike-dst` through a batch file. A rate is 1024 MiB over the wall time less the ssh median. Write C9 with Python 3.
3. The workflow per C10. `linux`: checkout, `./.github/actions/setup-dotnet`, `sudo apt-get install -y openssh-server` only when `command -v sshd` fails, `RUN probe`, `reference.sh`, `host.txt` (`lscpu`, `nproc`, `uname -r`, `ssh -V`, `dotnet --info`), upload with `if: always()`, `dotnet build-server shutdown || true`. `macos`: checkout, `actions/setup-dotnet@v4` with `10.0.x`, `RUN probe > probe-macos.txt`, upload.
4. In `ci.yml`, add `- "!feat/remote-spike"` below `- "feat/**"`.
5. `check-run.sh` per C8: the download, the assertions of Step 1 in Python 3, and mode `spread`; mode `full` is added in Task 6.

- [ ] **Step 4: Push, run twice, verify**

1. Commit (Step 5), then `ALLOW_PUSH=1 git push -u origin feat/remote-spike`.
2. Wait for the run with a background `gh run watch <id> --exit-status` under a 1,800 s timeout; then `gh run rerun <id>` and wait again.
3. Run: `bash spikes/remote-crypto/tools/check-run.sh <id> 1 reference` and `bash spikes/remote-crypto/tools/check-run.sh <id> 2 reference` — Expected: `check-run: ok` twice, and the two `reference.json` files differ.
4. Run: `bash spikes/remote-crypto/tools/check-run.sh <id> spread` — Expected: exit 0 and a `spread:` line. On exit 3, stop the run: `scripts/auto-run stop --reason "hosted-runner sftp medians differ by <n>% between two runs of one commit; the owner chooses more repetitions, a second machine, or inconclusive verdicts"`.

- [ ] **Step 5: Commit**

```bash
git add spikes/remote-crypto .github/workflows/remote-crypto-spike.yml .github/workflows/ci.yml
git commit -m "chore(remote-spike): add reference measurements"
```

Commit the downloaded results as `chore(remote-spike): record reference runs`.

### Task 2: Curve25519 field, X25519 and Ed25519

**Files:**
- Create: `spikes/remote-crypto/Curve/Field51.cs`
- Create: `spikes/remote-crypto/Curve/Field26.cs`
- Create: `spikes/remote-crypto/Curve/X25519.cs`
- Create: `spikes/remote-crypto/Curve/Ed25519.cs`
- Create: `spikes/remote-crypto/Vectors/VectorRunner.cs`
- Create: `spikes/remote-crypto/Vectors/CurveVectors.cs`
- Create: `spikes/remote-crypto/Cost.cs`
- Create: `spikes/remote-crypto/tools/corrupt-all.sh`
- Modify: `spikes/remote-crypto/Program.cs`

**Interfaces:**
- Consumes: C1
- Produces: C3 (the runner and the groups `x25519-51`, `x25519-26`, `ed25519`, `ed25519-reject`), C5 (the curve ops)

**Depends on:** Task 1
**Evaluation:** files 2 - spec 2 - coupling 1 - risk 0 = 5

- [ ] **Step 1: Write the failing test**

- `spikes/remote-crypto/Vectors/CurveVectors.cs::x25519-51` and `::x25519-26` (integration): given `RUN vectors`, each asserts the two RFC 7748 §5.2 outputs, the §5.2 iterated result after 1 and after 1,000 iterations, and the §6.1 public keys and shared secret, printing `x25519-51: 5 ok` and `x25519-26: 5 ok`; fails today because no group is registered (the lines are absent).
- `::ed25519` (integration): for the five RFC 8032 §7.1 vectors asserts the derived public key, the signature bytes and that verification returns true; prints `ed25519: 5 ok`.
- `::ed25519-reject` (integration): for each of the five, asserts verification returns false with bit 0 of the signature's first byte flipped and with bit 0 of the message's first byte flipped (the empty message of vector 1 is extended by one zero byte instead); prints `ed25519-reject: 10 ok`.
- `spikes/remote-crypto/tools/corrupt-all.sh::corrupt` (integration): for every group `RUN vectors` printed as `ok`, asserts `RUN vectors --corrupt <group>` exits 1 and prints `<group>: FAIL`; prints `corrupt-all: ok`; fails today for the same reason.

- [ ] **Step 2: Run test to verify it fails**

Run: `dotnet run --project spikes/remote-crypto -c Release -- vectors`
Expected: no `x25519-` or `ed25519` line.

- [ ] **Step 3: Implement**

1. `VectorRunner`: registers groups by name, runs them in C3's order, applies `--corrupt`, prints C3's lines and returns the exit code. Vector bytes are hex literals in the vector files.
2. `Field51`: five 51-bit limbs in a struct; `Add`, `Sub`, `Mul`, `Square`, `Mul121665`, `Invert` (the fixed addition chain), `CSwap(ref a, ref b, ulong bit)` with a mask, `FromBytes`, `ToBytes` with a branch-free final reduction. The wide product is one private static method selected at build time by a `WIDE` constant among `Math.BigMul(a, b, out low)`, `UInt128` operators and `Bmi2.X64.MultiplyNoFlags`, selected by the `Wide` property of C1; the `Bmi2` form falls back to `Math.BigMul` where `Bmi2.X64.IsSupported` is false.
3. `Field26`: ten limbs of 26 and 25 bits with 64-bit products, the same members.
4. `X25519`: `ScalarMult<TField>` is written twice, once per field (no generic abstraction): clamp, the RFC 7748 ladder with `CSwap` on the XOR of consecutive bits, `ScalarMult51` and `ScalarMult26`, with `LadderStep51` and `LadderStep26` as their own methods; `PublicKey(scalar)` is the ladder on 9.
5. `Ed25519` over `Field51` (switch to `Field26` only if Task 5 fails `Field51`): extended coordinates; `Sign` uses a fixed-base table of 16 multiples per 4-bit window read by scanning all entries with a mask, scalar reduction modulo L written without a branch on the value, `SHA512` from the platform; `Verify` rejects `S >= L`, decompresses, and uses a plain double-and-add (public values).
6. `Cost`: C5 for the six curve ops with `Stopwatch.GetTimestamp`, batch length doubled until a batch takes 0.5 s; `--cold` per C5.
7. `corrupt-all.sh` per its contract.

- [ ] **Step 4: Run test to verify it passes**

Run: `dotnet run --project spikes/remote-crypto -c Release -- vectors` then `bash spikes/remote-crypto/tools/corrupt-all.sh`
Expected: the four group lines of Step 1, `vectors: ok`, `corrupt-all: ok`. Then publish W-AOT (C2) to a temporary directory and run its `vectors`: same lines. Run `cost` once in both as a smoke check; the recorded Windows numbers are taken in Task 5 Step 3.7.

- [ ] **Step 5: Commit**

```bash
git add spikes/remote-crypto
git commit -m "feat(remote-spike): add X25519 and Ed25519"
```

### Task 3: ChaCha20, Poly1305 and the OpenSSH construction

**Files:**
- Create: `spikes/remote-crypto/Cipher/ChaCha20.cs`
- Create: `spikes/remote-crypto/Cipher/Poly1305L64.cs`
- Create: `spikes/remote-crypto/Cipher/Poly1305L26.cs`
- Create: `spikes/remote-crypto/Cipher/OpenSshChaChaPoly.cs`
- Create: `spikes/remote-crypto/Vectors/CipherVectors.cs`
- Create: `spikes/remote-crypto/Throughput.cs`
- Modify: `spikes/remote-crypto/Program.cs`

**Interfaces:**
- Consumes: C3 (the runner)
- Produces: C3 (the groups `chacha20-scalar`, `chacha20-v128`, `chacha20-v256`, `chacha20-paths`, `poly1305-64`, `poly1305-26`, `poly1305-agree`, `aead`, `aead-platform`, `openssh-reject`), C6

**Depends on:** Task 2
**Evaluation:** files 2 - spec 2 - coupling 1 - risk 0 = 5

- [ ] **Step 1: Write the failing test**

- `spikes/remote-crypto/Vectors/CipherVectors.cs::chacha20-<path>` (integration), for `scalar`, `v128`, `v256`: asserts the RFC 8439 §2.3.2 block output and the §2.4.2 ciphertext; prints `chacha20-<path>: 2 ok`, or `chacha20-v256: skipped not accelerated` where `Vector256.IsHardwareAccelerated` is false; fails today because the group is not registered (it is absent from the output).
- `::chacha20-paths` (integration): for each length in 0, 1, 63, 64, 65, 255, 256, 257, 511, 512, 513, 1000 and 32768, with a fixed key, nonce and starting counter 7, asserts the `v128` output and, where it runs, the `v256` output equal the scalar path's byte for byte; prints `chacha20-paths: 26 ok`, or `13 ok` where `v256` is skipped. This is the test of the bulk loops, which the RFC inputs are too short to reach.
- `::poly1305-64` and `::poly1305-26` (integration): each asserts the §2.5.2 tag; prints `<group>: 1 ok`.
- `::poly1305-agree` (integration): for 1,000 inputs from a fixed-seed generator, lengths 0 to 40,000, the two candidates' tags are equal; prints `poly1305-agree: 1000 ok`.
- `::aead` (integration): the kernels composed as RFC 8439's AEAD reproduce the §2.8.2 ciphertext and tag with each Poly1305 candidate; prints `aead: 2 ok`.
- `::aead-platform` (integration): for 1,000 inputs from a fixed-seed generator, lengths 0 to 40,000, the AEAD composed from the scalar ChaCha20 path and `poly1305-64` equals `ChaCha20Poly1305.Encrypt` (the other paths and candidate are tied to these by `chacha20-paths` and `poly1305-agree`); prints `aead-platform: 1000 ok` or `aead-platform: skipped unsupported`.
- `::openssh-reject` (integration): for every runnable combination of ChaCha20 path and Poly1305 candidate, sealing a 32,768-byte packet then opening it into a separate zeroed buffer returns the payload, and opening it with bit 0 of the tag's first byte flipped returns false and leaves that buffer all zero; prints `openssh-reject: <2 per combination> ok`.

- [ ] **Step 2: Run test to verify it fails**

Run: `dotnet run --project spikes/remote-crypto -c Release -- vectors`
Expected: no `chacha20-`, `poly1305-`, `aead` or `openssh-reject` line.

- [ ] **Step 3: Implement**

1. `ChaCha20`: a 16-word state the caller fills (so the IETF layout of the vectors and OpenSSH's 64-bit counter and 64-bit nonce both fit); `Block`; `Xor(state, src, dst)` in three paths: scalar; `Vector128<uint>` processing four blocks; `Vector256<uint>` processing eight; each selectable by an argument, never by detection inside the kernel.
2. `Poly1305L64`: 64-bit limbs with the wide product of Task 2's default form; `Poly1305L26`: five 26-bit limbs with 64-bit products. Both: `Init(key)`, `Update(span)`, `Finish(tag)`, final reduction and tag addition branch-free.
3. `OpenSshChaChaPoly` per `PROTOCOL.chacha20poly1305`: key = K_2 (first 32 bytes) then K_1; nonce = the 8-byte big-endian sequence number; the 4-byte length is encrypted with K_1 at counter 0; the Poly1305 key is the first 32 bytes of K_2's block 0; the payload uses K_2 from counter 1; the tag covers encrypted length and payload. `Open(packet, plaintext)` checks the tag with `CryptographicOperations.FixedTimeEquals` before decrypting and writes nothing to `plaintext` on a mismatch. Sequence number, ChaCha path and Poly1305 candidate are arguments.
4. `Throughput`: C6 over every runnable combination, sealing from a plaintext buffer into a packet buffer and opening back into a third, plus the platform row.

- [ ] **Step 4: Run test to verify it passes**

Run: `dotnet run --project spikes/remote-crypto -c Release -- vectors` then `bash spikes/remote-crypto/tools/corrupt-all.sh`
Expected: the lines of Step 1 beside Task 2's, `vectors: ok`, `corrupt-all: ok`; the same from the W-AOT and W-AOT-v3 publishes (`chacha20-v256` is skipped in W-AOT and runs in W-AOT-v3). Run `throughput` once in W-JIT as a smoke check; the recorded Windows numbers are taken in Task 5 Step 3.7.

- [ ] **Step 5: Commit**

```bash
git add spikes/remote-crypto
git commit -m "feat(remote-spike): add ChaCha20 and Poly1305"
```

### Task 4: ML-KEM-768

**Files:**
- Create: `spikes/remote-crypto/Kem/MlKem768.cs`
- Create: `spikes/remote-crypto/Kem/Poly.cs`
- Create: `spikes/remote-crypto/Kem/Ntt.cs`
- Create: `spikes/remote-crypto/Vectors/MlKemVectors.cs`
- Create: `spikes/remote-crypto/Vectors/acvp/keyGen.json`
- Create: `spikes/remote-crypto/Vectors/acvp/encapDecap.json`
- Create: `spikes/remote-crypto/Vectors/acvp/SOURCE.md`
- Modify: `spikes/remote-crypto/Program.cs`
- Modify: `spikes/remote-crypto/Cost.cs`
- Modify: `spikes/remote-crypto/RemoteCryptoSpike.csproj`

**Interfaces:**
- Consumes: C3 (the runner), C5 (the cost command)
- Produces: C3 (the groups `mlkem768-keygen`, `mlkem768-encap`, `mlkem768-decap`), C5 (the `mlkem768` ops)

**Depends on:** Task 2
**Evaluation:** files 2 - spec 2 - coupling 1 - risk 0 = 5

- [ ] **Step 1: Write the failing test**

- `spikes/remote-crypto/Vectors/MlKemVectors.cs::mlkem768-keygen` (integration): for every ML-KEM-768 case of `keyGen.json`, `KeyGen(d, z)` returns the case's `ek` and `dk`; prints `mlkem768-keygen: <n> ok` with `n` the number of such cases in the file, at least 1; fails today because the group is not registered.
- `::mlkem768-encap` (integration): for every ML-KEM-768 encapsulation case of `encapDecap.json`, `Encaps(ek, m)` returns the case's `c` and `k`; prints `mlkem768-encap: <n> ok`.
- `::mlkem768-decap` (integration): for every ML-KEM-768 decapsulation case, `Decaps(dk, c)` returns the case's `k`, the invalid-ciphertext cases included; prints `mlkem768-decap: <n> ok`.

- [ ] **Step 2: Run test to verify it fails**

Run: `dotnet run --project spikes/remote-crypto -c Release -- vectors`
Expected: no `mlkem768-` line.

- [ ] **Step 3: Implement**

1. Download `gen-val/json-files/ML-KEM-keyGen-FIPS203/internalProjection.json` and `gen-val/json-files/ML-KEM-encapDecap-FIPS203/internalProjection.json` from `https://github.com/usnistgov/ACVP-Server` at one commit; `SOURCE.md` names the commit and both paths. Read the files first: record in `SOURCE.md` the field names actually present and any group kinds other than key generation, encapsulation and decapsulation, which `MlKemVectors` counts and prints as `mlkem768-other: <n> not run` (C3's fourth line form).
2. `Ntt`: the zeta table, `Forward`, `Inverse`, `BaseMul`; `BarrettReduce(short)` and `MontgomeryReduce(int)` as their own methods.
3. `Poly`: `Compress(d)` and `Decompress(d)` with a multiply and a shift (no `/` or `%` on a coefficient), `FromMessage` and `ToMessage` with masks, `SampleCbd(eta = 2)`, `SampleNtt` (rejection sampling on the public seed), byte encoding for 12, 10 and 4 bits.
4. `MlKem768` (FIPS 203, k = 3, eta1 = eta2 = 2, du = 10, dv = 4): `KeyGen(d, z)`, `Encaps(ek, m)`, `Decaps(dk, c)`. `Decaps` re-encrypts, compares the ciphertexts with `CryptographicOperations.FixedTimeEquals`, and selects between the shared secret and the implicit-rejection value in its own method `SelectSecret` with a mask. Hashes: `SHA3_256`, `SHA3_512`, `Shake128` (incremental read), `Shake256` from the platform.
5. `MlKemVectors` parses with `JsonDocument` (no reflection). `Cost` gains the `mlkem768` ops and the `mlkem768-platform` ops where `MLKem.IsSupported`.

- [ ] **Step 4: Run test to verify it passes**

Run: `dotnet run --project spikes/remote-crypto -c Release -- vectors` then `bash spikes/remote-crypto/tools/corrupt-all.sh`
Expected: the three `mlkem768-` lines with `n` at least 1 each, `vectors: ok`, `corrupt-all: ok`; the same from the W-AOT publish. Run `cost` once as a smoke check; the recorded Windows numbers are taken in Task 5 Step 3.7.

- [ ] **Step 5: Commit**

```bash
git add spikes/remote-crypto
git commit -m "feat(remote-spike): add ML-KEM-768"
```

### Task 5: Emitted-code listings and the scan

**Files:**
- Create: `spikes/remote-crypto/units.txt`
- Create: `spikes/remote-crypto/entries.txt`
- Create: `spikes/remote-crypto/callees.txt`
- Create: `spikes/remote-crypto/Warm.cs`
- Create: `spikes/remote-crypto/tools/disasm.sh`
- Create: `spikes/remote-crypto/tools/scan.py`
- Create: `spikes/remote-crypto/tools/test_scan.py`
- Create: `spikes/remote-crypto/results/windows/scan-windows-x64.tsv`
- Create: `spikes/remote-crypto/results/windows/classification-windows-x64.md`
- Create: `spikes/remote-crypto/results/windows/decision.md`
- Create: `spikes/remote-crypto/results/secret-rows.tsv`
- Modify: `spikes/remote-crypto/Program.cs`
- Modify: `spikes/remote-crypto/RemoteCryptoSpike.csproj`

**Interfaces:**
- Consumes: the kernels of Tasks 2 and 4, C1 (`Wide`), C3, C5, C6
- Produces: C7, C8 (`disasm.sh`, `scan.py`), C12

**Depends on:** Task 2, Task 3, Task 4
**Evaluation:** files 2 - spec 2 - coupling 1 - risk 0 = 5

- [ ] **Step 1: Write the failing test**

Each test feeds `scan.py` a fixture listing and a two-line `entries.txt` and `units.txt`; all fail today because `scan.py` does not exist.

- `spikes/remote-crypto/tools/test_scan.py::test_kinds` (unit): given a JIT-format fixture for the entry `X25519:ScalarMult51` at `Tier1` holding `jne`, `jmp`, `div rcx`, `mov rax, qword ptr [rdx+8*rcx]`, `lea rax, [rdx+8*rcx]`, `mov rax, qword ptr [rbp-0x10]` and `call [System.Math:BigMul(ulong,ulong,byref):ulong]`, with form `BigMul`, asserts exactly five rows for that function: `listed`, `jcc` (`jne`), `div`, `indexed` (the `mov` with two registers) and `call` naming `System.Math:BigMul`; `jmp`, `lea` and the constant-offset load produce none; every row carries compiler `jit`, tier `Tier1` and form `BigMul`.
- `::test_branch_free` (unit): given a fixture whose function holds only `mov`, `mul`, `add` and `ret`, asserts exactly one row, of kind `listed`.
- `::test_inlined_unit` (unit): given a fixture that lists the entry and no code for the unit `Field51:Mul`, asserts one row of kind `inlined` with function `Field51:Mul`, and exit 0.
- `::test_dumpbin` (unit): given a `dumpbin`-format fixture labelled `remote_crypto_spike_Spike_X25519__ScalarMult51:` holding `jb`, `idiv` and `call S_P_CoreLib_System_Math___BigMul_g__SoftwareFallback_48_0`, asserts rows `listed`, `jcc`, `div` and `call` with compiler `aot` and tier `-`.
- `::test_objdump` (unit): given an `objdump -M intel` fixture with the label form `0000000000401000 <remote_crypto_spike_Spike_X25519__ScalarMult51>:` holding `jae`, `mov rax,QWORD PTR [rdx+rcx*8]` and `call 401200 <S_P_CoreLib_System_Math__BigMul>`, asserts rows `listed`, `jcc`, `indexed` and `call`.
- `::test_missing_entry` (unit): given a listing with no code for an entry, asserts exit 1 and `scan: no listing for X25519:ScalarMult51`.
- `::test_tier0_only` (unit): given a `jit` fixture that holds the entry at `Tier0` alone, asserts exit 1 and `scan: no optimised listing for X25519:ScalarMult51`; the same fixture with a second listing at `Tier1` exits 0 and emits rows for both tiers.

- [ ] **Step 2: Run test to verify it fails**

Run: `python spikes/remote-crypto/tools/test_scan.py`
Expected: FAIL (import error).

- [ ] **Step 3: Implement**

1. `units.txt` per C7: for each field `Mul`, `Square`, `CSwap`; `X25519:LadderStep51`, `X25519:LadderStep26`; `Ntt:BarrettReduce`, `Ntt:MontgomeryReduce`, `Ntt:Forward`, `Ntt:Inverse`, `Ntt:BaseMul`, `Poly:Compress`, `Poly:Decompress`, `Poly:FromMessage`, `Poly:ToMessage`, `Poly:SampleCbd`, `MlKem768:SelectSecret`. Rename the kernels' methods to match where they differ. `entries.txt` per C7.
2. `Warm` (`warm`): calls every entry in a loop for at least 3 s each, sleeping 200 ms after the first 100 calls so the tiering delay elapses.
3. `disasm.sh` per C8. `jit`: runs the built executable, never `dotnet run`, with `DOTNET_JitDisasm` set to the method names of `entries.txt` and `units.txt`, `DOTNET_JitDisasmSummary=1` and `DOTNET_JitStdOutFile=<out>`; the second pass adds `DOTNET_ReadyToRun=0` and lists the names of `callees.txt`. `aot`: disassembles the whole binary and keeps the functions whose symbol holds an entry's or a unit's type and method, then, repeatedly, every function a kept one calls, until none is added.
4. `scan.py` per C8 and Step 1. Tier comes from the JIT listing's header (`Tier0`, `Tier1`, `Tier1-OSR`, `FullOpts`), `-` for AOT.
5. For each `Wide` form in turn (`dotnet build spikes/remote-crypto -c Release -p:Wide=<form>`, and the W-AOT publish of C2 with the same property): write `results/windows/jit-windows-x64-<form>.txt` and `aot-windows-x64-<form>.txt`, and append `scan.py`'s rows to `scan-windows-x64.tsv`. The ML-KEM and `Field26` functions do not depend on the form; scan them under `BigMul` only.
6. Classify by hand, in `classification-windows-x64.md`, every `jcc`, `div` and `indexed` row as public or secret with its reason (spec §5), and follow every `call` row to a leaf: a callee the listing holds is classified like any function; a runtime-library callee the JIT did not compile goes into `callees.txt`, is listed by the second pass and marked "read under `DOTNET_ReadyToRun=0`, not the precompiled bytes". Record which tiers appeared. Copy every secret row to `secret-rows.tsv` (C12).
7. Decide, in `decision.md`: the `Wide` form is the first of `BigMul`, `UInt128`, `Bmi2` with no secret row under either compiler; make it the csproj default. If every form has one and `Field26` has none, `Field51` fails: switch `Ed25519` to `Field26` and run `dotnet run --project spikes/remote-crypto -c Release -- vectors` (expected `ed25519: 5 ok`, `ed25519-reject: 10 ok`, `vectors: ok`). Then, at that one commit, record C12's Windows results: `vectors`, `probe`, `cost` and `throughput` in W-JIT, W-AOT and W-AOT-v3.

- [ ] **Step 4: Run test to verify it passes**

Run: `python spikes/remote-crypto/tools/test_scan.py`
Expected: 7 tests pass. `scan-windows-x64.tsv` holds a `listed` row for every entry under `jit` at an optimised tier and under `aot`, and a `listed` or `inlined` row for every unit; `classification-windows-x64.md` classifies every `jcc`, `div` and `indexed` row; the twelve files of C12's first group exist and each `vectors-<env>.txt` ends in `vectors: ok`.

- [ ] **Step 5: Commit**

```bash
git add spikes/remote-crypto
git commit -m "feat(remote-spike): list and scan emitted code"
```

### Task 6: Final measurements on the hosted runner

**Files:**
- Modify: `.github/workflows/remote-crypto-spike.yml`
- Modify: `spikes/remote-crypto/tools/check-run.sh`
- Create: `spikes/remote-crypto/tools/verdicts.py`
- Create: `spikes/remote-crypto/tools/test_verdicts.py`
- Create: `spikes/remote-crypto/results/classification-linux-x64.md`

**Interfaces:**
- Consumes: C3, C5, C6, C7, C8, C9, C10, C12
- Produces: C8 (`check-run.sh full`, `verdicts.py`), C10 (the full artifact), the Linux classification

**Depends on:** Task 1, Task 3, Task 4, Task 5
**Evaluation:** files 2 - spec 2 - coupling 1 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

- `spikes/remote-crypto/tools/check-run.sh::full` (integration): given a run id and an attempt, asserts everything `reference` asserts and that the artifact holds, for each of `L-JIT`, `L-AOT`, `L-AOT-v3`: `vectors-<env>.txt` ending in `vectors: ok`, `probe-<env>.txt`, `cost-<env>.json` with every op of C5 that is not `-platform`, and `throughput-<env>.json` with a `platform` row or a `"platform":"unsupported"` field; and `cost-cold-L-JIT.json`, `jit-linux-x64.txt`, `jit-linux-x64.txt.r2r0.txt`, `aot-linux-x64.txt`, and a `scan-linux-x64.tsv` with a `listed` row for every entry of `entries.txt` under `jit` and under `aot`; prints `check-run: ok`; fails today because the artifact holds only the reference files.
- `spikes/remote-crypto/tools/test_verdicts.py::test_cost_ratio` (unit): given two attempt directories where the four ops sum to 500 microseconds in L-AOT and L-JIT and `sshMs.median` is 2 (milliseconds, so 2,000 microseconds), asserts the row `cost-1-2	pass	0.250	0.25`; with a sum of 501, `fail`.
- `::test_throughput` (unit): given download 100 and upload 100 MiB/s and a best combination with `openMiBs` 150 and `sealMiBs` 150 in L-JIT and L-AOT, asserts `measurement-3	pass`; with `openMiBs` 149 in L-AOT, `fail`; and a combination that is best at opening but below 150 at sealing does not pass.
- `::test_field_choice` (unit): given `secret-rows.tsv` naming a `Field51` function, asserts the cost row uses the `x25519-26` ops; given secret rows in both fields, asserts `measurement-1	fail`.
- `::test_mlkem_secret_row` (unit): given a secret row in an `Ntt`, `Poly` or `MlKem768` function, asserts `measurement-4	fail`.
- `::test_inconclusive` (unit): given attempts whose measurement 3 verdicts differ, asserts `measurement-3	inconclusive`.
- `::test_vector_failure` (unit): given a `vectors-L-AOT.txt` holding `x25519-51: FAIL`, asserts `measurement-1	fail`.

All six fail today because `verdicts.py` does not exist.

- [ ] **Step 2: Run test to verify it fails**

Run: `bash spikes/remote-crypto/tools/check-run.sh <Task 1's run id> 1 full` and `python spikes/remote-crypto/tools/test_verdicts.py`
Expected: exit 1 naming `vectors-L-JIT.txt`; the Python tests fail on import.

- [ ] **Step 3: Implement**

1. The `linux` job gains, before `reference.sh`: `dotnet build spikes/remote-crypto -c Release`, `dotnet publish spikes/remote-crypto -c Release -r linux-x64 -p:PublishAot=true -o "$RUNNER_TEMP/aot"` and the same with `-p:IlcInstructionSet=x86-64-v3 -o "$RUNNER_TEMP/aot-v3"`; then for each environment `vectors` (the job fails on a non-zero exit) and `probe`; after `reference.sh`, `cost` and `throughput` per environment, and for L-JIT `cost --cold` in five fresh processes, merged to the per-op median by a short Python step; then `disasm.sh jit` on the built executable (both passes), `disasm.sh aot` on the default publish, and `scan.py` on each with the form of `decision.md`. Each step has `timeout-minutes`; the job's is 60. Artifact names per C10.
2. `check-run.sh full` per Step 1.
3. `verdicts.py` per C8: reads both attempt directories, C12's Windows `vectors` files and `secret-rows.tsv`, and prints tab-separated rows `<id>	<verdict>	<number>	<bar>` for `measurement-1`, `cost-1-2`, `measurement-3` (then one row per build, `measurement-3-<env>`, naming the cheapest passing combination) and `measurement-4`, by the rules of Task 7 Step 2. The cheapest combination is the first passing one in the order scalar, `v128`, `v256`, then `poly1305-26` before `poly1305-64`.

- [ ] **Step 4: Push, run twice, verify**

1. Commit `.github/workflows/remote-crypto-spike.yml` and `spikes/remote-crypto` as `chore(remote-spike): add final measurements`, then `ALLOW_PUSH=1 git push origin feat/remote-spike`; wait with a background `gh run watch <id> --exit-status` under a 4,000 s timeout; `gh run rerun <id>`; wait again.
2. Run: `bash spikes/remote-crypto/tools/check-run.sh <id> 1 full` and `bash spikes/remote-crypto/tools/check-run.sh <id> 2 full` — Expected: `check-run: ok` twice.
3. If `vectors` failed in a Linux environment while C12's Windows file for the same group says `ok`, stop the run (spec §8): `scripts/auto-run stop --reason "vector <group> fails on <env> only"`.
4. Classify every `jcc`, `div` and `indexed` row of `scan-linux-x64.tsv` in `classification-linux-x64.md` as public or secret with its reason, following every `call` row to a leaf through the listing and the `.r2r0.txt` pass; append the secret rows to `secret-rows.tsv`. A runtime callee that neither listing holds is named in the file as not read (the note's part 6); it costs no further push.
5. Run: `python spikes/remote-crypto/tools/verdicts.py spikes/remote-crypto/results/<id>-1 spikes/remote-crypto/results/<id>-2 spikes/remote-crypto/results/secret-rows.tsv`. Only if `measurement-3` is `fail` (not `inconclusive`): build the vector Poly1305 the spec's §3.2 allows, `Cipher/Poly1305Vec.cs` (five 26-bit limbs, `Vector128<ulong>`, two blocks per iteration, the same `Init`, `Update`, `Finish`), with a group `poly1305-vec` that asserts the RFC 8439 §2.5.2 tag and agreement with `poly1305-26` on the 1,000 inputs of `poly1305-agree` (`poly1305-vec: 1001 ok`) and its `throughput` rows; verify with the Task check and `corrupt-all.sh`; commit, push once, run twice, and repeat items 2 and 5. The second result stands whatever it is.

- [ ] **Step 5: Commit**

```bash
git add spikes/remote-crypto
git commit -m "chore(remote-spike): record final runs"
```

The note's "head commit" is the pushed commit the two attempts ran on, not this results commit.

### Task 7: Findings note and the register row

**Files:**
- Create: `docs/dforge/notes/2026-12-08-remote-crypto-spike.md`
- Modify: `docs/dforge/registers/2026-12-07-remote.md`
- Modify: `docs/dforge/specs/2026-12-07-remote-module-design.md`

**Interfaces:**
- Consumes: C8 (`verdicts.py`), C9, C10, C12, the two classification files
- Produces: C11

**Items:** 2
**Depends on:** Task 6
**Evaluation:** files 1 - spec 1 - coupling 1 - risk 0 = 3

- [ ] **Step 1: Covered by Task 6's test `test_cost_ratio`**

The fault this task could add is a verdict in the note that the result files do not give. `test_verdicts.py` pins the arithmetic, and Step 4 compares the note's table with `verdicts.py`'s output line by line.

- [ ] **Step 2: Write the note**

The seven parts of spec §7, in its order. Part 1 is `verdicts.py`'s output, whose rules are these, each computed for both attempts of the final run and **inconclusive** when the attempts disagree:

1. `measurement-1`: fail when a vector group of `x25519-*` failed in any of the four environments, or when both field candidates have a row in `secret-rows.tsv`; else pass.
2. `cost-1-2`: with the fastest field candidate that has no secret row, `keygen + agree + sign + verify` in microseconds over `sshMs.median` times 1,000, for L-AOT and L-JIT; pass when both are at most 0.25; the number shown is the larger. The cold L-JIT sum is reported beside it in part 2.
3. `measurement-3`: per build, pass when one runnable combination has `openMiBs` at least 1.5 times `sftpDownloadMiBs.median` and `sealMiBs` at least 1.5 times `sftpUploadMiBs.median`; the measurement passes when L-JIT and L-AOT both pass; L-AOT-v3 is reported.
4. `measurement-4`: fail when an `mlkem768-*` group failed or an `Ntt`, `Poly` or `MlKem768` function has a secret row; else pass. Costs beside `MLKem` where supported.

Part 4 gives the probe output of C12's three Windows files, the three runner files and the macOS file. Part 5 states, from the data: the field and Poly1305 representation row 4 should take; each construct a compiler turned into a branch, a call or a division, with the `Wide` form that avoids it; whether a platform lacks both `MLKem` and SHA-3 or SHAKE (so a Keccak kernel is owed); whether R7(a) must be restated for ChaCha20; and whether Task 6 Step 4.5 built the vector Poly1305 and what it changed. Part 6 adds to the spec's list: the `Wide` forms were read on Windows only, and any runtime callee named as not read.

- [ ] **Step 3: Register and programme spec**

1. `scripts/register set docs/dforge/registers/2026-12-07-remote.md 2 done --note "<the four verdicts>; findings: docs/dforge/notes/2026-12-08-remote-crypto-spike.md"` (run it in the background with a 560 s timeout; it is slow on this host).
2. In the programme spec's `## Riskiest assumption`, after the paragraph that begins "Not yet shown", add one sentence: `Row 2's spike measured these on 2026-12-<day> (docs/dforge/notes/2026-12-08-remote-crypto-spike.md): <the four verdicts>.`

- [ ] **Step 4: Verify the note against the results**

Run: `python spikes/remote-crypto/tools/test_verdicts.py` (expected: 6 tests pass), then `verdicts.py` as in Task 6 Step 4.5 and compare each of its rows with the note's verdict table; open the result file behind every other number of parts 2 and 4 and compare. Run `bash spikes/remote-crypto/tools/check-run.sh <id> 1 full` and `... 2 full` once more: `check-run: ok` twice.

- [ ] **Step 5: Commit, then bring the documents to `feat/remote`**

```bash
git add -f docs/dforge
git commit -m "docs(remote-spike): record the spike findings"
git switch feat/remote
git checkout feat/remote-spike -- docs/dforge
git commit -m "docs(remote): record the crypto spike findings"
git diff --name-only 5f3459839..feat/remote
git merge-base --is-ancestor feat/remote-spike feat/remote; echo "ancestor=$?"
git ls-files 'src/*.csproj' | LC_ALL=C sort | diff - tools/gates/src-projects.txt && echo "no new project"
git switch feat/remote-spike
```

Expected: every path of the diff begins `docs/dforge/`; `ancestor=1`; `no new project`.
