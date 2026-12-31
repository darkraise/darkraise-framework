# Proposed fixes, one per finding of the reviewer

- F1: phase 5 reads the first run, repairs, and ends with a second `- Stop:` (push the final head). Verify reads that run and dispatches `rest` on that head.
- F2: the cancelling holds for `feat/remote*` branches. The others get it with their own short run (`deferred.md` 2, `Affects: ask 4 on the other branches`), as a
  question to the owner.
- F3: D1 alone becomes phase 1, with a Stop for the cherry-pick. `only: remote` is phase 2, `rest` with gate 20 and the 30-minute rule phase 3; the files that pin
  `inputs.only` are named in their Changes and run in their Checks (without `FrameworkTestsStepsTests`, which starts the real dotnet past the queue).
- F4: `remote` keeps 20 minutes (no job waits for it), the others 15, `framework-agree` 5. `job_times.py` multiplies each measured time by 1.6, because the worst
  runner so far took 1.54 times the median, and fails when a job then passes its limit or the longest chain passes 25 minutes. That is A2.
- F5: gate 20 is written out in the plan: command, green line, budget, applies, at the head that lands. Gates 15 and 16 say what a `feat/remote*` push run holds of
  them and that gate 20 holds the rest.
- F6: no nightly leg. `publish.yml` runs everything at each push to `master`; the table says `master`.
- F7: the group for one `Nightly` at a time uses `queue: max`, if GitHub's reference has it; without it no group, only the cap of 8.
- F8: `evidence/tool-tests-split.md` names every file with its time, by a rule; one that reads a workflow or `gates.md` stays in the push. The plan names the
  namespaces of `test-remote`.
- F9: the plan names all three files. The lock goes beside the slots of `~/bin/dotnet`, one for the PC. An idle compiler is told from a working one by two looks
  one second apart. On Linux `remote-check.sh` uses the memory cap and no `dq`.
- F10: `remote-check.sh` builds `Darkraise.csproj` first when its DLL is missing or older than a source outside the module, and says that this run is a long one.
  The program keeps the name `darkraise-core-tests`, in an output folder of its own.
- F11: A5: each of five runs takes 60 s at most, and their median 45 s at most (today 58 s with the wait).
- F12: the concurrency group names `rest`.
- F13: `CLAUDE.md` and the header comment are in phases 2 and 3.
