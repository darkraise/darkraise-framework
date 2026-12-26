#!/usr/bin/env bash
# The check of a change to the Remote module while it is being built: compiles the module, its test support and its tests as one small
# program (tests/Darkraise.Remote.Dev), runs them, and beside that runs the analyzers over the same sources. On Windows it then does the
# same with the module's Windows half (tests/Darkraise.Win32UI.Remote.Dev), beside the tests of the module. Under a minute.
#
#   tools/remote-check.sh                       every test of the module and its half but the Timing ones (those that need an SSH server skip)
#   tools/remote-check.sh SftpCopy KnownHosts   the module alone, and only tests whose id contains one of the texts
#   tools/remote-check.sh --windows [text]...   the Windows half alone; the module is built first when a source of it is newer
#   tools/remote-check.sh [--windows] --list    the ids of all its tests, Timing included; none runs
#
# It builds against a Darkraise.dll without the module (src/Darkraise/bin/without-remote) and the test framework. When one is missing, or
# a source outside the module is newer, it builds them first and says so: that run takes minutes. What it does not see is what only the
# real projects show: the architecture guards and the native build, which the push run holds.
# The tests that reach the Credential Manager run where DARKRAISE_CREDENTIAL_TESTS is 1, and never on the PC of an owner who has not said
# yes; it names those that skipped for that.
# tools/module-check.sh is its body, shared with tools/net-check.sh.
# On Windows it goes through tools/dq/dq (one heavy command at a time on the whole PC); on Linux it runs under the memory cap.
# Logs and the journals are in artifacts/remote-check. Exit: 0 when all is well, 75 when the PC stayed busy and nothing was run
# (run it again), 2 for bad arguments, 1 for anything else.
exec bash "$(dirname "${BASH_SOURCE[0]}")/module-check.sh" remote "$@"
