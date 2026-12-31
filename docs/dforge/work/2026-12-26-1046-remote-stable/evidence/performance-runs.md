# The runs, and what they show (rules 24 to 30)

Each number is a hosted runner's (`ubuntu-24.04`, 4 CPUs), over loopback, against OpenSSH 10.6p2 with OpenSSL 3.0.13 as client and server; 5 rounds of 5 passes a side.
`ratio` is the module's time over OpenSSH's, median over median; `spread` its lowest and highest round. `without` is the ratio without the connect, `(managed - c_m) / (native - c_n)` (rule 26). `CPU` is seconds a pass, module / OpenSSH.
A row misses when `ratio` or `without` is over its bar: 1.25 for the connect (R7(c)), 1.1111 for SFTP (R7(a)).
The reports are kept 90 days at GitHub, and on this PC below `artifacts/measure/<commit>/`.

## First runs, 2026-12-26, commit 911cd9e19 (phase 3)

**Every row with a bar holds it, in both builds, by both ratios, and no spread straddles a bar.** So rule 29 asks for no mend, and V-2 (the platform's ChaCha20) is not built.

### Wide build (`x86-64-v3`): rows with a bar

Run 51945745845, Xeon Platinum 8370C.

| Row | Module ms | OpenSSH ms | ratio | spread | without | bar | MiB/s, module / OpenSSH | CPU |
|---|---|---|---|---|---|---|---|---|
| connect-ed25519 (ten connects) | 280.1 | 1,165.1 | 0.240 | 0.239 to 0.242 | - | 1.25 | - | 0.024 / 0.090 |
| sftp-download-aes256gcm | 1,220.3 | 1,316.8 | 0.927 | 0.890 to 0.957 | 0.993 | 1.1111 | 839 / 778 | 2.07 / 1.87 |
| sftp-upload-aes256gcm | 1,381.2 | 1,498.2 | 0.922 | 0.910 to 0.936 | 0.979 | 1.1111 | 741 / 684 | 1.52 / 1.49 |
| sftp-download-chacha20 | 2,195.6 | 2,269.1 | 0.968 | 0.940 to 0.975 | 1.007 | 1.1111 | 466 / 451 | 3.31 / 2.80 |
| sftp-upload-chacha20 | 2,309.8 | 2,311.0 | 0.999 | 0.994 to 1.015 | 1.040 | 1.1111 | 443 / 443 | 2.39 / 2.35 |

### NativeAOT's default build: the rows of rule 25

Run 51945796660, EPYC 9V74.

| Row | Module ms | OpenSSH ms | ratio | spread | without | bar | MiB/s, module / OpenSSH | CPU |
|---|---|---|---|---|---|---|---|---|
| connect-ed25519 | 279.3 | 1,151.0 | 0.243 | 0.242 to 0.243 | - | 1.25 | - | 0.025 / 0.078 |
| sftp-download-chacha20 | 2,054.3 | 2,098.2 | 0.979 | 0.975 to 0.993 | 1.022 | 1.1111 | 498 / 488 | 3.57 / 2.63 |
| sftp-upload-chacha20 | 1,950.7 | 1,968.2 | 0.991 | 0.983 to 0.995 | 1.038 | 1.1111 | 525 / 520 | 2.75 / 2.08 |

The 128-bit ChaCha20 costs a third more CPU than `sftp` there and no time, because the module's two CPUs are not the limit: `sshd` is (B-3). Two builds on two processors are not compared with each other.

### Wide build: rows without a bar

Run 51945690730, EPYC 9V74.

| Row | Module ms | OpenSSH ms | ratio | spread | Allocated | CPU |
|---|---|---|---|---|---|---|
| connect-ed25519 (bar 1.25, holds) | 316.5 | 1,190.9 | 0.266 | 0.265 to 0.267 | 82,059 B a connection | 0.025 / 0.078 |
| connect-mlkem | 319.6 | 1,190.8 | 0.268 | 0.267 to 0.269 | 88,188 B a connection | 0.027 / 0.080 |
| keystroke | 65.0 | 81.0 | 0.803 | 0.793 to 0.826 | 0.55 B a round trip | 0.065 / 0.031 |
| channels | 163.1 | 285.3 | 0.572 | 0.538 to 0.602 | 43 B per 32 KiB | 0.099 / 0.226 |
| rekey-curve25519 | 593.7 | 856.9 | 0.693 | 0.685 to 0.699 | 10,652 B an exchange | 0.229 / 0.420 |
| rekey-mlkem | 635.6 | 917.1 | 0.693 | 0.684 to 0.701 | 16,729 B an exchange | 0.249 / 0.454 |
| rekey-nistp256 | 332.7 | 292.5 | 1.137 | 1.124 to 1.152 | 12,033 B an exchange | 0.252 / 0.138 |

`rekey-nistp256` is the one row where the module is slower. It has no bar.

## The counters, 2026-12-26, commit bf80f7333

Run 51946045197, wide build, Xeon 6973P-C, six rounds: 1 and 4 as built, 2 and 5 with inline socket completions, 3 and 6 with `OptimizationPreference=Speed`. No result of a row; read by its rounds.

- **Neither switch helps.** Ratio of the rounds as built / inline / `Speed`: GCM download 0.877, 0.914 / 0.900, 0.893 / 0.890, 0.904; GCM upload 0.947, 0.902 / 0.910, 0.912 / 0.906, 0.909; ChaCha20 download 0.943, 0.956 / 0.953, 0.962 / 0.878, 0.960; ChaCha20 upload 0.994, 0.962 / 0.995, 0.981 / 0.991, 1.028. The 0.878 comes from a slow round of `sftp` (1,775 ms), not from a faster one of the module.
- **Cause 2, small reads:** a download reads 36 to 42 KiB at a time as built, of the 132 it has room for; 20 to 39 % of the reads complete at once.
- **Cause 5, bytes moved to the front:** under 1 % of what is read in a transfer.
- **Cause 4, sealing and writing in series:** a ChaCha20 upload seals for about 0.81 s and writes for about 0.17 s of a pass of 1.65 s; with GCM 0.21 and 0.20 of 1.06. It is the largest share that a mend could take, if a later row misses.

## The runs that count, 2026-12-26 (UTC), commit c7d2a95c7 of `trial/remote-speed`

Its tree is that of `feat/remote-stable` at 04a44c462: the counters are reverted. After that commit phase 17 changed comments of the module and nothing that runs.
**Every row with a bar holds it again, in both builds, by both ratios, and no spread straddles a bar.** There was no mend to judge (rule 29). `rows` and `sftp` are lines of `results.jsonl`; the ledger takes no default build.

### Wide build (`x86-64-v3`): rows with a bar

Run 51983649349, AMD EPYC 7763 64-Core Processor.

| Row | Module ms | OpenSSH ms | ratio | spread | without | bar | MiB/s, module / OpenSSH | CPU |
|---|---|---|---|---|---|---|---|---|
| connect-ed25519 | 345.1 | 1,226.4 | 0.281 | 0.280 to 0.283 | - | 1.25 | - | 0.030 / 0.095 |
| sftp-download-aes256gcm | 2,141.2 | 2,207.6 | 0.970 | 0.958 to 0.992 | 1.010 | 1.1111 | 478 / 464 | 3.582 / 2.677 |
| sftp-upload-aes256gcm | 1,838.1 | 2,008.5 | 0.915 | 0.908 to 0.922 | 0.956 | 1.1111 | 557 / 510 | 2.332 / 2.391 |
| sftp-download-chacha20 | 3,046.2 | 3,113.2 | 0.978 | 0.969 to 0.984 | 1.007 | 1.1111 | 336 / 329 | 4.636 / 3.593 |
| sftp-upload-chacha20 | 2,683.8 | 2,794.9 | 0.960 | 0.958 to 0.965 | 0.991 | 1.1111 | 382 / 366 | 2.771 / 3.192 |

### NativeAOT's default build: the rows of rule 25

Run 51983706799, INTEL(R) XEON(R) PLATINUM 8573C.

| Row | Module ms | OpenSSH ms | ratio | spread | without | bar | MiB/s, module / OpenSSH | CPU |
|---|---|---|---|---|---|---|---|---|
| connect-ed25519 | 257.6 | 1,136.6 | 0.227 | 0.225 to 0.228 | - | 1.25 | - | 0.017 / 0.080 |
| sftp-download-chacha20 | 1,913.8 | 2,065.3 | 0.927 | 0.920 to 0.950 | 0.967 | 1.1111 | 535 / 496 | 3.096 / 2.454 |
| sftp-upload-chacha20 | 1,988.3 | 2,002.4 | 0.993 | 0.983 to 1.011 | 1.039 | 1.1111 | 515 / 511 | 2.734 / 2.071 |

### Wide build: rows without a bar

Run 51983592469, AMD EPYC 9V74 80-Core Processor. Allocated is bytes a connection, a round trip, 32 KiB or an exchange, as in the first runs.

| Row | Module ms | OpenSSH ms | ratio | spread | Allocated | CPU |
|---|---|---|---|---|---|---|
| connect-ed25519 | 287.7 | 1,160.8 | 0.248 | 0.246 to 0.250 | 82,616.80 | 0.027 / 0.078 |
| connect-mlkem | 291.0 | 1,161.0 | 0.251 | 0.250 to 0.254 | 88,740.48 | 0.027 / 0.082 |
| keystroke | 69.3 | 84.7 | 0.818 | 0.795 to 0.834 | 0.14 | 0.069 / 0.031 |
| channels | 159.3 | 294.8 | 0.540 | 0.523 to 0.597 | 60.66 | 0.100 / 0.231 |
| rekey-curve25519 | 601.8 | 863.3 | 0.697 | 0.692 to 0.703 | 10,609.00 | 0.238 / 0.421 |
| rekey-mlkem | 632.3 | 914.9 | 0.691 | 0.687 to 0.693 | 16,788.24 | 0.250 / 0.456 |
| rekey-nistp256 | 338.3 | 294.7 | 1.148 | 1.136 to 1.160 | 12,041.00 | 0.252 / 0.139 |
