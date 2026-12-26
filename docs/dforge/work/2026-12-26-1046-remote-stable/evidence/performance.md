# Performance: what is known, where a bar will be missed (ask 18)

Paths without a root are under `src/Darkraise/Remote/`, dated folders under `docs/dforge/work/`. The numbers of §1 and §2 are from papers, the rest is read in code; "memory" = neither.
Spec = `docs/dforge/specs/2026-12-07-remote-module-design.md`; spike = `docs/dforge/notes/2026-12-08-remote-crypto-spike.md`.

## 1. Bars and measurements

| Bar (exact) | Measured | Never measured |
|---|---|---|
| R7(a), spec:132: "an SFTP download and an upload of a 1 GiB file reach at least 0.9 times the throughput of OpenSSH's `sftp`", once with `aes256-gcm@openssh.com`, once with `chacha20-poly1305@openssh.com`. As a row: time ≤ 1.1111 | nothing | all four rows, any machine, any build |
| R7(b), spec:137: 10,000 one-byte writes echoed, and "one packet each way", change `GC.GetTotalAllocatedBytes(true)` by 0, best of five | holds: 0 bytes, GCM and ChaCha20, native only, win-x64 and CI linux-x64 (`2026-12-23-0110-remote-ssh/verify.md` A4). `SshTransportAllocationTests.One_packet_each_way_allocates_nothing`, `SshChannelAllocationTests.A_keystroke_and_its_echo_allocate_nothing` | arm64, macOS |
| R7(c), spec:145: Ed25519, `curve25519-sha256`, "at most 1.25 times the wall time of `ssh` in batch mode" | 338.5 against 1,221.1 ms for ten connects, **0.277**; mlkem (no bar) 343.4 against 1,227.9, 0.280. Run 51335449967, 2026-12-23, `440330016`, hosted Linux, native x86-64-v3 | default native build, JIT |
| R24, spec:172: "the rows of R7 gathered and the remaining ones added" | two connect rows exist (`tests/Darkraise.Benchmarks/rows.json:1048,1062`) | keystroke, channels, rekey (draft, no bar) |
| SFTP memory: 256 MiB moved < 16 MiB allocated | holds, `SftpAllocationTests.Moving_256_MiB_allocates_less_than_16` | - |

(a) and (c) are "reported and not gated"; on a miss the owner decides.

## 2. ChaCha20-Poly1305

**Kernels** (`Cryptography/`). `ChaCha20.cs:68` `Xor`: 256-bit from 512 bytes, 128-bit from 256, scalar. `Poly1305.cs:174`: 128-bit or scalar; **no 256-bit Poly1305**. `OpenSshChaChaPoly.cs` makes two passes (`Authenticate:110`, `Crypt:99`).

**How 256 bits are reached.** `KernelAcceleration.cs:21` reads `Vector256.IsHardwareAccelerated` once. True under the JIT on an AVX2 processor and with `IlcInstructionSet=x86-64-v3`; **false in a default native build on every processor** (spike's probe table). No run-time dispatch.

**Measured** (spike, 2026-12-08, 32 KiB packets, kernel alone, two attempts; bold = times the download rate of `sftp` 9.6p1 with chacha, a whole transfer):

| Processor | `sftp` down/up MiB/s | default native | native v3 | platform `ChaCha20Poly1305` (OpenSSL) |
|---|---|---|---|---|
| Xeon Platinum 8573C | 547/506 | 741 = **1.354, 1.361** | 1,108, 1,136 = 2.02, 2.07 | 2,874 to 2,893 |
| Xeon 6975P-C, with a scalar Poly1305 | 804/668, 697/641 | 780 = **0.97, 1.12** | 1,110 = 1.38, 1.59 | from 3,715 |

**Two different bars.** 1.35 against 1.5 is the *kernel alone* over sftp's *whole transfer* (the spike's margin); R7(a) compares whole transfers. "The bar with the 256-bit kernels" (`2026-12-22-0433-remote-module/design.md:132`): R7(a) is judged in `darkraise-bench`, whose project sets `IlcInstructionSet=x86-64-v3` (`Darkraise.Benchmarks.csproj:18-20`), so with 256-bit ChaCha20 and 128-bit Poly1305. No row shows what a default application gets.

**Time left for all else** (my arithmetic; a download at 0.9 of `sftp`, ns per byte): 8573C 1.94 in all, the cipher 1.29 (default) or 0.86 (v3); 6975P-C 1.32 in all, the cipher about 1.02 or 0.67 with today's Poly1305 (estimated). **There the default build has 0.3 ns left and can miss.**

**README text proposed** (new section *Performance*; `README.md:1523` names the paths, but no number, property or refused machine):

> A NativeAOT build for x64 at the default instruction set has only the 128-bit ChaCha20, whatever the processor offers. The cipher alone then moved 741 MiB/s where the 256-bit path moved 1,108 (Xeon Platinum 8573C, 2026-12-08). The JIT takes the wider path by itself. A NativeAOT application gets it with
>
> ```xml
> <PropertyGroup Condition="'$(RuntimeIdentifier)' == 'linux-x64' or '$(RuntimeIdentifier)' == 'win-x64'">
>   <IlcInstructionSet>x86-64-v3</IlcInstructionSet>
> </PropertyGroup>
> ```
>
> Such a program ends at its start, with "The required instruction sets are not supported by the current CPU.", on a processor without AVX2, BMI1, BMI2, FMA, LZCNT and MOVBE: Intel before Haswell (2013), many Pentium, Celeron and Atom models, most AMD before Zen, and virtual machines that hide AVX2. AES-GCM is the platform's own and does not depend on this.

The message is in the runtime pack 10.0.16, the abort in `tests/Darkraise.AotTests/README.md:80`; the families: memory.

## 3. Hot paths

**Receive, one 32 KB CHANNEL_DATA** (one loop on the pool, `Ssh/Transport/SshTransport.cs:581`)
1. `SshTransportReceiver.MakeRoom:81` moves the unread part packet (to 32.9 KB) to the front before each read. *Copy 0.*
2. `_stream.ReadAsync` (`:621`), at most 132 KiB (`:33`). *Copy 1, the only socket call and await*, per read, not per packet. Socket buffers are not set (`Connections/DirectRoute.cs:165`).
3. `Open:107` → `PacketOpener.TryOpen:68`, in place. GCM: one `AesGcm.Decrypt` (`GcmPacketCipher.cs:38`). ChaCha: a Poly1305 pass, a ChaCha20 pass, three single scalar blocks.
4. `Deliver:445` → `SshChannelMultiplexer.OnPacket:218` (lock) → `SshChannel.OnData:374` (lock). Shell or command: *copy 2* into segments (`SshChannelReceiveBuffer.Append:41`) or a waiting read, *copy 3* in `Read:72`. SFTP: straight to the sink, then the lock again.
5. A WINDOW_ADJUST per 512 KiB. About five locks per packet, no allocation.

**Send, one 32 KB packet** (`SshTransport.cs:660`): `SshTransportSender.Fill:27` gathers up to four; each takes three locks (`NextPayload:460`, `TakePacket:261`, `SshChannel.Take:608`), is copied under the last (*copy 1*) and sealed in place (`PacketSealer.Seal:57`). Then one `WriteAsync` and `FlushAsync` (`:677-678`, *copy 2*). Sealing and writing never overlap. No allocation.

**SFTP read request** (255 KiB with OpenSSH, 32 KiB without `limits@openssh.com`), in `Sftp/Transfers`: `SftpReadPipeline.ReadAsync:61` → `AskAhead:123` (window and session locks) → `Ask:244` → channel; about eight in flight in the first 2 MiB window. Answer: copied into a rented body (`Protocol/SftpSessionReceiver.cs:187`); `SftpSession.OnAnswer:139` completes the call and the transfer goes on **on another pool thread**; `SftpDownloadTarget.WriteAsync:147` awaits one `RandomAccess.WriteAsync` at a time; `SftpReply.Dispose:38` **clears the whole 256 KiB array**. Per piece it allocates call, message, reply, async boxes.

**SFTP write request**: `SftpUpload.SendAsync:82` reads the file straight behind the header of a rented message → `SftpWritePipeline.WriteAsync:62` → session sender (two in the link at once) → channel; the array is cleared (`SftpMessage.cs:165`); one STATUS per piece.

## 4. Likely causes of a miss, ranked

| # | Cause, place | Confirm cheaply | A mend touches |
|---|---|---|---|
| 1 | 128-bit ChaCha20 in the default build | publish the bench without the property | V-2 |
| 2 | Small reads: a client faster than the server drains the socket, then waits for epoll and a pool hop (`SshTransport.cs:621`) | counters: bytes per read, share completed synchronously; `DOTNET_SYSTEM_NET_SOCKETS_INLINE_COMPLETIONS=1` changes no code | `ReceiveAsync`, `MakeRoom`; `SO_RCVBUF` in `DirectRoute` |
| 3 | 128-bit Poly1305: about half of the cipher's time in v3 | micro row, profile | `Poly1305.cs`: a 256-bit path (`SimdGuardTests`) |
| 4 | Upload: seal and socket write in series | two stopwatches, `Fill` and `WriteAsync` | second output buffer in `SshTransportSender` |
| 5 | Copy 0 per read | counter of moved bytes | compact only when less than a packet is free |
| 6 | Clearing 256 KiB per piece | micro row | leave it: a security decision |
| 7 | One awaited file write per piece, two pool hops, two CPUs | the row with three CPUs | write behind by one piece |
| 8 | `OptimizationPreference` unset; a rekey per 1 GiB (`SshTransportOptions.cs:22`) | publish with `Speed` | a README line |

The GCM rows show 2, 4 and 5 most. One `sshd` caps both sides and hides small faults.

### Findings
- **V-1 High**: R7(a) for ChaCha20 is judged only in a build that no default application has. Mend: run the two chacha rows with a default publish too; both numbers go into the README.
- **V-2 High (chance)**: the platform's `ChaCha20Poly1305` gives the same payload bytes with the nonce `00×8 ‖ sequence number` (`OpenSshChaChaPolyTests.A_payload_is_encrypted_as_by_the_platforms_aead`). As the ChaCha20 pass, its own tag dropped and the module's Poly1305 kept, it should reach about 1,300 MiB/s on the 8573C in a **default** build (estimate, 2.3 times `sftp`), more than v3 today. No gain on Windows (~559 against 1,218). Mend: choose per platform; check 0 bytes per call; clear the spare tag, made with the same one-time key; gate 19. Guard RG6 allows the type.
- **V-3 Medium**: `design.md:132` and old D2 promise the README a sentence with 1.35; that is one processor and the spike's code, and the 6975P-C gave 0.97. Mend: MiB/s with processor and date.
- **V-4 Medium**: the draft's README lacks the sentence. Mend: §2's text.
- **V-5 Medium**: old contract item 19 keeps a ledger line per run; `tests/Darkraise.Benchmarks/results.jsonl` has none of Remote. Mend: `run.py ledger` in the README's commit.
- **V-6 Low**: 0.277 sets a process start per connect against none (`verify.md`); the README must say so.
- **V-7 Low**: the spike used `sftp` 9.6p1, the harness 10.6p2; no GCM rate was ever taken.

## 5. A bounded phase

A dispatch moves 4 rows × 2 sides × 5 rounds × 6 passes = 240 GiB: 8 minutes at 500 MiB/s, plus build and hashing (job limit 45).

1. Dispatch the four rows as drafted (`tools/ci-dispatch.sh --expect-step "Benchmark" bench=true 'bench_rows=remote.sftp-*'`). All ≤ 1.1111: keep the line, **stop**.
2. A ratio within 0.1 of the bar: dispatch again; the processor changes between runs.
3. One dispatch of a scratch commit that only sets switches: inline completions, `Speed`.
4. One dispatch of a scratch commit with the counters of causes 2, 4, 5, and `perf record` if the runner allows it.
5. At most **three** mends, one at a time, largest measured share first, each proved in an in-memory micro row before its dispatch.

**Stop** when the bar holds, after the third mended dispatch, or when a mend gains less than 3 %. Ratio, processor, date and cause then go into README and `verify.md`, and the owner decides (R7). At most seven dispatches.
Decide V-2 before step 1, or the rows run twice.

## 6. Windows PC against Linux runner

| Without sshd on Windows | Only Linux with OpenSSH |
|---|---|
| MiB/s of each kernel at each width (JIT, default, v3) | R7(a), R7(c): `run.py:1022` refuses other systems |
| cost per byte and allocation of transport and SFTP against `SshServerPeer`/`SftpServerPeer` | epoll, pool and `/dev/shm` (causes 2, 7) |
| counters of causes 4 to 6, relative gain of a mend | speed of OpenSSL's AES-GCM and ChaCha20, so V-2's gain; README numbers |

In-memory runs hold the scripted server too: read differences only.

## Not settled by reading
- Whether `X86.Aes.IsSupported` (`KernelAcceleration.cs:29`) is a run-time check in a default native build (memory: yes). If not, `Modern` puts ChaCha20, the slowest path, first (`Ssh/Transport/SshAlgorithms.cs:83`). One assert in a default native x64 test settles it.
- Whether `ChaCha20Poly1305.Encrypt` allocates per call on Linux, and V-2's real rate: one micro row.
- What a socket read returns at full speed: cause 2's counter. The rate of `sftp` with GCM: step 1.

## Not read
The spike's code and constant-time tables; most of `run.py`; `SftpFileStream`, tree transfers; the draft's rows without a bar; OpenSSH's sources. Nothing ran.
