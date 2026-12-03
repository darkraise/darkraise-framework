"""Acceptance tests for the core suite migration: every moved file is the original less its xUnit using lines.

Run: python3 -m unittest tools/tests/test_core_suite_migration_acceptance.py -v
"""

import os
import subprocess
import unittest

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
BASE = "4fd027d7d"
MIGRATED = "2a6771a2501706051766ba2fc1e2c90769d390db"
HOST = "tests/Darkraise.Core.Tests"
ORIGIN = "tests/Darkraise.Tests"
XUNIT_USINGS = ("using Xunit;", "using Xunit.Sdk;")

NEW_FILES = {"Portability/TimingTraitTests.cs"}

EDITED = {
    "Configurations/JsonConfigFileProviderTests.cs": "spec 3.2: passes a source-generated JSON context; spec 3.2: its fallback test moved to ReflectionFallbackTests",
    "Extensions/HttpClientExtensionsJsonTests.cs": "spec 3.2: its fallback test moved to ReflectionFallbackTests",
    "Serialization/JsonResolutionTests.cs": "decision 7: a reflection-fallback test moved to ReflectionFallbackTests",
    "Settings/SettingsRegistrationTests.cs": "spec 3.2: passes a source-generated JSON context",
    "Settings/SettingsStoreTests.cs": "spec 3.2: passes a source-generated JSON context",
    "Settings/SettingsStoreUserFolderTests.cs": "spec 3.2: passes a source-generated JSON context",
    "Jobs/Client/JobClientTests.cs": "spec 3.2: passes a source-generated JSON context",
    "Jobs/Server/JobExecutorTests.cs": "spec 3.2: passes a source-generated JSON context, its direct Serialize call included",
    "Jobs/Server/JobRegistryExecutionTests.cs": "spec 3.2: passes a source-generated JSON context; spec 3.2: its fallback test moved to ReflectionFallbackTests",
    "Net/Http/RestClientJsonTests.cs": "spec 3.2: its fallback test moved to ReflectionFallbackTests",
    "Net/Http/RestRequestBuilderTests.cs": "spec 3.2: passes a source-generated JSON context, with a named body type in place of an anonymous one",
    "ManualClockTests.cs": "spec 3.3: its assembly guard moved to ManualClockGuardTests on xUnit",
    "Games/SpaceRanger/Quests/QmConversionTests.cs": "decision 6: compares written bytes in place of Assert.Equivalent",
    "Games/SpaceRanger/ScriptSchemaCorpusTests.cs": "spec 3.2: XunitException becomes AssertionFailedException",
    "Games/SpaceRanger/Quests/Player/UpstreamPlayer.cs": "spec 3.2: XunitException becomes AssertionFailedException",
}


def git(*args, check=True):
    return subprocess.run(
        ["git", *args], cwd=ROOT, capture_output=True, text=True, encoding="utf-8", check=check, timeout=60
    )


def tracked(suffixes):
    listed = git("ls-files", "-z", "--", HOST).stdout.split("\0")
    return sorted(name for name in listed if name.endswith(suffixes))


def without_leading_blank_lines(lines):
    index = 0
    while index < len(lines) and lines[index].strip() == "":
        index += 1
    return lines[index:]


def added_on_branch():
    log = git("log", "--diff-filter=AR", "--format=commit %H", "--name-only", f"{BASE}..{MIGRATED}", "--", HOST).stdout
    added, commit = {}, None
    for line in log.splitlines():
        if line.startswith("commit "):
            commit = line[len("commit ") :]
        elif line.strip() and line not in added:
            added[line] = commit
    return added


def rename_violations(new_files, edited):
    violations = []
    added = added_on_branch()
    for name in tracked((".cs",)):
        relative = name[len(HOST) + 1 :]
        if relative.startswith(("IO/", "Text/")) or relative in new_files:
            continue
        if name not in added:
            continue
        original = git("show", f"{BASE}:{ORIGIN}/{relative}", check=False)
        if original.returncode != 0:
            violations.append(f"{relative}: no original at {BASE}")
            continue
        if relative in edited:
            continue
        expected = [line for line in original.stdout.lstrip("\ufeff").splitlines() if line.rstrip("\r") not in XUNIT_USINGS]
        actual = git("show", f"{added[name]}:{name}").stdout.lstrip("\ufeff").splitlines()
        if without_leading_blank_lines(expected) != without_leading_blank_lines(actual):
            violations.append(f"{relative}: differs from {BASE} beyond the using lines")
    return violations


class MovedFiles(unittest.TestCase):
    def test_a7_moved_files_are_renames(self):
        self.assertEqual([], rename_violations(NEW_FILES, EDITED))

    def test_a7_moved_files_name_no_xunit(self):
        offenders = []
        for name in tracked((".cs", ".csproj")):
            with open(os.path.join(ROOT, name), encoding="utf-8-sig") as handle:
                if "Xunit" in handle.read():
                    offenders.append(name)
        self.assertEqual([], offenders)


if __name__ == "__main__":
    unittest.main()
