#!/usr/bin/env bash
# The check of a change to src/Darkraise/Net while it is being built: compiles the folder, with the only code of the library that uses
# it (Telegram, Crawling and in Llm the folders Http, Anthropic, OpenAi, OpenAiCompatible, Gemini and Ollama), and the tests of all
# these and of the rest of Llm as one small program (tests/Darkraise.Net.Dev), runs them, and beside that runs the analyzers over the
# same sources. Under a minute.
#
#   tools/net-check.sh                     every test but the Timing ones
#   tools/net-check.sh RestClient SseRead  only the tests whose id contains one of the texts
#   tools/net-check.sh --list              the ids of all the tests, Timing included; none runs
#
# It builds against a Darkraise.dll without these folders (src/Darkraise/bin/without-net) and the test framework. When one is missing,
# or a source outside the folders is newer, it builds them first and says so: that run takes minutes. What it does not see is what only
# the real projects show: the architecture guards, the native build, the fuzz targets and the tests that start a second process
# (*ProcessTests.cs, ChildPeer.cs).
# tools/module-check.sh is its body, shared with tools/remote-check.sh.
# On Windows it goes through tools/dq/dq (one heavy command at a time on the whole PC); on Linux it runs under the memory cap.
# Logs and the journal are in artifacts/net-check. Exit: 0 when all is well, 75 when the PC stayed busy and nothing was run
# (run it again), 2 for bad arguments, 1 for anything else.
exec bash "$(dirname "${BASH_SOURCE[0]}")/module-check.sh" net "$@"
