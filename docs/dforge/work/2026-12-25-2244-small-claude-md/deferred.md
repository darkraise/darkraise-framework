# Deferred

## 1. The other 45,000 tokens a session starts with
- Kind: later
- Why: they come from the host, the plugins, skills and MCP servers of the profile, not from this repository; a session in the home folder starts with as many
- Affects: nothing

## 2. Carry master's own lines over when this branch takes master in
- State: dropped — settled: the merge of `origin/master` 9143888b6 (97f4638df) carried them over; `tools/guides-carry.py` ends with exit 0
- Kind: push or release
- Why: the run merges nothing, and master's `CLAUDE.md` has rules of its own (the `Clipboard` and `PrivateDesktop` exceptions, `DARKRAISE_REAL_INPUT=1`), which are lost from the guides when nobody carries them
- Affects: asked 2, no later phase
- Closing it takes: at the landing of the Remote branches, D9: after `git merge master`, `git checkout <our head before the merge> -- CLAUDE.md`, then `python tools/guides-carry.py <merge base> master` until it ends with exit 0. The testing rules go to `tests/CLAUDE.md`, the Automation list and the namespace line to `src/Darkraise.Win32UI/CLAUDE.md`

## 3. Tool tests that start plain `bash` fail on the Windows PC
- Kind: later
- Why: about 20 files of `tools/tests` start `bash`, which from Python on this PC is the launcher of WSL, so all tool tests together are red here; CI is not touched by it
- Affects: nothing
- Closing it takes: `shutil.which("bash")` in place of `"bash"`, as in `tools/tests/test_remote_ci_scope.py`, then `python tools/tool-tests.py` on this PC
