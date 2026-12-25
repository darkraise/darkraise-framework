# Read from the transcripts of the Verify session (2026-12-26, Claude Code 2.1.358, Opus 5.6)

Session `4f74ffee`, started by the cockpit, and its agent `a9228b0371c857230`. Neither prompt names a guide of Git.

## A2: the nested guide

| Kind | Opened | `nested_memory` after that call | `nested_memory` before it |
|---|---|---|---|
| main session | Read of `src/Darkraise/Git/Bisect/GitBisect.cs` | `src\Darkraise\CLAUDE.md`, `src\Darkraise\Git\CLAUDE.md` | none |
| agent | Read of `src/Darkraise/Git/Archiving/GitArchive.cs` | the same two | none |

## A8: tokens of the first call

| | Before | After | Less |
|---|---|---|---|
| Session started by the cockpit | 83,490 (`36e802cc`, first message 1,815 characters) | 34,110 (first message 1,635) | 49,380 |
| Agent | 80,128 and 80,129 (`nested-load.md`) | 30,823 | 49,305 |

These pairs are like with like: in both, the lists of MCP servers, agents and skills come with the second call. The plan's
"before" of about 101,000 and 93,000 is of sessions and agents that had those lists in their first call, so its
"expected" 55,000 and 47,000 must not be held against 34,110 and 30,823 directly. Taking the same 49,400 and 49,300 off:
about 51,500 for a session the owner starts and about 43,700 for an agent. That is reckoned, not measured.

The first messages differ by some 60 tokens in the pair of sessions. One session and one agent were measured after.
