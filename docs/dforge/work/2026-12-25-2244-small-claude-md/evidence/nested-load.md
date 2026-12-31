# Does the host load a nested CLAUDE.md here? (2026-12-26, phase 1)

Two fresh agents of the Agent tool, each asked one question about a file of `src/Darkraise.WpfEx`, with no word of a guide.
Read from their transcripts (`<session 36e802cc>/subagents/agent-<id>.jsonl`):

| Agent | Its one call | After the call | Before it |
|---|---|---|---|
| `ae70604a1b6dff3b3` | `Read` of `RelayCommand.cs` | attachment `nested_memory`, `src\Darkraise.WpfEx\CLAUDE.md` | no `nested_memory` |
| `a9b80f013721478f3` | Bash, `cat src/Darkraise.WpfEx/DarkraiseTheme.cs` | the same attachment | no `nested_memory` |

So both ways of opening a file load the guide of its folder, once, after the call. A main session is tried in Verify (A2).

Their first call had 80,129 and 80,128 tokens. The lists of agents and MCP instructions come with the second call in this
version of the host, not the first: 91,439 and 89,735 then, the guide included. Their root file was the one this session
started with, not the one on disk, so they say nothing about the size after the change.
