# Remote crypto spike

**This code is an unreviewed throwaway.** Nothing here may be copied into `src` without the tests of the Remote
register's row 4 and the Remote review gate. It lives only on the branch `feat/remote-spike`, which is never merged.

It measures whether hand-written X25519, Ed25519, ChaCha20-Poly1305 (OpenSSH's construction) and ML-KEM-768 are
correct, constant-time in emitted code and fast enough under the JIT and NativeAOT. The design is
`docs/dforge/specs/2026-12-08-remote-crypto-spike-design.md`; the findings are
`docs/dforge/notes/2026-12-08-remote-crypto-spike.md`.

## Commands

```bash
dotnet run --project spikes/remote-crypto -c Release -- <command>
```

| Command | What it does |
|---|---|
| `vectors` | Checks every vector group, prints `<group>: <n> ok` per group and `vectors: ok`; exits 1 on a mismatch. |
| `probe` | Prints what the platform supports as `key=value` lines. |

An unknown command exits 2.

## Tools

- `tools/reference.sh <out.json>`: starts a loopback `sshd`, times OpenSSH's `ssh` and `sftp`, stops `sshd` (Linux).
- `tools/check-run.sh <run id> <attempt> reference`: downloads and checks one attempt of the workflow
  `Remote crypto spike` into `results/<run id>-<attempt>/`; `check-run.sh <run id> spread` compares two attempts.
