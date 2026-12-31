# Remote test servers — what the CI servers offer

Plan `docs/dforge/plans/2026-12-09-remote-test-servers.md`, spec `docs/dforge/specs/2026-12-09-remote-test-servers-design.md`.

## The first run

- Run 48244738848 (push of `e5cf8b2` to `feat/remote`, 2026-12-09, `ubuntu-24.04`).
- Both caches missed: the `remote-tools` and `remote-images` caches were created by this run.
- `Start remote servers`, uncached (three builds from the pinned tarballs, start, identification check, key and
  password proofs): **101 s** (06:40:46Z to 06:42:27Z), against the 90-minute limit of the Linux job of that day. Since
  2026-12-22 the Remote steps are a job of their own, `remote`, bounded at 15 minutes.
- `tools/remote/offers.json` is the run's scanned file, copied unchanged.

## Per server

Lists are in the server's order. The key exchange list keeps the pseudo-names the server sends (`ext-info-s`,
`kex-strict-s-v00@openssh.com`, `kexguess2@matt.ucc.asn.au`).

### openssh-10.6

| | |
|---|---|
| Identification | `SSH-2.0-OpenSSH_10.6` |
| Key exchange | mlkem768x25519-sha256, sntrup761x25519-sha512, sntrup761x25519-sha512@openssh.com, curve25519-sha256, curve25519-sha256@libssh.org, ecdh-sha2-nistp256, ecdh-sha2-nistp384, ecdh-sha2-nistp521, ext-info-s, kex-strict-s-v00@openssh.com |
| Host keys | rsa-sha2-512, rsa-sha2-256, ecdsa-sha2-nistp256, ssh-ed25519 |
| Ciphers | chacha20-poly1305@openssh.com, aes128-gcm@openssh.com, aes256-gcm@openssh.com, aes128-ctr, aes192-ctr, aes256-ctr |
| MACs | umac-64-etm@openssh.com, umac-128-etm@openssh.com, hmac-sha2-256-etm@openssh.com, hmac-sha2-512-etm@openssh.com, hmac-sha1-etm@openssh.com, umac-64@openssh.com, umac-128@openssh.com, hmac-sha2-256, hmac-sha2-512, hmac-sha1 |
| Strict key exchange | yes |
| Shared with `Modern` | key exchange: all six of `Modern`; host keys: rsa-sha2-512, rsa-sha2-256, ecdsa-sha2-nistp256, ssh-ed25519; ciphers: chacha20-poly1305, both AES-GCM, aes128-ctr and aes256-ctr (with both SHA-2 ETM MACs) |

### openssh-8.9

| | |
|---|---|
| Identification | `SSH-2.0-OpenSSH_8.9` |
| Key exchange | curve25519-sha256, curve25519-sha256@libssh.org, ecdh-sha2-nistp256, ecdh-sha2-nistp384, ecdh-sha2-nistp521, sntrup761x25519-sha512@openssh.com, diffie-hellman-group-exchange-sha256, diffie-hellman-group16-sha512, diffie-hellman-group18-sha512, diffie-hellman-group14-sha256 |
| Host keys | rsa-sha2-512, rsa-sha2-256, ecdsa-sha2-nistp256, ssh-ed25519 |
| Ciphers | chacha20-poly1305@openssh.com, aes128-ctr, aes192-ctr, aes256-ctr, aes128-gcm@openssh.com, aes256-gcm@openssh.com |
| MACs | the same ten as openssh-10.6 |
| Strict key exchange | no (Terrapin-Scanner reports it vulnerable) |
| Shared with `Modern` | key exchange: curve25519 under both names and the three NIST ECDH methods (no ML-KEM); host keys: as openssh-10.6; ciphers: both AES-GCM, aes128-ctr and aes256-ctr — chacha20-poly1305 is offered but never negotiated without strict key exchange |

### dropbear-2026.94

| | |
|---|---|
| Identification | `SSH-2.0-dropbear_2026.94` |
| Key exchange | sntrup761x25519-sha512, sntrup761x25519-sha512@openssh.com, mlkem768x25519-sha256, curve25519-sha256, curve25519-sha256@libssh.org, ecdh-sha2-nistp521, ecdh-sha2-nistp384, ecdh-sha2-nistp256, diffie-hellman-group14-sha256, kexguess2@matt.ucc.asn.au, kex-strict-s-v00@openssh.com |
| Host keys | ssh-ed25519, ecdsa-sha2-nistp256, rsa-sha2-256 |
| Ciphers | chacha20-poly1305@openssh.com, aes256-ctr, aes128-ctr |
| MACs | hmac-sha2-256 |
| Strict key exchange | yes |
| Shared with `Modern` | key exchange: all six of `Modern`; host keys: ssh-ed25519, ecdsa-sha2-nistp256, rsa-sha2-256; ciphers: **chacha20-poly1305 only** — its one MAC is not encrypt-then-MAC, so its counter-mode ciphers are not usable under `Modern` |

Dropbear is the server that constrains `Modern` most: the transport epic must ship ChaCha20-Poly1305 with strict key
exchange, or this server cannot be reached under the default profile.

## `MLKem.IsSupported` per runner

One row per runner label of `ci.yml` and `portable-tests.yml`, read from the `platform:` line of
`Platform_reports_what_the_kernels_depend_on` in each run's step log.

| Runner label | Host read | `MLKem.IsSupported` | OS, architecture | Run |
|---|---|---|---|---|
| `ubuntu-24.04` | NativeAOT (`Framework tests (linux-x64)`) | false | Ubuntu 24.04.5 LTS, X64 | 48259527503, 48264318298 (push) |
| `ubuntu-24.04` | JIT (`Framework tests (JIT)`) | not read | — | none: in both push runs the step failed on the flaky `Ep04GitProcessExecutionAcceptanceTests` before its `grep`; the spike measured false (`docs/dforge/notes/2026-12-08-remote-crypto-spike.md`) |
| `ubuntu-24.04-arm` | NativeAOT (`Framework tests (linux-arm64)`) | false | Ubuntu 24.04.5 LTS, Arm64 | 48259567494 (`aot=true` dispatch) |
| `windows-latest` | NativeAOT (`Framework tests (win-x64)`) | **true** | Microsoft Windows 10.0.26100, X64 | 48259567494 (`aot=true` dispatch) |
| `macos-latest` | NativeAOT (`Framework tests (osx-arm64)`) | false | macOS 26.7.2, Arm64 | 48259567494 (`aot=true` dispatch) |

Only the hosted Windows runner has a platform ML-KEM, so row 4's cross-check of the managed ML-KEM against `MLKem`
runs on the Windows legs and is a skipped test on every Linux and macOS runner.

## The last run

- Push run 48264318298 (`34133ce` on `feat/remote`, 2026-12-09) is the gates' evidence: both caches hit; `Start
  remote servers`, `Remote offers`, `Remote client audit`, `Remote tests (JIT)` and `Remote tests (linux-x64)` (4
  tests each: the three servers' identification rows and the announcement test), `Remote runs agree` and `Stop remote
  servers` are green (A7, A11, A17).
- The job is red only on tests outside this epic, the same as on `feat/remote`'s base: the timing-dependent
  `Ep04GitProcessExecutionAcceptanceTests` (a12, and a7 in this run) and the `TestingPlatformToolingAcceptance` tests
  it cascades into (a1, a7, a14), `TestingPlatformToolingAcceptance` a10, `PngApngQaAcceptanceTests` a27 (two),
  `MalformedCorpusTests.MimetypeDeclaresUndersized_RejectedByReadCappedOvershootGuard` and
  `GifCodecQaAcceptanceTests` a25.
- The previous push run 48259527503 (`4ed9c74`) showed the stand-in client (`OpenSSH_9.6p1 Ubuntu-3ubuntu13.20`)
  differing from Task 8's written fixtures in its banner, ssh-audit's notes and the listener port, with identical
  algorithm lists; `34133ce` replaced the fixtures with the artifact's raw outputs.
