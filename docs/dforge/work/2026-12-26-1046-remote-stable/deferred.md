# What this part leaves for later

## 1. What a jump host uses is in the log alone
- Kind: later
- Why: the `Info` of a hop cannot be reached from the connection behind it; parts 9 and 10 both worked around it. A member can come without a break
- Affects: nothing

## 2. Two connectors for the same agent are not equal
- Kind: later
- Why: two sessions of one connection that forward two `new PageantConnector()`, or two `SshAgentConnector.NamedPipe("x")`, are refused, because the connectors are compared by reference. One object for both works; a comparison by value can come without a break
- Affects: nothing

## 3. Speed on macOS, arm64 and a real network
- Kind: later
- Why: the harness needs Linux on x64 with AVX2 and measures over loopback. No machine of the other kinds is at hand
- Affects: nothing

## 4. A Poly1305 with 256-bit vectors
- Kind: later
- Why: it is about half of the cipher's time in the wide build, but it is worth its review only when a row misses its bar for it; phase 16 may take it as one of its three mends
- Affects: nothing

## 5. Members that can come without a break
- Kind: later
- Why: `RemoteProtocolException.Limit`, the size of a short host key on `SshAlgorithmException`, a half close of a tunnel, `HostKeyContext.AllowsBareKey`, public constructors of exceptions for an application's tests. Each waits for somebody who needs it
- Affects: nothing

## 6. Some checks at the end of a phase took longer than a minute

- Kind: not done
- Why: asked 42 and A10 say a minute at most. By the Log `tools/remote-check.sh` took 66 s in phase 3, beside ten files of tool tests; 68 s in phase 5, 73 s once in phase 15 and 77 s in phase 18, beside builds of other sessions; 131 s once in phase 17, because the changed `Darkraise.csproj` had the core library built first; and 65 s once in Verify. The other checks took 18 to 59 s, and on the last head it takes 54 s. The rest of asked 42 is met: small phases, each committed and checked, and nobody waited for a run for longer than 30 minutes
- Affects: asked 42, no later phase
- Closing it takes: nothing to build; the owner's word that the checks as they were are good enough
- Judged: dforge:judge-opus

## 7. What only a person at a device can try

- Kind: your check
- Why: `evidence/by-hand.md` has the steps: an old device (1), a touch of a security key (2), how a full-screen program such as `vim` or `htop` looks in Windows Terminal and in `conhost.exe`, and in a window that grows (4.2, 5.2), a terminal of macOS (6), Pageant's own window and a serial adapter (7). The rest of a Windows console was run without a person, with `cmd` and in part with PowerShell: `evidence/console_check.sh`
- Affects: asked 40, no later phase
- Closing it takes: a look at `vim` over `connect`, two minutes; the others when a device is at hand
- Judged: dforge:judge-opus

## 8. `connect` did not end once at Dropbear 2013.60

- Kind: later
- Why: in push 3 (run 51982201010) the check `connect-mode-end` waited 10 s for the end of the program behind `exit 5`. The cause is not known. It has not come again in the starts since, the last push among them. When it does, `tools/remote/sample.py` prints what both sides wait for: begin there with dforge:debugging
- Affects: nothing

## 9. A time limit of the image engine is tight on GitHub's Windows runner

- Kind: later
- Why: `PngApngQaAcceptanceTests.a20_the_worst_case_seed_holds_a_2048_canvas_of_16_bit_rgba_and_decodes_every_frame_under_2_seconds` took 2.195 s in run 51992173615 and was red; in the next one, run 52000457812, it held. This branch changes no file of that engine. The other 15 red tests of a `windows=true` dispatch are items 5 and 6 of part 10's `deferred.md`
- Affects: nothing

## 10. The job `test-remote` has little room on a slow runner

- Kind: later
- Why: it ran 10.4 minutes in the last push (run 52000429465), which is 16.7 of its 15 at 1.6 times (`job_times.py`), and 6.7 and 7.5 minutes in the two pushes before. Every step of it was slower that time, the build and the download too. D9 has such a job made faster or split before the next push: whoever pushes next looks at it first
- Affects: nothing
