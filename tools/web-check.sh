#!/usr/bin/env bash
# The check of a change to src/Darkraise/Web, Layout or Scripting while it is being built: compiles the three folders and the tests of the
# web renderer, with the model of Darkraise Browser and its tests, as one small program (tests/Darkraise.Web.Dev), runs them, and beside that runs the analyzers over the same sources.
#
#   tools/web-check.sh                      every test but the Timing ones
#   tools/web-check.sh Networking FormData  only the tests whose id contains one of the texts
#   tools/web-check.sh --list               the ids of all the tests, Timing included; none runs
#
# It builds against a Darkraise.dll without the three folders and without Documents/Rendering and Documents/Conversion, which use them
# (src/Darkraise/bin/without-web), and the test framework. When one is missing, or a source outside those folders is newer, Css
# included, it builds them first and says so: that run takes longer. What it does not see is what only the real projects show: the
# books' pages, the control in Win32UI, the architecture guards and the native build.
# tools/module-check.sh is its body, shared with tools/remote-check.sh and tools/net-check.sh.
# On Windows it goes through tools/dq/dq (one heavy command at a time on the whole PC); on Linux it runs under the memory cap.
# Logs and the journal are in artifacts/web-check. Exit: 0 when all is well, 75 when the PC stayed busy and nothing was run
# (run it again), 2 for bad arguments, 1 for anything else.
exec bash "$(dirname "${BASH_SOURCE[0]}")/module-check.sh" web "$@"
