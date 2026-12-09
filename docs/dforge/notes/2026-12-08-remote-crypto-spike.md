# Remote crypto spike: findings

Register row 2 of `docs/dforge/registers/2026-12-07-remote.md` (spec
`docs/dforge/specs/2026-12-08-remote-crypto-spike-design.md`). The spike wrote X25519, Ed25519, ChaCha20-Poly1305 in
OpenSSH's construction and ML-KEM-768 by hand in C#, on the unmerged branch `feat/remote-spike`, and measured them
under the JIT and NativeAOT on Windows x64 (the dev host) and Linux x64 (a GitHub-hosted runner). Everything below
is computed from the files under `spikes/remote-crypto/results/` on that branch.

Environments: `W-JIT`, `W-AOT`, `W-AOT-v3` on the dev host and `L-JIT`, `L-AOT`, `L-AOT-v3` on the runner. `AOT` is
the default NativeAOT publish and `AOT-v3` adds `-p:IlcInstructionSet=x86-64-v3`. A combination is a ChaCha20 path
(`scalar`, `v128`, `v256`) with a Poly1305 candidate (`64`: three 64-bit limbs, `26`: five 26-bit limbs, `vec`: the
26-bit limbs two blocks at a time in `Vector128<ulong>`).

## 1. Verdicts

The final run is 48131735561 on head `1ebf71ea6`, two attempts. This is the output of
`tools/verdicts.py results/48131735561-1 results/48131735561-2 results/secret-rows.tsv`; a verdict is computed for each
attempt and is inconclusive when the two disagree, and a number is the worse of the two attempts'.

| Row | Verdict | Number | Bar |
|---|---|---|---|
| Measurement 1: X25519, vectors and emitted code | **pass** | - | - |
| Cost of measurements 1 and 2 over the `ssh` median | **pass** | 0.005 | 0.25 |
| Measurement 3: sealing and opening against `sftp` | **fail** | 1.354 | 1.5 |
| its build L-JIT (cheapest combination that passes) | pass | v256+26 | 1.5 |
| its build L-AOT (cheapest combination that passes) | fail | - | 1.5 |
| its build L-AOT-v3, reported only | pass | v256+26 | 1.5 |
| Measurement 4: ML-KEM-768, vectors and emitted code | **pass** | - | - |

Measurement 3 fails because one of its two counted builds fails: the default NativeAOT build has no combination that
opens at 1.5 times the `sftp` download rate and seals at 1.5 times the upload rate, in either attempt. The JIT build
passes, and so does the NativeAOT build with `x86-64-v3`, which is reported and does not count. The failure is the
owner's to act on at row 4's spec review (spec section 7); part 5 says what the data offers.

Only the X25519 groups enter measurement 1's verdict and only the ML-KEM-768 groups measurement 4's; `verdicts.py`
reads them in the `L-JIT`, `L-AOT`, `W-JIT` and `W-AOT` files. The cost row and measurement 3 read no vector file:
they presuppose that the Ed25519, ChaCha20, Poly1305 and AEAD groups of table 2.2 pass, and the spec has no rule
for them. `tools/check-run.sh <run> <attempt> full` requires each Linux file to end in `vectors: ok` and opens no
Windows file. Every group passes in all six environments.

## 2. Numbers

### 2.1 The OpenSSH reference

`tools/reference.sh` on the runner: 30 `ssh` sessions to a loopback `sshd` with Ed25519 keys, and five `sftp`
downloads and five uploads with `chacha20-poly1305@openssh.com`. Cells are the median with the lowest and highest
sample. The runner's client is `OpenSSH_9.6p1 Ubuntu-3ubuntu13.20, OpenSSL 3.0.13 30 Jan 2024`. Each `ssh` session runs the command `true` and exits, so its
time is one session and one command on top of connecting and authenticating, and the cost ratio of part 2.3
divides by that larger figure.

| Run and attempt | Processor | `ssh` session, ms | `sftp` download, MiB/s | `sftp` upload, MiB/s |
|---|---|---|---|---|
| 48131735561-1 | INTEL(R) XEON(R) PLATINUM 8573C | 121.618 (120.561 to 122.624) | 547.34 (508.21 to 553.55) | 505.96 (491.48 to 513.65) |
| 48131735561-2 | INTEL(R) XEON(R) PLATINUM 8573C | 119.752 (118.854 to 120.055) | 548.46 (541.06 to 556.86) | 508.98 (498.92 to 515.18) |
| 48112725524-1 | Intel(R) Xeon(R) 6975P-C | 111.111 (110.353 to 113.024) | 803.99 (775.14 to 823.73) | 668.3 (634.22 to 699.27) |
| 48112725524-2 | Intel(R) Xeon(R) 6975P-C | 119.829 (118.728 to 121.197) | 697.09 (649.12 to 775.13) | 640.55 (619.64 to 684.31) |
| 48031548035-1 | AMD EPYC 9V74 80-Core Processor | 113.826 (112.883 to 126.727) | 547.24 (504.96 to 571.75) | 497.15 (480.13 to 559.18) |
| 48031548035-2 | AMD EPYC 9V74 80-Core Processor | 119.855 (119.556 to 120.103) | 533.34 (521.93 to 540.13) | 511.3 (487.75 to 558.69) |

The two attempts of the final run differ by 0.2% for the download and 0.6% for the upload (the stop rule is 20%). The final run and the run before it
landed on different processors, and every rate, the reference included, is lower on the second one. A verdict
therefore compares rates of one attempt only, and a margin measured on one processor does not carry to the other.

Run 48031548035 measured the reference alone, before any kernel existed, and ran on a third processor (the
table's last two rows). Its two attempts differ by 2.6% for the download and 2.8% for the upload, which is what showed that a hosted
runner's OpenSSH numbers are steady enough within one run to judge the bars. No kernel was measured on that
processor.

### 2.2 Vectors (measurements 1, 2, 3 and 4)

Cases per group. The Linux columns are attempt 1; attempt 2's three files are byte for byte the same.

| Group | W-JIT | W-AOT | W-AOT-v3 | L-JIT | L-AOT | L-AOT-v3 |
|---|---|---|---|---|---|---|
| `x25519-51` | 5 ok | 5 ok | 5 ok | 5 ok | 5 ok | 5 ok |
| `x25519-26` | 5 ok | 5 ok | 5 ok | 5 ok | 5 ok | 5 ok |
| `ed25519` | 5 ok | 5 ok | 5 ok | 5 ok | 5 ok | 5 ok |
| `ed25519-reject` | 10 ok | 10 ok | 10 ok | 10 ok | 10 ok | 10 ok |
| `chacha20-scalar` | 2 ok | 2 ok | 2 ok | 2 ok | 2 ok | 2 ok |
| `chacha20-v128` | 2 ok | 2 ok | 2 ok | 2 ok | 2 ok | 2 ok |
| `chacha20-v256` | 2 ok | skipped not accelerated | 2 ok | 2 ok | skipped not accelerated | 2 ok |
| `chacha20-paths` | 26 ok | 13 ok | 26 ok | 26 ok | 13 ok | 26 ok |
| `poly1305-64` | 1 ok | 1 ok | 1 ok | 1 ok | 1 ok | 1 ok |
| `poly1305-26` | 1 ok | 1 ok | 1 ok | 1 ok | 1 ok | 1 ok |
| `poly1305-agree` | 1000 ok | 1000 ok | 1000 ok | 1000 ok | 1000 ok | 1000 ok |
| `poly1305-vec` | 1001 ok | 1001 ok | 1001 ok | 1001 ok | 1001 ok | 1001 ok |
| `aead` | 2 ok | 2 ok | 2 ok | 2 ok | 2 ok | 2 ok |
| `aead-platform` | 1000 ok | 1000 ok | 1000 ok | 1000 ok | 1000 ok | 1000 ok |
| `openssh-reject` | 12 ok | 8 ok | 12 ok | 12 ok | 8 ok | 12 ok |
| `mlkem768-keygen` | 25 ok | 25 ok | 25 ok | 25 ok | 25 ok | 25 ok |
| `mlkem768-encap` | 35 ok | 35 ok | 35 ok | 35 ok | 35 ok | 35 ok |
| `mlkem768-decap` | 20 ok | 20 ok | 20 ok | 20 ok | 20 ok | 20 ok |

`chacha20-v256` is skipped where the process has no 256-bit vectors (the default NativeAOT builds), and the counts of
`chacha20-paths` and `openssh-reject` are lower there for the same reason. `tools/corrupt-all.sh` showed for each
group that one altered expected value makes it fail (acceptance A2), under the JIT and on the three Windows
binaries. `poly1305-vec` exists since `bfd819bfc`.

### 2.3 Cost per operation (measurements 1, 2 and 4)

Microseconds, the median of five batches with the lowest and highest batch. Windows ran pinned to one core at high
priority.

| Operation | W-JIT | W-AOT | W-AOT-v3 |
|---|---|---|---|
| `x25519-51.keygen` | 45.4 (44.6 to 222.4) | 106.8 (106.6 to 107.5) | 44.9 (44.4 to 45.1) |
| `x25519-51.agree` | 45.4 (44.9 to 45.8) | 107.5 (107.2 to 107.8) | 45.3 (44.9 to 46.1) |
| `x25519-26.keygen` | 58.4 (57.0 to 71.0) | 55.1 (54.8 to 55.8) | 56.8 (56.1 to 57.5) |
| `x25519-26.agree` | 56.4 (55.6 to 58.1) | 55.2 (54.9 to 57.7) | 59.6 (56.7 to 67.1) |
| `ed25519.sign` | 21.8 (21.7 to 22.6) | 51.7 (45.0 to 57.5) | 24.8 (24.7 to 26.7) |
| `ed25519.verify` | 85.1 (84.8 to 93.4) | 213.2 (211.9 to 227.6) | 92.7 (89.0 to 99.7) |
| `mlkem768.keygen` | 33.6 (30.9 to 39.7) | 36.7 (36.5 to 37.2) | 37.4 (36.5 to 41.5) |
| `mlkem768.encap` | 35.1 (34.9 to 35.6) | 42.8 (42.7 to 43.2) | 50.8 (44.7 to 59.5) |
| `mlkem768.decap` | 46.8 (46.0 to 48.6) | 56.2 (55.6 to 57.4) | 55.0 (54.6 to 61.6) |
| `mlkem768-platform.keygen` | 55.5 (55.1 to 56.0) | 55.7 (55.3 to 57.6) | 59.0 (56.0 to 63.4) |
| `mlkem768-platform.encap` | 12.8 (12.5 to 14.1) | 12.8 (12.7 to 12.8) | 14.6 (13.1 to 17.6) |
| `mlkem768-platform.decap` | 19.4 (19.1 to 20.6) | 19.4 (19.3 to 19.7) | 20.1 (19.7 to 24.3) |

| Operation | L-JIT, attempt 1 | L-JIT, attempt 2 | L-AOT, attempt 1 | L-AOT, attempt 2 | L-AOT-v3, attempt 1 | L-AOT-v3, attempt 2 |
|---|---|---|---|---|---|---|
| `x25519-51.keygen` | 72.4 (72.3 to 72.9) | 71.4 (71.2 to 71.7) | 158.9 (158.5 to 159.5) | 158.0 (157.5 to 158.7) | 73.1 (73.0 to 73.4) | 73.0 (72.7 to 74.4) |
| `x25519-51.agree` | 73.4 (72.7 to 73.8) | 71.7 (71.2 to 72.9) | 159.0 (158.4 to 162.7) | 158.3 (158.2 to 164.9) | 74.2 (73.9 to 74.4) | 72.9 (72.7 to 74.6) |
| `x25519-26.keygen` | 92.8 (92.5 to 93.2) | 91.2 (91.0 to 92.5) | 90.3 (90.1 to 90.4) | 89.8 (89.8 to 91.0) | 90.7 (90.6 to 91.2) | 89.7 (89.4 to 89.9) |
| `x25519-26.agree` | 92.6 (92.5 to 93.1) | 90.9 (90.9 to 93.1) | 90.5 (90.2 to 90.9) | 90.0 (89.9 to 90.2) | 90.5 (90.1 to 90.5) | 89.5 (89.4 to 90.6) |
| `ed25519.sign` | 37.4 (37.1 to 38.1) | 36.8 (36.6 to 37.2) | 70.3 (70.2 to 70.6) | 70.0 (69.8 to 71.5) | 40.8 (40.7 to 40.9) | 40.3 (40.2 to 40.9) |
| `ed25519.verify` | 137.8 (136.8 to 138.6) | 148.7 (148.4 to 148.7) | 321.3 (321.0 to 322.4) | 321.2 (319.6 to 323.6) | 144.0 (144.0 to 146.4) | 142.4 (142.2 to 143.5) |
| `mlkem768.keygen` | 55.3 (55.1 to 55.5) | 54.2 (54.2 to 54.4) | 66.7 (66.4 to 66.8) | 66.0 (65.5 to 66.4) | 63.9 (63.4 to 64.0) | 62.8 (62.6 to 63.4) |
| `mlkem768.encap` | 62.6 (62.4 to 62.7) | 61.5 (61.4 to 61.6) | 78.0 (77.9 to 78.1) | 77.9 (77.2 to 78.6) | 74.0 (73.3 to 74.1) | 72.5 (72.1 to 73.4) |
| `mlkem768.decap` | 82.2 (81.7 to 83.1) | 81.1 (80.9 to 81.2) | 100.5 (100.1 to 101.2) | 101.2 (99.7 to 102.9) | 94.3 (94.0 to 95.2) | 93.2 (93.0 to 95.7) |

`mlkem768-platform` is the platform's `MLKem`, which only the Windows host has. There the hand-written key generation
is faster than the platform's, and encapsulation and decapsulation are between 2.4 and 3.5 times slower.

The cost of measurements 1 and 2 is one X25519 key generation and agreement plus one Ed25519 signature and
verification, over the median `ssh` session. Ed25519 runs on the 51-bit field in both sums:

| Attempt | Environment | Sum with field 51, µs | over `ssh` | Sum with field 26, µs | over `ssh` | `ssh` median, µs |
|---|---|---|---|---|---|---|
| 1 | L-AOT | 709.5 | 0.0058 | 572.4 | 0.0047 | 121618 |
| 1 | L-JIT | 321.0 | 0.0026 | 360.6 | 0.0030 | 121618 |
| 1 | L-JIT, cold | 22845.6 | 0.1878 | 21936.3 | 0.1804 | 121618 |
| 2 | L-AOT | 707.5 | 0.0059 | 570.9 | 0.0048 | 119752 |
| 2 | L-JIT | 328.6 | 0.0027 | 367.6 | 0.0031 | 119752 |
| 2 | L-JIT, cold | 22052.4 | 0.1842 | 21136.2 | 0.1765 | 119752 |

The bar is 0.25 and the verdict takes, per environment, the field candidate with the lower exchange. The cold rows
are first calls in a fresh process, five processes merged to the median per operation:

| Operation, first call | Attempt 1, µs | Attempt 2, µs |
|---|---|---|
| `x25519-51.keygen` | 2675.3 | 2571.8 |
| `x25519-51.agree` | 570.5 | 540.8 |
| `x25519-26.keygen` | 2116.9 | 1989.8 |
| `x25519-26.agree` | 219.6 | 206.6 |
| `ed25519.sign` | 16347.3 | 15681.8 |
| `ed25519.verify` | 3252.5 | 3258 |
| `mlkem768.keygen` | 5906.2 | 5779.7 |
| `mlkem768.encap` | 2924.9 | 2818.4 |
| `mlkem768.decap` | 3432.6 | 3390 |

One process times each operation's first call, in the order listed. A figure leaves out the compilation of code an earlier operation already ran: x25519-51.agree follows x25519-51.keygen, ed25519.sign and ed25519.verify follow the Field51 code of x25519-51, ed25519.verify follows ed25519.sign, and each agree, encap and decap follows the operations before it. The first operation also carries the process's first-use costs. The sum for field candidate 51 is therefore one first connection in order; the sum for candidate 26 understates Ed25519, whose field was compiled by the x25519-51 operations.

### 2.4 Throughput (measurement 3)

MiB/s sealing / opening 32,768-byte packets, the median of five batches of 1 GiB. `platform` is the platform's
`ChaCha20Poly1305` on the same buffers.

Windows, taken at `bfd819bfc`, pinned to one core at high priority:

| Combination | W-JIT | W-AOT | W-AOT-v3 |
|---|---|---|---|
| `scalar+64` | 524 / 536.7 | 459 / 459.3 | 516.4 / 524.6 |
| `scalar+26` | 558.4 / 548.5 | 553.4 / 563.6 | 555.1 / 555.4 |
| `scalar+vec` | 612.1 / 602.5 | 615.1 / 614.7 | 597.2 / 611.5 |
| `v128+64` | 919.9 / 963.5 | 720.8 / 743.4 | 932.4 / 931.6 |
| `v128+26` | 1029.7 / 1044.2 | 1041.9 / 1033.4 | 1036.1 / 1034.6 |
| `v128+vec` | 1238.3 / 1233.6 | 1238.8 / 1218.3 | 1235.2 / 1231.5 |
| `v256+64` | 1237 / 1308 | - | 1257.7 / 1254.9 |
| `v256+26` | 1458.3 / 1470.8 | - | 1444.2 / 1437.4 |
| `v256+vec` | 1854.8 / 1923 | - | 1881 / 1858.1 |
| `platform` | 559.3 / 550.3 | 559.1 / 557.6 | 560.7 / 553.2 |

The runner, final run 48131735561:

| Combination | L-JIT, attempt 1 | L-JIT, attempt 2 | L-AOT, attempt 1 | L-AOT, attempt 2 | L-AOT-v3, attempt 1 | L-AOT-v3, attempt 2 |
|---|---|---|---|---|---|---|
| `scalar+64` | 272.5 / 273.8 | 277.8 / 285.1 | 243.7 / 245 | 248.9 / 248.9 | 281.1 / 277.2 | 281.8 / 282.2 |
| `scalar+26` | 286.2 / 287.9 | 292.5 / 292.3 | 289.9 / 288 | 292 / 290.6 | 297 / 294.4 | 305.7 / 304.4 |
| `scalar+vec` | 313.4 / 312.4 | 319.3 / 315.3 | 314.2 / 314 | 315.8 / 315.2 | 321.8 / 320.5 | 330.8 / 329.9 |
| `v128+64` | 553.4 / 555.5 | 561.7 / 579.7 | 456.3 / 454.4 | 459.8 / 458.7 | 520 / 519.6 | 536.1 / 533.6 |
| `v128+26` | 616.6 / 615.7 | 626.9 / 624.6 | 619.9 / 619.2 | 627.5 / 623 | 602.7 / 602.8 | 620.7 / 620.3 |
| `v128+vec` | 734.1 / 732.4 | 741.8 / 741.8 | 741.2 / 741.1 | 745.9 / 746.2 | 717.1 / 717.4 | 736.7 / 732.7 |
| `v256+64` | 754.1 / 746.8 | 765.5 / 798.1 | - | - | 700.8 / 698.4 | 714.5 / 719.6 |
| `v256+26` | 870.9 / 865.1 | 884.7 / 882.5 | - | - | 860.9 / 861.9 | 884 / 883.2 |
| `v256+vec` | 1129.6 / 1116.4 | 1145.6 / 1142.7 | - | - | 1107.6 / 1107.5 | 1137 / 1136 |
| `platform` | 2963 / 2998.1 | 3051.1 / 3086 | 2874 / 2892.5 | 2945.4 / 2934.7 | 2967.1 / 2975.6 | 3003.8 / 3016.2 |

Against the reference of the same attempt. The margin of a combination is the lower of its opening rate over the
download median and its sealing rate over the upload median; a build's margin is its best combination's.

| Run and attempt | Build | Bar to open, MiB/s | Bar to seal, MiB/s | Best combination | It opens / seals at | Margin (bar 1.5) | Cheapest that passes |
|---|---|---|---|---|---|---|---|
| 48131735561-1 | L-JIT | 821.0 | 758.9 | `v256+vec` | 1116.4 / 1129.6 | 2.040 | `v256+26` |
| 48131735561-1 | L-AOT | 821.0 | 758.9 | `v128+vec` | 741.1 / 741.2 | 1.354 | none |
| 48131735561-1 | L-AOT-v3 | 821.0 | 758.9 | `v256+vec` | 1107.5 / 1107.6 | 2.023 | `v256+26` |
| 48131735561-2 | L-JIT | 822.7 | 763.5 | `v256+vec` | 1142.7 / 1145.6 | 2.083 | `v256+26` |
| 48131735561-2 | L-AOT | 822.7 | 763.5 | `v128+vec` | 746.2 / 745.9 | 1.361 | none |
| 48131735561-2 | L-AOT-v3 | 822.7 | 763.5 | `v256+vec` | 1136 / 1137 | 2.071 | `v256+26` |
| 48112725524-1 | L-JIT | 1206.0 | 1002.4 | `v256+26` | 1104.3 / 1110.9 | 1.374 | none |
| 48112725524-1 | L-AOT | 1206.0 | 1002.4 | `v128+26` | 780.4 / 781.7 | 0.971 | none |
| 48112725524-1 | L-AOT-v3 | 1206.0 | 1002.4 | `v256+26` | 1110 / 1109.2 | 1.381 | none |
| 48112725524-2 | L-JIT | 1045.6 | 960.8 | `v256+26` | 1111.1 / 1112.4 | 1.594 | `v256+26` |
| 48112725524-2 | L-AOT | 1045.6 | 960.8 | `v128+26` | 782.2 / 780.3 | 1.122 | none |
| 48112725524-2 | L-AOT-v3 | 1045.6 | 960.8 | `v256+26` | 1109.1 / 1110.4 | 1.591 | `v256+26` |

Run 48112725524 is the first result, on head `d7b7c8ce6`, before the vector Poly1305 existed. Its verdicts, by the same
script:

| Row | Verdict | Number | Bar |
|---|---|---|---|
| Measurement 1: X25519, vectors and emitted code | **pass** | - | - |
| Cost of measurements 1 and 2 over the `ssh` median | **pass** | 0.004 | 0.25 |
| Measurement 3: sealing and opening against `sftp` | **fail** | 0.971 | 1.5 |
| its build L-JIT (cheapest combination that passes) | inconclusive | -/v256+26 | 1.5 |
| its build L-AOT (cheapest combination that passes) | fail | - | 1.5 |
| its build L-AOT-v3, reported only | inconclusive | -/v256+26 | 1.5 |
| Measurement 4: ML-KEM-768, vectors and emitted code | **pass** | - | - |

and its rates:

| Combination | L-JIT, attempt 1 | L-JIT, attempt 2 | L-AOT, attempt 1 | L-AOT, attempt 2 | L-AOT-v3, attempt 1 | L-AOT-v3, attempt 2 |
|---|---|---|---|---|---|---|
| `scalar+64` | 331.6 / 337.2 | 330.9 / 335.8 | 310.9 / 311.8 | 311.6 / 310.9 | 340.3 / 339.6 | 340.8 / 339.7 |
| `scalar+26` | 347.5 / 347.3 | 347.1 / 347.9 | 367.9 / 367.4 | 368.6 / 366.7 | 366.4 / 365.9 | 366.3 / 365.6 |
| `v128+64` | 700.5 / 729.8 | 701.7 / 728 | 565.1 / 565 | 566.3 / 565.8 | 674.3 / 674.3 | 672 / 670.7 |
| `v128+26` | 781.2 / 781.4 | 783.2 / 782.5 | 781.7 / 780.4 | 780.3 / 782.2 | 784 / 784.4 | 778.6 / 778.5 |
| `v256+64` | 954.8 / 1009.4 | 958 / 1008.2 | - | - | 906.2 / 905.7 | 904.7 / 904.8 |
| `v256+26` | 1110.9 / 1104.3 | 1112.4 / 1111.1 | - | - | 1109.2 / 1110 | 1110.4 / 1109.1 |
| `platform` | 3890.4 / 3880.6 | 3927.4 / 3900.4 | 3715.4 / 3715.5 | 3747.3 / 3756.8 | 3879.3 / 3876.9 | 3856.8 / 3823.7 |

Because that result was a fail and not inconclusive, the plan built the vector Poly1305 and measured once more; the
second result is the one that stands.

## 3. Emitted code

The table has one row per unit of `spikes/remote-crypto/units.txt`, operating system, compiler and tier, under the
chosen form of the 51-bit field's wide product (`BigMul`). The X25519 units appear once per field candidate because
the units are per candidate (`Field51:*` and `X25519:LadderStep51`, `Field26:*` and `X25519:LadderStep26`). The
counts are the `jcc`, `div` and `indexed` rows of the function that holds the unit's code.

- Windows: `results/windows/scan-windows-x64.tsv`, classified in `results/windows/classification-windows-x64.md`,
  listings taken at `0125613a8`. JIT tiers that appeared for the units: `Instrumented Tier0`, `Tier0`, `Tier0-FullOpts`, `Tier1`, `Tier1-OSR`.
- Linux: `results/48131735561-1/scan-linux-x64.tsv`, classified in `results/classification-linux-x64.md`, listings taken
  by the workflow at `1ebf71ea6`. JIT tiers that appeared for the units: `Instrumented Tier0`, `Tier0`, `Tier0-FullOpts`, `Tier1`, `Tier1-OSR`.

Both classification files are at the spike's head commit and hold the class of every row, what the rows read one
by one showed, and one line for every function listing, units or not. Not every row was read one at a time: part 6
says which were read by shape.

**No row is secret**, in any unit, entry or function of the closure, under either compiler on either operating
system, so there is no listing excerpt to quote and `results/secret-rows.tsv` holds its header line only.

| OS | Compiler | Tier | Unit | Where its code is | jcc | div | indexed | Public | Secret | Classes of the rows |
|---|---|---|---|---|---|---|---|---|---|---|
| Windows | jit | Tier0 | `Field51:Mul` | its own function | 1 | 0 | 3 | 4 | 0 | zeroing 3, back 1 |
| Windows | jit | Instrumented Tier0 | `Field51:Mul` | its own function | 1 | 0 | 3 | 4 | 0 | zeroing 3, back 1 |
| Windows | jit | Tier1 | `Field51:Mul` | its own function | 1 | 0 | 3 | 4 | 0 | zeroing 3, back 1 |
| Windows | aot | - | `Field51:Mul` | its own function | 1 | 0 | 3 | 4 | 0 | zeroing 4 |
| Windows | jit | Tier0 | `Field51:Square` | its own function | 0 | 0 | 0 | 0 | 0 | none |
| Windows | jit | Instrumented Tier0 | `Field51:Square` | its own function | 0 | 0 | 0 | 0 | 0 | none |
| Windows | jit | Tier1 | `Field51:Square` | its own function | 0 | 0 | 0 | 0 | 0 | none |
| Windows | aot | - | `Field51:Square` | its own function | 1 | 0 | 3 | 4 | 0 | zeroing 4 |
| Windows | jit | Tier0 | `Field51:CSwap` | its own function | 0 | 0 | 0 | 0 | 0 | none |
| Windows | jit | Instrumented Tier0 | `Field51:CSwap` | its own function | 0 | 0 | 0 | 0 | 0 | none |
| Windows | jit | Tier1 | `Field51:CSwap` | its own function | 0 | 0 | 0 | 0 | 0 | none |
| Windows | aot | - | `Field51:CSwap` | its own function | 0 | 0 | 0 | 0 | 0 | none |
| Windows | jit | Tier0 | `Field26:Mul` | its own function | 1 | 0 | 3 | 4 | 0 | zeroing 3, back 1 |
| Windows | jit | Instrumented Tier0 | `Field26:Mul` | its own function | 1 | 0 | 3 | 4 | 0 | zeroing 3, back 1 |
| Windows | jit | Tier1 | `Field26:Mul` | its own function | 0 | 0 | 0 | 0 | 0 | none |
| Windows | aot | - | `Field26:Mul` | its own function | 0 | 0 | 0 | 0 | 0 | none |
| Windows | jit | Tier0 | `Field26:Square` | its own function | 1 | 0 | 3 | 4 | 0 | zeroing 3, back 1 |
| Windows | jit | Instrumented Tier0 | `Field26:Square` | its own function | 1 | 0 | 3 | 4 | 0 | zeroing 3, back 1 |
| Windows | jit | Tier1 | `Field26:Square` | its own function | 0 | 0 | 0 | 0 | 0 | none |
| Windows | aot | - | `Field26:Square` | its own function | 0 | 0 | 0 | 0 | 0 | none |
| Windows | jit | Tier0 | `Field26:CSwap` | its own function | 1 | 0 | 3 | 4 | 0 | zeroing 3, back 1 |
| Windows | jit | Instrumented Tier0 | `Field26:CSwap` | its own function | 1 | 0 | 3 | 4 | 0 | zeroing 3, back 1 |
| Windows | jit | Tier1 | `Field26:CSwap` | its own function | 0 | 0 | 0 | 0 | 0 | none |
| Windows | aot | - | `Field26:CSwap` | its own function | 0 | 0 | 0 | 0 | 0 | none |
| Windows | jit | Tier0 | `X25519:LadderStep51` | its own function | 1 | 0 | 3 | 4 | 0 | zeroing 3, back 1 |
| Windows | jit | Instrumented Tier0 | `X25519:LadderStep51` | its own function | 1 | 0 | 3 | 4 | 0 | zeroing 3, back 1 |
| Windows | jit | Tier1 | `X25519:LadderStep51` | its own function | 1 | 0 | 3 | 4 | 0 | zeroing 3, back 1 |
| Windows | aot | - | `X25519:LadderStep51` | its own function | 1 | 0 | 3 | 4 | 0 | zeroing 4 |
| Windows | jit | Tier0 | `X25519:LadderStep26` | its own function | 1 | 0 | 3 | 4 | 0 | zeroing 3, back 1 |
| Windows | jit | Instrumented Tier0 | `X25519:LadderStep26` | its own function | 1 | 0 | 3 | 4 | 0 | zeroing 3, back 1 |
| Windows | jit | Tier1 | `X25519:LadderStep26` | its own function | 1 | 0 | 3 | 4 | 0 | zeroing 3, back 1 |
| Windows | aot | - | `X25519:LadderStep26` | its own function | 1 | 0 | 3 | 4 | 0 | zeroing 4 |
| Windows | jit | Tier0 | `Ntt:BarrettReduce` | its own function | 0 | 0 | 0 | 0 | 0 | none |
| Windows | jit | Instrumented Tier0 | `Ntt:BarrettReduce` | its own function | 0 | 0 | 0 | 0 | 0 | none |
| Windows | jit | Tier1 | `Ntt:BarrettReduce` | its own function | 0 | 0 | 0 | 0 | 0 | none |
| Windows | aot | - | `Ntt:BarrettReduce` | inlined into `Ntt:Inverse` | 12 | 0 | 9 | 21 | 0 | range 4, static 1, back 5, forward 2, element 9 |
| Windows | aot | - | `Ntt:BarrettReduce` | inlined into `Ntt:Reduce` | 4 | 0 | 2 | 6 | 0 | range 1, back 2, forward 1, element 2 |
| Windows | jit | Tier0 | `Ntt:MontgomeryReduce` | its own function | 0 | 0 | 0 | 0 | 0 | none |
| Windows | jit | Instrumented Tier0 | `Ntt:MontgomeryReduce` | its own function | 0 | 0 | 0 | 0 | 0 | none |
| Windows | jit | Tier1 | `Ntt:MontgomeryReduce` | its own function | 0 | 0 | 0 | 0 | 0 | none |
| Windows | aot | - | `Ntt:MontgomeryReduce` | its own function | 0 | 0 | 0 | 0 | 0 | none |
| Windows | jit | Instrumented Tier0 | `Ntt:Forward` | its own function | 24 | 0 | 10 | 34 | 0 | range 12, patchpoint 6, back 6, element 10 |
| Windows | jit | Tier1-OSR | `Ntt:Forward` | its own function | 14 | 0 | 10 | 24 | 0 | range 6, back 5, forward 3, element 10 |
| Windows | jit | Tier1 | `Ntt:Forward` | its own function | 7 | 0 | 5 | 12 | 0 | range 3, back 3, forward 1, element 5 |
| Windows | aot | - | `Ntt:Forward` | its own function | 8 | 0 | 5 | 13 | 0 | range 3, static 1, back 3, forward 1, element 5 |
| Windows | jit | Instrumented Tier0 | `Ntt:Inverse` | its own function | 32 | 0 | 8 | 40 | 0 | range 16, patchpoint 8, back 8, element 8 |
| Windows | jit | Tier1-OSR | `Ntt:Inverse` | its own function | 20 | 0 | 12 | 32 | 0 | range 8, back 6, forward 6, element 12 |
| Windows | jit | Tier1 | `Ntt:Inverse` | its own function | 11 | 0 | 6 | 17 | 0 | range 4, back 5, forward 2, element 6 |
| Windows | aot | - | `Ntt:Inverse` | its own function | 12 | 0 | 9 | 21 | 0 | range 4, static 1, back 5, forward 2, element 9 |
| Windows | jit | Instrumented Tier0 | `Ntt:BaseMul` | its own function | 20 | 0 | 6 | 26 | 0 | range 14, zeroing 6, patchpoint 2, back 4 |
| Windows | jit | Tier0 | `Ntt:BaseMul` | its own function | 12 | 0 | 0 | 12 | 0 | range 12 |
| Windows | jit | Tier1 | `Ntt:BaseMul` | its own function | 11 | 0 | 1 | 12 | 0 | range 10, back 1, element 1 |
| Windows | aot | - | `Ntt:BaseMul` | its own function | 9 | 0 | 1 | 10 | 0 | range 7, static 1, back 1, element 1 |
| Windows | jit | Instrumented Tier0 | `Poly:Compress` | its own function | 12 | 0 | 4 | 16 | 0 | range 6, patchpoint 2, back 2, forward 2, element 4 |
| Windows | jit | Tier1 | `Poly:Compress` | its own function | 6 | 0 | 2 | 8 | 0 | range 1, back 2, forward 3, element 2 |
| Windows | aot | - | `Poly:Compress` | its own function | 6 | 0 | 2 | 8 | 0 | range 1, back 3, forward 2, element 2 |
| Windows | jit | Tier0-FullOpts | `Poly:Decompress` | inlined into `MlKem768:Decrypt` | 21 | 0 | 13 | 34 | 0 | range 7, cookie 1, back 8, forward 5, element 13 |
| Windows | aot | - | `Poly:Decompress` | its own function | 4 | 0 | 4 | 8 | 0 | range 1, back 2, forward 1, element 4 |
| Windows | jit | Instrumented Tier0 | `Poly:FromMessage` | its own function | 8 | 0 | 4 | 12 | 0 | range 4, patchpoint 2, back 2, element 4 |
| Windows | jit | Tier1 | `Poly:FromMessage` | its own function | 3 | 0 | 2 | 5 | 0 | range 2, back 1, element 2 |
| Windows | aot | - | `Poly:FromMessage` | its own function | 3 | 0 | 2 | 5 | 0 | range 2, back 1, element 2 |
| Windows | jit | Instrumented Tier0 | `Poly:ToMessage` | its own function | 10 | 0 | 4 | 14 | 0 | range 6, patchpoint 2, back 2, element 4 |
| Windows | jit | Tier1 | `Poly:ToMessage` | its own function | 7 | 0 | 2 | 9 | 0 | range 4, back 2, forward 1, element 2 |
| Windows | aot | - | `Poly:ToMessage` | its own function | 7 | 0 | 2 | 9 | 0 | range 4, back 2, forward 1, element 2 |
| Windows | jit | Instrumented Tier0 | `Poly:SampleCbd` | its own function | 10 | 0 | 2 | 12 | 0 | range 2, patchpoint 4, back 4, element 2 |
| Windows | jit | Tier1 | `Poly:SampleCbd` | its own function | 5 | 0 | 1 | 6 | 0 | range 2, back 2, forward 1, element 1 |
| Windows | aot | - | `Poly:SampleCbd` | its own function | 5 | 0 | 1 | 6 | 0 | range 3, back 2, element 1 |
| Windows | jit | Instrumented Tier0 | `MlKem768:SelectSecret` | its own function | 10 | 0 | 6 | 16 | 0 | range 6, patchpoint 2, back 2, element 6 |
| Windows | jit | Tier1 | `MlKem768:SelectSecret` | its own function | 4 | 0 | 3 | 7 | 0 | range 3, back 1, element 3 |
| Windows | aot | - | `MlKem768:SelectSecret` | its own function | 4 | 0 | 3 | 7 | 0 | range 3, back 1, element 3 |
| Linux | jit | Tier0 | `Field51:Mul` | its own function | 0 | 0 | 0 | 0 | 0 | none |
| Linux | jit | Instrumented Tier0 | `Field51:Mul` | its own function | 0 | 0 | 0 | 0 | 0 | none |
| Linux | jit | Tier1 | `Field51:Mul` | its own function | 0 | 0 | 0 | 0 | 0 | none |
| Linux | aot | - | `Field51:Mul` | its own function | 1 | 0 | 3 | 4 | 0 | zeroing 4 |
| Linux | jit | Tier0 | `Field51:Square` | its own function | 0 | 0 | 0 | 0 | 0 | none |
| Linux | jit | Instrumented Tier0 | `Field51:Square` | its own function | 0 | 0 | 0 | 0 | 0 | none |
| Linux | jit | Tier1 | `Field51:Square` | its own function | 0 | 0 | 0 | 0 | 0 | none |
| Linux | aot | - | `Field51:Square` | its own function | 1 | 0 | 3 | 4 | 0 | zeroing 4 |
| Linux | jit | Tier0 | `Field51:CSwap` | its own function | 0 | 0 | 0 | 0 | 0 | none |
| Linux | jit | Instrumented Tier0 | `Field51:CSwap` | its own function | 0 | 0 | 0 | 0 | 0 | none |
| Linux | jit | Tier1 | `Field51:CSwap` | its own function | 0 | 0 | 0 | 0 | 0 | none |
| Linux | aot | - | `Field51:CSwap` | its own function | 0 | 0 | 0 | 0 | 0 | none |
| Linux | jit | Tier0 | `Field26:Mul` | its own function | 0 | 0 | 0 | 0 | 0 | none |
| Linux | jit | Instrumented Tier0 | `Field26:Mul` | its own function | 0 | 0 | 0 | 0 | 0 | none |
| Linux | jit | Tier1 | `Field26:Mul` | its own function | 0 | 0 | 0 | 0 | 0 | none |
| Linux | aot | - | `Field26:Mul` | its own function | 0 | 0 | 0 | 0 | 0 | none |
| Linux | jit | Tier0 | `Field26:Square` | its own function | 0 | 0 | 0 | 0 | 0 | none |
| Linux | jit | Instrumented Tier0 | `Field26:Square` | its own function | 0 | 0 | 0 | 0 | 0 | none |
| Linux | jit | Tier1 | `Field26:Square` | its own function | 0 | 0 | 0 | 0 | 0 | none |
| Linux | aot | - | `Field26:Square` | its own function | 0 | 0 | 0 | 0 | 0 | none |
| Linux | jit | Tier0 | `Field26:CSwap` | its own function | 0 | 0 | 0 | 0 | 0 | none |
| Linux | jit | Instrumented Tier0 | `Field26:CSwap` | its own function | 0 | 0 | 0 | 0 | 0 | none |
| Linux | jit | Tier1 | `Field26:CSwap` | its own function | 0 | 0 | 0 | 0 | 0 | none |
| Linux | aot | - | `Field26:CSwap` | its own function | 0 | 0 | 0 | 0 | 0 | none |
| Linux | jit | Tier0 | `X25519:LadderStep51` | its own function | 1 | 0 | 3 | 4 | 0 | zeroing 3, back 1 |
| Linux | jit | Instrumented Tier0 | `X25519:LadderStep51` | its own function | 1 | 0 | 3 | 4 | 0 | zeroing 3, back 1 |
| Linux | jit | Tier1 | `X25519:LadderStep51` | its own function | 1 | 0 | 3 | 4 | 0 | zeroing 3, back 1 |
| Linux | aot | - | `X25519:LadderStep51` | its own function | 1 | 0 | 3 | 4 | 0 | zeroing 4 |
| Linux | jit | Tier0 | `X25519:LadderStep26` | its own function | 1 | 0 | 3 | 4 | 0 | zeroing 3, back 1 |
| Linux | jit | Instrumented Tier0 | `X25519:LadderStep26` | its own function | 1 | 0 | 3 | 4 | 0 | zeroing 3, back 1 |
| Linux | jit | Tier1 | `X25519:LadderStep26` | its own function | 1 | 0 | 3 | 4 | 0 | zeroing 3, back 1 |
| Linux | aot | - | `X25519:LadderStep26` | its own function | 1 | 0 | 3 | 4 | 0 | zeroing 4 |
| Linux | jit | Tier0 | `Ntt:BarrettReduce` | its own function | 0 | 0 | 0 | 0 | 0 | none |
| Linux | jit | Instrumented Tier0 | `Ntt:BarrettReduce` | its own function | 0 | 0 | 0 | 0 | 0 | none |
| Linux | jit | Tier1 | `Ntt:BarrettReduce` | its own function | 0 | 0 | 0 | 0 | 0 | none |
| Linux | aot | - | `Ntt:BarrettReduce` | inlined into `Ntt:Inverse` | 12 | 0 | 9 | 21 | 0 | range 4, static 1, back 5, forward 2, element 9 |
| Linux | aot | - | `Ntt:BarrettReduce` | inlined into `Ntt:Reduce` | 4 | 0 | 2 | 6 | 0 | range 1, back 2, forward 1, element 2 |
| Linux | jit | Tier0 | `Ntt:MontgomeryReduce` | its own function | 0 | 0 | 0 | 0 | 0 | none |
| Linux | jit | Instrumented Tier0 | `Ntt:MontgomeryReduce` | its own function | 0 | 0 | 0 | 0 | 0 | none |
| Linux | jit | Tier1 | `Ntt:MontgomeryReduce` | its own function | 0 | 0 | 0 | 0 | 0 | none |
| Linux | aot | - | `Ntt:MontgomeryReduce` | its own function | 0 | 0 | 0 | 0 | 0 | none |
| Linux | jit | Instrumented Tier0 | `Ntt:Forward` | its own function | 24 | 0 | 10 | 34 | 0 | range 12, patchpoint 6, back 6, element 10 |
| Linux | jit | Tier1-OSR | `Ntt:Forward` | its own function | 14 | 0 | 10 | 24 | 0 | range 6, back 5, forward 3, element 10 |
| Linux | jit | Tier1 | `Ntt:Forward` | its own function | 7 | 0 | 5 | 12 | 0 | range 3, back 3, forward 1, element 5 |
| Linux | aot | - | `Ntt:Forward` | its own function | 8 | 0 | 5 | 13 | 0 | range 3, static 1, back 3, forward 1, element 5 |
| Linux | jit | Instrumented Tier0 | `Ntt:Inverse` | its own function | 32 | 0 | 8 | 40 | 0 | range 16, patchpoint 8, back 8, element 8 |
| Linux | jit | Tier1-OSR | `Ntt:Inverse` | its own function | 20 | 0 | 12 | 32 | 0 | range 8, back 6, forward 6, element 12 |
| Linux | jit | Tier1 | `Ntt:Inverse` | its own function | 11 | 0 | 6 | 17 | 0 | range 4, back 4, forward 3, element 6 |
| Linux | aot | - | `Ntt:Inverse` | its own function | 12 | 0 | 9 | 21 | 0 | range 4, static 1, back 5, forward 2, element 9 |
| Linux | jit | Instrumented Tier0 | `Ntt:BaseMul` | its own function | 18 | 0 | 0 | 18 | 0 | range 14, patchpoint 2, back 2 |
| Linux | jit | Tier0 | `Ntt:BaseMul` | its own function | 12 | 0 | 0 | 12 | 0 | range 12 |
| Linux | jit | Tier1 | `Ntt:BaseMul` | its own function | 11 | 0 | 1 | 12 | 0 | range 10, back 1, element 1 |
| Linux | aot | - | `Ntt:BaseMul` | its own function | 9 | 0 | 1 | 10 | 0 | range 7, static 1, back 1, element 1 |
| Linux | jit | Instrumented Tier0 | `Poly:Compress` | its own function | 12 | 0 | 4 | 16 | 0 | range 6, patchpoint 2, back 2, forward 2, element 4 |
| Linux | jit | Tier1 | `Poly:Compress` | its own function | 6 | 0 | 2 | 8 | 0 | range 1, back 2, forward 3, element 2 |
| Linux | aot | - | `Poly:Compress` | its own function | 6 | 0 | 2 | 8 | 0 | range 1, back 3, forward 2, element 2 |
| Linux | jit | Tier0-FullOpts | `Poly:Decompress` | inlined into `MlKem768:Decrypt` | 21 | 0 | 13 | 34 | 0 | range 7, cookie 1, back 7, forward 6, element 13 |
| Linux | aot | - | `Poly:Decompress` | its own function | 4 | 0 | 4 | 8 | 0 | range 1, back 2, forward 1, element 4 |
| Linux | jit | Instrumented Tier0 | `Poly:FromMessage` | its own function | 8 | 0 | 4 | 12 | 0 | range 4, patchpoint 2, back 2, element 4 |
| Linux | jit | Tier1 | `Poly:FromMessage` | its own function | 6 | 0 | 4 | 10 | 0 | range 3, back 2, forward 1, element 4 |
| Linux | aot | - | `Poly:FromMessage` | its own function | 6 | 0 | 4 | 10 | 0 | range 3, back 2, forward 1, element 4 |
| Linux | jit | Instrumented Tier0 | `Poly:ToMessage` | its own function | 10 | 0 | 4 | 14 | 0 | range 6, patchpoint 2, back 2, element 4 |
| Linux | jit | Tier1 | `Poly:ToMessage` | its own function | 7 | 0 | 2 | 9 | 0 | range 4, back 2, forward 1, element 2 |
| Linux | aot | - | `Poly:ToMessage` | its own function | 7 | 0 | 2 | 9 | 0 | range 4, back 2, forward 1, element 2 |
| Linux | jit | Instrumented Tier0 | `Poly:SampleCbd` | its own function | 10 | 0 | 2 | 12 | 0 | range 2, patchpoint 4, back 4, element 2 |
| Linux | jit | Tier1 | `Poly:SampleCbd` | its own function | 5 | 0 | 1 | 6 | 0 | range 2, back 2, forward 1, element 1 |
| Linux | aot | - | `Poly:SampleCbd` | its own function | 5 | 0 | 1 | 6 | 0 | range 3, back 2, element 1 |
| Linux | jit | Instrumented Tier0 | `MlKem768:SelectSecret` | its own function | 10 | 0 | 6 | 16 | 0 | range 6, patchpoint 2, back 2, element 6 |
| Linux | jit | Tier1 | `MlKem768:SelectSecret` | its own function | 8 | 0 | 6 | 14 | 0 | range 3, back 2, forward 3, element 6 |
| Linux | aot | - | `MlKem768:SelectSecret` | its own function | 8 | 0 | 6 | 14 | 0 | range 3, back 2, forward 3, element 6 |

What the classes are, and why each is public:

| Class | What it is | Why public |
|---|---|---|
| range | a jump to a throw block | the bounds check of an index or slice that a loop counter or a constant makes |
| cookie | the stack-cookie check before a fail-fast call | a method with `stackalloc` |
| zeroing | the prologue's loop that clears the frame | it counts frame bytes |
| probe | the stack probe of a large `stackalloc` | it counts pages |
| patchpoint | the Tier0 on-stack-replacement counter | a counter of loop iterations |
| static | the test whether a static constructor has run | `Ntt`'s table and the platform hashes |
| back | a backward jump | the back edge of a counted loop with a constant or public bound |
| forward | a forward jump | a loop's entry test or a condition on a parameter that is public (`d`, `transposed`) |
| element | a load or store through a base and a scaled index | the index register holds a loop counter |
| div | `idiv` | `Ntt.BuildZetas`, on the constant table, at start-up |

The source's conditions on secret values are the carries of `Field51.MulAdd` and `Field51.AddShifted`, the
conditional swap, and the select of `MlKem768.SelectSecret`. Both compilers emit the carries as `setb`, the swap as
`neg`, `and`, `xor`, and the select as `neg`, `not`, `and`, `or`, with no jump, on both operating systems.

The second attempt of the final run was compared with the classified one by function, compiler, tier and kind. The
NativeAOT listings of the two attempts are the same. Under the JIT these functions differ in a count:
`Ntt:BaseMul`; the units among them: `Ntt:BaseMul`. `Ntt:BaseMul` at `Tier1` has four bounds-check jumps fewer in
attempt 2 (class range) and no row that attempt 1 lacks. Every read row of attempt 2 that attempt 1 does not have
was read and is public (13 shapes, all loop counters against a constant and loads or stores indexed by them); the
Linux classification file says so under "What was read".

## 4. Probe

`probe` in each environment. The runner's columns are attempt 1; attempt 2's files are the same. The macOS column is
the workflow's `macos-latest` job, which runs `probe` and nothing else.

| Key | W-JIT | W-AOT | W-AOT-v3 | L-JIT | L-AOT | L-AOT-v3 | macOS |
|---|---|---|---|---|---|---|---|
| `MLKem` | true | true | true | false | false | false | false |
| `ChaCha20Poly1305` | true | true | true | true | true | true | true |
| `SHA3_256` | true | true | true | true | true | true | false |
| `SHA3_512` | true | true | true | true | true | true | false |
| `Shake128` | true | true | true | true | true | true | false |
| `Shake256` | true | true | true | true | true | true | false |
| `Vector128` | true | true | true | true | true | true | true |
| `Vector256` | true | false | true | true | false | true | false |
| `Vector512` | false | false | false | true | false | false | false |
| `Avx2` | true | false | true | true | false | true | false |
| `Bmi2` | true | false | true | true | false | true | false |
| `runtime` | .NET 10.0.15 | .NET 10.0.15 | .NET 10.0.15 | .NET 10.0.15 | .NET 10.0.15 | .NET 10.0.15 | .NET 10.0.15 |
| `os` | Microsoft Windows 10.0.26300 X64 | Microsoft Windows 10.0.26300 X64 | Microsoft Windows 10.0.26300 X64 | Ubuntu 24.04.5 LTS X64 | Ubuntu 24.04.5 LTS X64 | Ubuntu 24.04.5 LTS X64 | macOS 26.7.2 Arm64 |
| `aot` | false | true | true | false | true | true | false |

`aot` is true when dynamic code is not supported. Two things the probe cannot see: on the runner (OpenSSL 3.0.13)
`Shake128.IsSupported` is true but the incremental squeeze (`Shake128.Read`) throws `PlatformNotSupportedException`,
which run 48096796146 found when `mlkem768-keygen` crashed in all three Linux builds; only one-shot
`Shake128.HashData` works there. And `Vector256=true` says what the processor has, not what a default NativeAOT build
uses.

## 5. For row 4's spec

**Field representation.** Both candidates are constant-time in emitted code everywhere, so the choice is cost. The
51-bit field is the faster one wherever the compiler has `mulx` (an X25519 operation costs about 45 µs against 57 on
the dev host under the JIT, 72 against 92 on the runner), and the slower one in the default NativeAOT build (107
against 55 on the dev host, 159 against 90 on the runner), because there every wide product is a call into
`Math.BigMul`'s software fallback, 25 of them per multiplication. The 26-bit field costs the same in all three
builds. Ed25519 was written on the 51-bit field only and pays the same factor (verification 321 µs in `L-AOT`
against 138 to 149 in `L-JIT`). Either choice passes the cost bar with a wide margin (0.006 at most, against 0.25).
The data favours the 26-bit field for a library whose consumers publish the default NativeAOT build, and the
51-bit field only if row 4 can count on `mulx`; the spike did not write Ed25519 on the 26-bit field, so its cost
there is not measured.

**Poly1305 representation.** The 64-bit limbs are the slowest candidate in every environment and the worst in the
default NativeAOT build, for the same reason as the 51-bit field. The vector candidate is the fastest on every
ChaCha20 path in all six environments (with the 128-bit path, 741 MiB/s against 620 for the 26-bit candidate in
`L-AOT`, and 1,239 against 1,042 in `W-AOT`). Row 4 should take the 26-bit limbs, two blocks at a time in 128-bit
vectors, with the scalar 26-bit step for a lone block and the last one.

**What a compiler turned into a branch, a call or a division.**

- A branch on a secret: none.
- A call: the wide product of the 51-bit field and of the 64-bit Poly1305 under NativeAOT's default instruction set
  (the software fallback of `Math.BigMul`: four `imul`, no jump). No form of the wide product avoids it there: `Bmi2`
  compiles to `BigMul` because `Bmi2.X64.IsSupported` is false at compile time, and `UInt128` adds a call to its
  shift operator. Under the JIT at Tier1 `BigMul` and `Bmi2` are one `mulx` inline, and `UInt128` keeps calls to its
  operators. The form to take is `BigMul`; what avoids the call is `x86-64-v3` or a representation without wide
  products.
- A division: only `Ntt.BuildZetas`, on constants, once at start-up. Compression and decompression are a multiply
  and a shift under both compilers.

**The cheapest combination that meets the bar.** In the final run: `v256+26` in `L-JIT` and in `L-AOT-v3`, and none in
`L-AOT`, whose best is `v128+vec` at a margin of 1.354 and 1.361. In the first run, on the other processor: none in
`L-AOT` (0.971 and 1.122 with `v128+26`), and `v256+26` in the other two builds in the second attempt only.

**Whether a Keccak kernel is owed.** Yes. macOS has neither `MLKem` nor SHA-3 nor SHAKE, so ML-KEM-768 cannot run
there without one. On Linux the answer depends on the OpenSSL installed: 3.0.13 has SHA-3 and one-shot SHAKE but no
incremental SHAKE and no `MLKem`. The spike's ML-KEM takes its hashes from the platform and so ran on Windows and
Linux only.

**Whether R7(a) must be restated for ChaCha20.** The data says it is at risk in the default NativeAOT build and safe
elsewhere. R7(a) asks the client to reach 0.9 times `sftp`'s throughput with this cipher. In the default NativeAOT
build the cipher alone ran at 1.35 times the download rate and 1.46 times the upload rate with the vector Poly1305
(final run), and at 0.97 and 1.12 times the download rate without it on the other processor (first run), where the
vector candidate was not measured. That leaves little or nothing for the rest of the transfer. The limit is the
128-bit ChaCha20 path, the widest a default NativeAOT build reaches. The owner's choices at row 4's spec review are
to restate R7(a) for this cipher in that build, to measure it on a build with the 256-bit path, or to accept the
thinner margin and let row 9 measure it.

**Step 4.5.** The first result was a fail, so the vector Poly1305 was built (`Cipher/Poly1305Vec.cs`, group
`poly1305-vec`: the RFC 8439 tag and agreement with the 26-bit candidate on the 1,000 inputs of `poly1305-agree`,
whole and in pieces). It raised the best default-NativeAOT combination by about a fifth and did not turn the verdict.

**Other findings.**

- The platform's `ChaCha20Poly1305` runs at 2,900 to 3,900 MiB/s on the runner (OpenSSL) and at about 560 on the dev
  host (Windows), so the best hand-written combination of a build is two to three and a half times faster than the platform on
  Windows and two and a half to five times slower on Linux.
- A cold first call is far dearer than a warm one under the JIT (an Ed25519 signature about 16 ms in a fresh process
  against 37 µs warm), and the sum of first calls is still about 0.19 of one `ssh` session.
- The JIT writes a listing from two threads and their lines can interleave; a scan of such a file gives rows to the
  wrong function. `tools/garbled.py` counts those lines and `tools/disasm.sh` takes the listing again until none.
- The hosted runner's processor changes between runs (an AMD EPYC 9V74 for the reference-only run and the failed
  one, then a Xeon 6975P-C, then a Xeon Platinum 8573C), and with it every rate, so a bench that compares against
  OpenSSH must take both figures from one job.

## 6. Not shown

From the spec's list:

- arm64, in any respect: no arm64 build ran any kernel (the macOS job runs `probe` only).
- The Project Wycheproof edge cases and the differential test against the platform's `MLKem`.
- Interoperability with OpenSSH: the OpenSSH construction has no published vector and was checked by round trip and
  rejection only; row 5 proves it.
- The precompiled bytes of runtime-library callees: the callees of `callees.txt` were read in the form the JIT emits
  under `DOTNET_ReadyToRun=0`, not the bytes that run.
- The reference is the runner's `OpenSSH_9.6p1 Ubuntu-3ubuntu13.20, OpenSSL 3.0.13 30 Jan 2024`; R7(a) is later measured against whatever the bench job installs.

Added by the work:

- The three forms of the wide product were read on Windows only; Linux was read under `BigMul`.
- The emitted code of Ed25519, ChaCha20 and Poly1305 was not read (out of the spec's scope).
- Runtime callees named as terminal and not read further, in both classification files: the throw paths
  (`CORINFO_HELP_RNGCHKFAIL`, `CORINFO_HELP_THROW`, `RhpThrowEx`, the `ThrowHelper` methods), the fail-fast paths,
  the allocation and static-base helpers, the Tier0 counters, the platform hashes (`SHA3_256.HashData`,
  `SHA3_512.HashData`, `Shake128.HashData`, `Shake256.HashData` and what they become once inlined), and on Linux the
  call into OpenSSL (`Interop+Crypto:EvpDigestXOFOneShot`) with `HashAlgorithmToEvp`,
  `CreateOpenSslCryptographicException`, `OneShotHashProvider:HashDataXof`, `CORINFO_HELP_INIT_PINVOKE_FRAME` and
  `CORINFO_HELP_STOP_FOR_GC`. OpenSSL's and Windows CNG's own code is in no listing.
- Runtime callees that carry secret bytes and were not read, on the ground that they move or clear bytes by a public
  length: `Span<T>` and `ReadOnlySpan<T>` `Slice`, `CopyTo`, `Clear`, their constructors and conversions,
  `SpanHelpers:Memmove`, `SpanHelpers:ClearWithoutReferences`, `CryptographicOperations:ZeroMemory`, and in
  unoptimised callee code `get_Item`, `get_Length`, `MemoryMarshal:Read` and `Write`.
- A listing covers the spike's own types and the callees the reader chose, not the whole call closure (amendment
  A11 of the plan).
- `tools/scan.py` gives an `indexed` row to an instruction whose own memory operand has an index register, and it
  skips `lea`. A load through a pointer that an indexed `lea` computed therefore has no row. The final review found
  no table indexed by a secret value in the units' source, which is the ground for taking no secret row as missed;
  the scan is not a detector that row 4 or the review gate can reuse as it is.
- A JIT listing is one `warm` run, with fixed inputs and ciphertexts that are never rejected, and the JIT's `Tier1`
  code is guided by that run's profile (the listings mark those methods `optimized using Synthesized PGO` or
  `Dynamic PGO`). The reading holds for that profile and that runtime version.
- The vector Poly1305, which part 5 recommends, has no AEAD vector and no rejection case of its own: `aead` and
  `openssh-reject` run the 64-bit and 26-bit candidates only. `poly1305-vec` ties it to the 26-bit candidate (the
  RFC 8439 tag and 1,000 inputs, whole and in pieces), and `throughput` opens the packets it sealed with it.
- The reading by hand went shape by shape: rows that differ only in a frame offset or an address were read once.
  On Windows it went row by row for the units, the entries and the functions of `X25519`, `Field51` and `Field26`.
  In the other functions of the closure the jumps that compare a register or a frame slot with a constant, and
  the element accesses, were counted by shape; `Ntt:Reduce` and `MlKem768:Decrypt`, where the inlined units
  `Ntt:BarrettReduce` and `Poly:Decompress` landed, are among them (`classification-windows-x64.md`, "Rows read
  one by one").
  The Linux listings of the final run were read by difference against those of run 48112725524, whose 472 shapes
  were read in full; attempt 2 of the final run was read by difference against attempt 1.
- The cold figures are for one order of first calls in one process (the text under the cold table), on Linux under
  the JIT only.
- The Windows `cost`, `probe` and listing files were taken at `0125613a8` and the Windows `vectors` and `throughput`
  files at `bfd819bfc`; part 7 says how those commits differ from the measured Linux head.
- One processor per run: the final run's two attempts both ran on the Xeon Platinum 8573C, so the vector Poly1305
  has no figure on the Xeon 6975P-C.

## 7. Commits and runs

- Branch `feat/remote-spike`, never merged. The final run's head, and the commit this note's Linux numbers describe,
  is `1ebf71ea6`. The branch's later commits add result files, this note and the spike's README; none changes code,
  a tool or the workflow.
- Windows results: `probe`, `cost`, the listings, the scan and the classification were taken at `0125613a8`;
  `vectors` and `throughput` at `bfd819bfc`. `1ebf71ea6` differs from `0125613a8` in the listing retry of
  `tools/disasm.sh` with `tools/garbled.py`, and in the vector Poly1305 with its vector group and throughput rows;
  neither touches a unit, an entry or a cost operation.
- Workflow `Remote crypto spike`, all on 2026-12-08 (UTC):

| Run | Head | Processor | What it is |
|---|---|---|---|
| 48031548035 | `9ac547087` | AMD EPYC 9V74 | the OpenSSH reference alone, two attempts (Task 1) |
| 48096796146 | `3af9f5d14` | AMD EPYC 9V74 | failed at `vectors`: incremental SHAKE128 is missing in OpenSSL 3.0.13; one attempt, kept as evidence |
| 48112725524 | `d7b7c8ce6` | Xeon 6975P-C | the first full result, two attempts: measurement 3 fail |
| 48131735561 | `1ebf71ea6` | Xeon Platinum 8573C | the final result, with the vector Poly1305, two attempts: the verdicts of part 1 |
