# Measured on 2026-12-25, before the work (Claude Code 2.1.358, Opus 5.6, 1M window)

- `CLAUDE.md` in the working tree: 126,455 bytes, 806 lines (HEAD `51dd2d205`: 124,998 bytes).
- Its tokens, piped as input to `claude -p --tools ""` and compared with the same call without it: 57,532 - 2,895 =
  **54,637 tokens**, 0.43 per byte. Two parts alone: lines 60-111 0.38, lines 47-59 0.39 per byte.
- First call of a session in this checkout (`session-start.py` over the transcripts): the three newest sessions
  100,691, 100,889 and 101,020; two older ones 111,918 and 112,457, which began with a longer first message or more loaded.
- First call of an agent here: mostly 92,400 to 95,000.
- A session in the user's home folder, with the same profile and no `CLAUDE.md`: 44,336 to 45,091.
- Growth: 28,773 bytes on 2026-08-08, 50,019 on 2026-10-20, 72,439 on 2026-12-05, 124,998 on 2026-12-24.
- The other worktrees' `CLAUDE.md`, compared by blob with every version on master: 13 equal one of them;
  `gamed-studio` differs in 4 lines (the Text entry, a Terminal section of two lines, the namespace list);
  this checkout's branch in 21.
- Not shown: that a nested file loads. Sessions started from a session here are told not to read a folder's
  instructions, so throwaway folders proved nothing. The documentation says it does (plan, "What reading found").
