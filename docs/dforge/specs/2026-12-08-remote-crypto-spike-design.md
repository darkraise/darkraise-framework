# Remote crypto spike: hand-written kernels under the JIT and NativeAOT — design

**Written 2026-12-08.** Remote programme, register row 2 (`docs/dforge/registers/2026-12-07-remote.md`).
darkraise-framework at `5f3459839` (branch `feat/remote`). It answers the riskiest assumption of
`docs/dforge/specs/2026-12-07-remote-module-design.md` (the programme spec) before row 4's spec is written.

**Execution strategy:** sequential — inline execution

**Depth:** light — asked

## Decisions

Every clarifying question and approach choice, with the owner's answer (2026-12-08).

1. **Flow.** Asked: the full dforge flow, or fast mode. Owner: **"Full dforge flow (Recommended)"**.
2. **Where the Linux numbers are taken.** Three of the bars compare against OpenSSH on Linux x64 on the same
   machine. Offered: the WSL distribution `dev` on the dev host, WSL plus one hosted run, or the hosted runner
   alone. Owner: **"Hosted runner only"**, whose option read: "Nothing is installed in WSL; every Linux number
   comes from a pushed branch on ubuntu-24.04. Slow to iterate: each change is a push and a CI run." That answer
   is the consent to push the spike branch with `ALLOW_PUSH=1` (§6.2); it covers that branch and nothing else.
3. **Where the throwaway code lives.** Owner: **"Unmerged branch here (Recommended)"**: a branch cut from
   `feat/remote` in this worktree, one standalone console project outside the solution, never merged; only
   documents reach `feat/remote`.
4. **Architectures of the emitted-code reading.** Owner: **"x64 only (Recommended)"**: Windows x64 and Linux x64,
   both compilers. arm64 is a stated limit, left to row 4's review gate.

Decided by the author, each open to change at the spec review:

5. **Two representations where a 128-bit product is needed.** A probe on 2026-12-08 (Riskiest assumption) showed
   the default NativeAOT build compiling `(UInt128)a * b` into a call to `Math.BigMul`'s software fallback, not
   one `mul`. The spike therefore builds the curve25519 field and Poly1305 each twice (§3.2), so row 4 learns
   which form every compiler turns into constant-time, fast code. This is the one place the spike builds more
   than the cheapest thing that could pass.
6. **Which build the throughput bar is judged on.** The programme spec says "under the JIT and as a NativeAOT
   binary". The default NativeAOT build reaches 128-bit vector paths only (`CLAUDE.md`), and it is what a consumer
   gets without setting an instruction set. Measurement 3 passes when the JIT and the default NativeAOT build both
   pass; the `x86-64-v3` build is reported beside them.
7. **The branch is named `feat/remote-spike`.** The standing rule allows a push of a `feat/**` branch for CI and
   of nothing else.
8. **No timing library.** Costs are taken with `Stopwatch`; the project has no package reference.

Answered at the spec review (2026-12-08):

9. **The macOS probe job** (A9). Asked whether one extra `macos-latest` job that runs only the probe is wanted,
   given the x64-only answer of decision 4. Owner: **"Right"**.
10. **Approval.** Owner: **"Approve and run unattended"**.

Finish and worktree follow the repository's standing rules (`CLAUDE.md`: keep the branch at the end of a plan; the
workspace is the worktree) and were not asked. No separate early-CI question was asked: nothing of this plan runs
in `ci.yml` (the spike branch is excluded from it, §6.2, and `feat/remote` receives documents only), and the
pushes the plan does make are the ones decisions 2 and 10 consent to. The line below records that consent in the
form an unattended run reads: it covers the pushes of `feat/remote-spike` and the reruns of its own workflow that
§6.2 lists, starting after the first task, and no dispatch of `ci.yml`.

Early CI: first — consented 2026-12-08

Finish: keep

Worktree: in-place

## 1. Goal

Find out, before row 4's spec is written, whether the cryptography .NET 10 lacks can be written by hand in C#:
correct, constant-time in the code the compilers actually emit, and fast enough for R7. The output is an answer:
four measurements, each with the verdict the programme spec's bars give it, and what row 4's spec should take from
them. The code is throwaway.

## 2. Scope

In: one console project that implements X25519, Ed25519, ChaCha20 and Poly1305 in OpenSSH's construction, and
ML-KEM-768, well enough to pass their published vectors; the four measurements of §4; the reading of §5; a platform
probe (§4.5); one findings note; the register row's close.

Out, each left to the row that owns it:

- Any code under `src` or `tests`, any solution entry, any guard, gate or `CLAUDE.md` change (row 4).
- The Project Wycheproof vector sets, the cross-check of managed ML-KEM against `MLKem`, and the differential test
  against `ssh-keygen` (row 4, programme spec §4.5).
- Interoperability with a real server, and OpenSSH's construction proved against OpenSSH (row 5).
- arm64, in emitted code and in cost (decision 4).
- The emitted code of Ed25519, ChaCha20 and Poly1305. The programme spec asks for it for the X25519 field
  arithmetic and ML-KEM only; Ed25519 shares the field, and the Remote review gate (R26) reads the rest.
- AES-CTR, bcrypt-pbkdf, Argon2 and BLAKE2b.

## 3. What is built

### 3.1 The project

`spikes/remote-crypto/RemoteCryptoSpike.csproj` on the branch `feat/remote-spike`: `net10.0`, an executable, no
package reference, not in `Darkraise Framework.slnx`, no reference to `Darkraise.csproj`. A `README.md` beside it
says the code is an unreviewed throwaway that nothing may copy into `src` without row 4's tests and the Remote
review gate. The executable has one command per job:

| Command | What it does |
|---|---|
| `vectors [--corrupt <group>]` | Checks every vector group of §4, prints the count per group, exits non-zero naming the group and case on a mismatch. `--corrupt` alters one byte of one expected value in the named group first. |
| `probe` | Prints `IsSupported` for `MLKem`, `ChaCha20Poly1305`, `SHA3_256`, `SHA3_512`, `Shake128`, `Shake256`, the vector widths the process sees, and the runtime and OS versions. |
| `cost [--cold]` | The per-operation costs of §4.1, §4.2 and §4.4 as JSON. `--cold` times the first call of each operation and nothing else. |
| `throughput` | §4.3 as JSON. |
| `warm` | Calls every unit of §5 long enough for the JIT to emit each tier it has for them. |

### 3.2 Kernels and their candidates

- **Curve25519 field, twice:** five 51-bit limbs with 64-by-64-to-128-bit products, and ten limbs of 25 and 26
  bits with 32-by-32-to-64-bit products. The first is written with each way C# has to ask for the wide product
  that the compilers accept (`Math.BigMul`, `UInt128`, and the `X86Base` or `Bmi2` intrinsic where the runtime
  has it), so the note can say which one each compiler turns into a single multiply instruction.
- **X25519:** the RFC 7748 Montgomery ladder over each field candidate, the conditional swap written with a mask.
- **Ed25519:** over the field candidate that passes §5. Signing is constant-time in shape (a fixed-base table read
  by scanning every entry, never by a secret index; the nonce reduced modulo the group order without a branch on
  it); verification handles public values and may be variable-time. SHA-512 is the platform's.
- **ChaCha20:** a scalar path, a 128-bit path and a 256-bit path, as the SIMD rule will require of row 4.
- **Poly1305, twice:** 64-bit limbs with 128-bit products, and five 26-bit limbs with 64-bit products. A vector
  Poly1305 is written only if the scalar ones miss the bar of §4.3.
- **The OpenSSH construction** (`PROTOCOL.chacha20poly1305`): two ChaCha20 keys, the length encrypted with the
  first, the Poly1305 key taken from block 0 of the second, the payload from block 1, the tag over the encrypted
  length and payload, compared with `CryptographicOperations.FixedTimeEquals` before decryption.
- **ML-KEM-768** (FIPS 203): key generation, encapsulation and decapsulation with implicit rejection. Compression
  and message decoding use a multiply and a shift, never a division. SHA-3 and SHAKE are the platform's.

## 4. The measurements

Environments: **W-JIT** and **W-AOT** on the dev host (Windows x64, i9-13900K); **L-JIT** and **L-AOT** on the
hosted `ubuntu-24.04` runner. AOT means the default instruction set; **L-AOT-v3** and **W-AOT-v3** are the same
publish with `-p:IlcInstructionSet=x86-64-v3`. A cost is the median of five batches of at least 0.5 s each, after a
warm-up batch, reported with the fastest and slowest batch.

### 4.1 X25519

Vectors: RFC 7748 §5.2, both single-shot vectors and the iterated result after 1 and after 1,000 iterations, and
the Diffie-Hellman vector of §6.1; for each field candidate. Cost: one key generation (the ladder on the base
point) and one agreement, in microseconds, per candidate and environment. Emitted code: §5.

Fails when a vector fails in any of the four environments, or by the rule of §5.

### 4.2 Ed25519

Vectors: the five of RFC 8032 §7.1 (key generation, signature and verification for each). Cost: one signature and
one verification, per environment.

The bar, shared with §4.1: on the runner, a loopback `sshd` of the runner's own OpenSSH package is started on
127.0.0.1 with an Ed25519 host key, and `ssh` connects in batch mode with an Ed25519 user key and
`KexAlgorithms=curve25519-sha256`, runs `true` and exits; its wall time is the median of 30 runs after 3 discarded
ones. The command includes one session and one command beyond connecting and authenticating; the note says so. The
measurement passes when key generation + agreement + signature + verification, with the fastest field candidate
that passes §5, is at most 0.25 times that median in L-AOT and, after warm-up, in L-JIT. `cost --cold` in L-JIT
(the first call in a fresh process, median of five processes) is reported beside it without a bar: it is what a
JIT host's first connection pays.

### 4.3 ChaCha20-Poly1305 in OpenSSH's construction

Vectors, for the parts: RFC 8439 §2.3.2 and §2.4.2 for ChaCha20 on every path the environment can run, §2.5.2 for each Poly1305
candidate, and §2.8.2 for the two composed as the standard AEAD; where `ChaCha20Poly1305.IsSupported`, the
composed AEAD equals the platform's on 1,000 random inputs of 0 to 40,000 bytes. The OpenSSH construction itself
has no published vector; it is written from the protocol text and proved by row 5.

Throughput: sealing and opening packets of 32,768 payload bytes, at least 1 GiB per batch, in MiB/s, for each
ChaCha20 path the environment can run and each Poly1305 candidate, in L-JIT, L-AOT and L-AOT-v3 (and reported for
the Windows environments), with the platform's `ChaCha20Poly1305` encrypting and decrypting the same buffers
beside it.

The reference: against the `sshd` of §4.2, `sftp` with `-c chacha20-poly1305@openssh.com` downloads a 1 GiB file
from tmpfs to `/dev/null` and uploads one from tmpfs to tmpfs. A rate is 1 GiB over the command's wall time less
the `ssh` median of §4.2; each is the median of five.

Passes when, in L-JIT and in L-AOT, opening runs at 1.5 times the download rate or more and sealing at 1.5 times
the upload rate or more, with the fastest combination that environment can run. L-AOT-v3 gets its own verdict,
reported. The note names the cheapest combination that passes in each build.

### 4.4 ML-KEM-768

Vectors: NIST's ACVP files for FIPS 203, `ML-KEM-keyGen-FIPS203` and `ML-KEM-encapDecap-FIPS203`
(`usnistgov/ACVP-Server`, `gen-val/json-files`, pinned to one commit the note names): every ML-KEM-768 case of
both, the invalid-ciphertext decapsulation cases included. FIPS 203 itself prints no vectors; these are the ones
its validation programme uses. Cost: key generation, encapsulation and decapsulation, per environment, beside
`MLKem` where it is supported; no bar (R7(c)'s ML-KEM run has none). Emitted code: §5.

Fails when a vector fails in any of the four environments, or by the rule of §5.

### 4.5 Platform probe

`probe` runs in the four environments. Managed ML-KEM is the fallback for platforms without `MLKem`, and it needs
SHA-3 and SHAKE; where a platform lacks those too, row 4 owes a Keccak kernel the programme spec does not list.
The research found macOS without `MLKem`, so the workflow of §6.2 also runs `probe`, and nothing else, on
`macos-latest` (A9).

## 5. Reading the emitted code

**Units.** X25519, per field candidate: field multiplication, squaring, the conditional swap, the ladder step.
ML-KEM: Barrett reduction, Montgomery reduction, the NTT and inverse NTT butterflies, base-case multiplication,
compression, message encoding and decoding, centred-binomial sampling, and the select between the shared secret
and the implicit-rejection value.

**Listings.** Under the JIT, `DOTNET_JitDisasm` with `DOTNET_JitDisasmSummary=1` and `DOTNET_JitStdOutFile`, on
the release runtime, around a `warm` run: every version the JIT emitted of a unit is read, Tier0 included, and
the note lists which tiers appeared. For NativeAOT, the published binary is disassembled by symbol (`dumpbin
-disasm` beside the PDB on Windows, `objdump -d` of the unstripped binary on Linux). A unit that was inlined is
read where its code landed. Every call a unit makes is followed to a leaf; a callee in the runtime's own library
that the JIT did not compile (precompiled code) is named in the note and read in the form the JIT emits under
`DOTNET_ReadyToRun=0`, marked as not the precompiled bytes.

**Scan and classification.** A script lists, per unit, compiler, tier and operating system: every conditional
jump, every `div` and `idiv`, and every memory operand that has an index register (a base plus a scaled index).
Each entry is then classified by hand as **public** (a loop counter, a bounds
check on a public index, a stack probe, a GC poll, a table indexed by a loop counter) or **secret** (its
condition, operand or index derives from the scalar, a field element, a secret coefficient or the comparison
result of decapsulation), with the instruction quoted.

**Rule.** A measurement fails when any entry of any of its units, under either compiler on either operating
system, is classified secret. A candidate that fails is reported with the construct that caused it and is not
used for a cost bar; X25519 fails only when both field candidates fail.

## 6. Where it runs

### 6.1 The dev host

W-JIT, W-AOT and W-AOT-v3: `vectors`, `probe`, `cost`, `throughput` and the two listings, run directly. Builds
take an explicit timeout and end with `dotnet build-server shutdown`. No OpenSSH comparison is made on Windows, so
the Windows numbers carry no bar.

### 6.2 The hosted runner

On `feat/remote-spike` only:

- `.github/workflows/remote-crypto-spike.yml`, triggered by a push to `feat/remote-spike`: one `ubuntu-24.04` job
  and one `macos-latest` job. A push-triggered workflow is read from the pushed commit, so it needs no copy on
  `master`.
- `ci.yml`'s push filter gains `"!feat/remote-spike"`, so a throwaway push does not start the portable suite.

The Linux job installs `openssh-server` when `sshd` is absent, publishes the project three ways (JIT build,
NativeAOT, NativeAOT `x86-64-v3`), runs `vectors` and `probe` in each, starts the loopback `sshd` with keys made
in the job's temporary directory, takes the `ssh` and `sftp` references, runs `cost` and `throughput`, writes the
two listings, stops `sshd` in an `always()` step, and uploads one artifact, `remote-crypto-spike`: the JSON
reports, the listings, and a host file (processor model and flags, core count, kernel, `ssh -V`, `dotnet --info`).
The macOS job runs `probe` under the JIT and uploads its output.

Pushes use `ALLOW_PUSH=1` under decision 2 and are kept to those the work needs: one for the reference
measurements alone (Riskiest assumption), one for the final measurements, and one per correction between them.
The final commit's Linux job is run twice (`gh run rerun`); the note reports both. Each artifact is downloaded
with `gh run download` and committed under `spikes/remote-crypto/results/<run id>/` on the spike branch.

The remote branch stays after the spike. Deleting it is the owner's.

## 7. Output

One note, `docs/dforge/notes/2026-12-08-remote-crypto-spike.md`, holding:

1. the verdict table, four rows: measurement 1 (vectors and emitted code), the cost of measurements 1 and 2
   together, measurement 3, and measurement 4; each **pass**, **fail** or **inconclusive**, with the number and
   the bar beside it where it has one;
2. per measurement, the numbers of §4 for every environment and candidate, with the spread;
3. the emitted-code table of §5 and, for every entry classified secret, the listing excerpt;
4. the probe's output per platform;
5. **for row 4's spec**: the representation each kernel should take and why, every construct a compiler turned
   into a branch, a call or a division, the cheapest ChaCha20 and Poly1305 combination that meets the bar in each
   build, whether a Keccak kernel is owed, and whether R7(a) must be restated for ChaCha20;
6. **not shown**: arm64, the Wycheproof edge cases, interoperability with OpenSSH, the precompiled bytes of
   runtime-library callees, and the hosted runner's OpenSSH version where it differs from the one R7(a) is later
   measured against;
7. the spike branch's head commit and the workflow run ids.

Register row 2 moves to `done` with the note's path. The programme spec's Riskiest assumption section gains one
sentence that cites the note and its four verdicts; nothing else in that spec changes here. A bar that fails is
the owner's to act on at row 4's spec review, as the programme spec already says for measurement 3.

## 8. What a result means

- A failed bar is a finding, recorded with its evidence. It is not a defect of the spike, and the spike does not
  tune a kernel past the candidates of §3.2 to turn a fail into a pass.
- A verdict is **inconclusive** when the two runs of the final commit disagree about it.
- A vector that cannot be made to pass in one environment while it passes in another stops the plan: that is a
  compiler difference the owner hears about before anything else is measured.

## 9. Delivery

The spec and the plan are committed on `feat/remote`. `feat/remote-spike` is cut from it in this worktree, and
every commit of the plan's run lands there. The last task switches back to `feat/remote` and brings over only the
paths under `docs/dforge` (`git checkout feat/remote-spike -- docs/dforge`), then commits; the branch is never
merged. The worktree ends on `feat/remote`. The gates of `docs/dforge/gates.md` guard a merge and do not apply to
a branch that is never merged; `feat/remote` after the spike differs from before it by documents only.

## Acceptance

A1. [test, high] `vectors` exits 0 in W-JIT, W-AOT, L-JIT and L-AOT, having checked the groups of §4.1 to §4.4 (RFC 7748 for each field candidate, RFC 8032 §7.1, RFC 8439 for every ChaCha20 path the environment can run and each Poly1305 candidate, and every ML-KEM-768 case of both ACVP files), and prints the number of cases per group.
A2. [test, neg, high] For each vector group in turn, `vectors --corrupt <group>` exits non-zero and names that group.
A3. [test, neg, high] Verification returns false for each RFC 8032 §7.1 signature with one bit flipped in the signature and with one bit flipped in the message, and opening a sealed packet of the OpenSSH construction with one tag bit flipped fails without writing plaintext.
A4. [demo, neg, high] The note's emitted-code table has a row for every X25519 unit of §5, for each field candidate, under the JIT at every tier it emitted and under NativeAOT, on Windows x64 and Linux x64; each row gives where the code landed and its counts of conditional jumps, divisions and indexed memory operands, every entry is classified public or secret with its reason, and measurement 1's verdict is fail when both candidates have a secret entry.
A5. [demo, neg, high] The same table has a row for every ML-KEM unit of §5 in the same four compiled forms, and measurement 4's verdict is fail when any entry is classified secret.
A6. [demo, high] The note gives, per environment and field candidate, the cost of X25519 key generation and agreement and of an Ed25519 signature and verification; the median, fastest and slowest `ssh` wall time of §4.2 with the runner's OpenSSH version; the ratio of the four operations to that median in L-AOT and L-JIT; the cold L-JIT cost; and a verdict that is pass only when both ratios are at most 0.25.
A7. [demo, high] The note gives sealing and opening throughput on 32,768-byte packets for every ChaCha20 path and Poly1305 candidate in L-JIT, L-AOT and L-AOT-v3, the platform's `ChaCha20Poly1305` beside them, the `sftp` download and upload rates of §4.3, and a verdict per build that is pass only when opening reaches 1.5 times the download rate and sealing 1.5 times the upload rate; measurement 3 passes only when L-JIT and L-AOT both do.
A8. [demo, high] The note gives the cost of managed ML-KEM-768 key generation, encapsulation and decapsulation in the four environments, and of `MLKem` wherever `probe` reports it supported.
A9. [demo, confirmed] The note gives `probe`'s output for the dev host, the `ubuntu-24.04` runner and a `macos-latest` runner, and says whether a platform lacks both `MLKem` and SHA-3 or SHAKE.
A10. [demo, high] The note holds the seven parts of §7, register row 2 is `done` with the note's path, and the programme spec's Riskiest assumption section cites the note and its four verdicts.
A11. [demo, high] The final commit's Linux job ran twice, the note reports both runs' numbers, and a verdict the two runs disagree about is recorded as inconclusive.
A12. [test, neg, high] After the spike, `feat/remote` differs from `5f3459839` only in paths under `docs/dforge`, `feat/remote-spike` is not an ancestor of `feat/remote`, and gate 2's command prints `no new project` on `feat/remote`.
A13. [test, neg, high] For a pushed head of `feat/remote-spike`, `gh run list` shows a run of the workflow `Remote crypto spike` and no run of `CI`.

## Riskiest assumption

That a hosted runner gives OpenSSH reference numbers steady enough to judge a 1.5-times and a 0.25-times bar. The
owner chose the hosted runner as the only Linux machine (decision 2), and the programme spec (§3.1, R7) records
that its noise is not known for these rows. If the `sftp` rate moves by a large fraction between two runs of the
same commit, measurement 3's verdict means nothing wherever the kernel lands near the bar.

unverified — the plan's first task verifies it: the first push carries the workflow with the OpenSSH reference
steps alone (no kernel code), and its Linux job is run twice. That also shows the three things the rest depends
on there: that `sshd` starts on the runner, that `sftp` reads from tmpfs to `/dev/null`, and that a workflow
living only on the branch runs while `CI` does not. If the two runs' median `sftp` rates differ by more than 20%
of the lower one, the plan stops and the owner chooses between more repetitions, a second machine, and accepting
inconclusive verdicts.

Shown on 2026-12-08, on the dev host with SDK 10.0.404, by a scratch project outside the repository (two
methods, one a 64-by-64-to-128-bit product written with `UInt128`):

- The JIT's code can be listed on the release runtime. `DOTNET_JitDisasm="MulHigh Select"` with
  `DOTNET_JitDisasmSummary=1` and `DOTNET_JitStdOutFile` printed each method with its tier. A run of 200,000
  calls ended with Tier0 listed alone, so `warm` must run long enough for promotion; and the Tier0 code calls
  `System.UInt128:op_Multiply` instead of emitting a multiply, so a reading that stops at the unit's own listing
  misses code.
- NativeAOT code can be listed by symbol. `dotnet publish -r win-x64 -p:PublishAot=true`, then `dumpbin
  -disasm:nobytes` of the executable beside its PDB, labels `probe_Probe__MulHigh`. Its body calls
  `S_P_CoreLib_System_Math___BigMul_g__SoftwareFallback_48_0` and
  `S_P_CoreLib_System_UInt128__op_UnsignedRightShift`: the default NativeAOT build did not turn the product into
  one `mul`. This is why decision 5 builds two representations.
- On that machine `MLKem`, `ChaCha20Poly1305`, `SHA3_256`, `SHA3_512`, `Shake128` and `Shake256` all report
  supported.

Not shown: the same two listings on Linux (`objdump` on the runner), which the plan's second push shows first.
