"""Takes [Experimental("DRREMOTE001")] off the Remote module, once (rule 35 of the contract), and prints what it changed.

    python docs/dforge/work/2026-12-26-1046-remote-stable/evidence/unmark.py [--dry]

It reads the files that `git grep` finds, and changes nothing unless each of them ends without the mark: a file with the mark in a place that
nobody thought of stops it. The guards that forbid the mark keep the word. A second start finds nothing to do.
"""

import re
import subprocess
import sys
from collections import Counter
from pathlib import Path

ROOT = Path(__file__).resolve().parents[5]
MARK = "DRREMOTE001"
GUARDS = {
    "tests/Darkraise.Core.Tests/Remote/RemoteDocumentationTests.cs",
    "tests/Darkraise.Tests/Remote/Guards/RemoteModuleGuardTests.cs",
}
USING = "using System.Diagnostics.CodeAnalysis;\n"
# The names of that namespace. A file that has none of them once the mark is gone does not need the using.
NAMES = re.compile(
    r"(?<!Assert\.)\b(?:AllowNull|ConstantExpected|DisallowNull|DoesNotReturn\w*|Dynamic(?:allyAccessed\w+|Dependency)|ExcludeFromCodeCoverage|Experimental\w*"
    r"|Feature(?:Guard|SwitchDefinition)|MaybeNull\w*|MemberNotNull\w*|NotNull(?:When|IfNotNull|Attribute)?|Requires(?:AssemblyFiles|DynamicCode|UnreferencedCode)"
    r"|SetsRequiredMembers|StringSyntax\w*|(?:Unconditional)?SuppressMessage|UnscopedRef)\b"
)
IN_CSPROJ = [
    (";DRREMOTE001", ""),
    ("; DRDATA001 and DRREMOTE001: the experimental data and Remote modules.", "; DRDATA001: the experimental data module."),
    ("; DRREMOTE001: the experimental Remote module.", "."),
    ("; DRREMOTE001: the Remote module's\n         types are experimental. -->", ". -->"),
    ("; DRREMOTE001: the Remote module's\n         types are marked experimental, and the tests name them. -->", ". -->"),
    ("    <!-- DRREMOTE001: the Remote module's types are experimental. -->\n", ""),
    ("    <NoWarn>$(NoWarn)</NoWarn>\n", ""),
]
BY_HAND = {
    "docs/dforge/gates.md": [
        (
            "namespace that declares the contract it implements, that it references no other Remote namespace but the root, and\n"
            '  its `[Experimental("DRREMOTE001")]` attribute; a clause with nothing to name in the change is satisfied by saying so\n',
            "namespace that declares the contract it implements, and that it references no other Remote namespace but the root;\n"
            "  a clause with nothing to name in the change is satisfied by saying so\n",
        )
    ],
    "tools/tests/test_remote_gates_acceptance.py": [
        (
            '" declares the contract it implements, that it references no other Remote namespace but the root, and its"\n'
            "        ' [Experimental(\"DRREMOTE001\")] attribute; a clause with nothing'\n",
            '" declares the contract it implements, and that it references no other Remote namespace but the root; a clause with nothing"\n',
        )
    ],
    "tools/tests/test_remote_test_servers_qa_acceptance.py": [
        (
            'implements, that it references no other Remote namespace but the root, and its [Experimental(\\"DRREMOTE001\\")] attribute; a clause',
            "implements, and that it references no other Remote namespace but the root; a clause",
        )
    ],
    "src/Darkraise/Remote/CLAUDE.md": [('(namespaces `Darkraise.Remote.*`, every public type `[Experimental("DRREMOTE001")]`)', "(namespaces `Darkraise.Remote.*`)")],
    "src/Darkraise.Win32UI/CLAUDE.md": [('(namespace `Darkraise.Win32UI.Remote`, every type `[Experimental("DRREMOTE001")]`)', "(namespace `Darkraise.Win32UI.Remote`)")],
    "src/Darkraise/Remote/INTERNALS.md": [
        ('- Every public type of the module carries `[Experimental("DRREMOTE001")]`.\n', "- Nothing of the module carries `[Experimental]`.\n"),
        (
            'RG5. Every top-level public type carries `[Experimental("DRREMOTE001")]`; no public type',
            "RG5. No type, no member and not the assembly carries `[Experimental]`; no public type",
        ),
    ],
    "tests/Darkraise.Core.Tests/Remote/Surface/RemoteSurfaceRules.cs": [
        ("// DRREMOTE001: the rules are about the module's public types and name some of them.\n#pragma warning disable DRREMOTE001\n\n", "")
    ],
    "tests/Darkraise.Tests/Remote/CoreTestsPartsTests.cs": [
        (
            "NullableContextOptions.Enable,\n                specificDiagnosticOptions: [new(\"DRREMOTE001\", ReportDiagnostic.Suppress)]\n",
            "NullableContextOptions.Enable\n",
        )
    ],
    "tests/Darkraise.Win32UI.Tests/Remote/RemoteMarkingTests.cs": [
        (
            """    public void Each_type_is_marked_experimental_with_the_modules_id() =>
        Assert.Empty(
            Types
                .Where(type => type.GetCustomAttribute<ExperimentalAttribute>(inherit: false)?.DiagnosticId != "DRREMOTE001")
                .Select(type => type.Name)
        );
""",
            """    public void Nothing_is_marked_experimental()
    {
        Assert.False(WindowsHalf.IsDefined(typeof(ExperimentalAttribute)));
        Assert.Empty(
            Types
                .SelectMany(type => type.GetMembers(Declared).Prepend(type))
                .Where(member => member.IsDefined(typeof(ExperimentalAttribute), inherit: false))
                .Select(member => $"{member.DeclaringType?.Name}.{member.Name}")
        );
    }
""",
        )
    ],
}


def marked():
    found = subprocess.run(["git", "grep", "-l", MARK, "--", ".", ":!docs/dforge"], cwd=ROOT, capture_output=True, text=True, check=True)
    return [name for name in [*found.stdout.splitlines(), "docs/dforge/gates.md"] if name not in GUARDS]


def without(name, text):
    """The text without the mark, and the kinds of change."""
    kinds = Counter()
    if name in BY_HAND:
        pairs = BY_HAND[name]
    else:
        pairs = IN_CSPROJ if name.endswith(".csproj") else []
    for old, new in pairs:
        if name in BY_HAND and text.count(old) != 1:
            raise SystemExit(f"{name}: {text.count(old)} times, not once: {old[:90]!r}. Nothing was changed")
        kinds["text"] += text.count(old)
        text = text.replace(old, new)
    if name.endswith(".cs"):
        text, kinds["mark"] = re.subn(r'^[ \t]*\[Experimental\("DRREMOTE001"\)\]\n', "", text, flags=re.M)
        if kinds["mark"] and USING in text and not NAMES.search(text.replace(USING, "")):
            text = text.replace(USING, "", 1)
            # A file whose only using it was begins with its namespace.
            text = text.lstrip("\n")
            kinds["using"] = 1
    return text, kinds


def main():
    changed, kinds, left = {}, Counter(), []
    for name in marked():
        old = (ROOT / name).read_bytes().decode("utf-8")
        bom, crlf = old.startswith("\ufeff"), "\r\n" in old
        new, found = without(name, old.removeprefix("\ufeff").replace("\r\n", "\n"))
        if MARK in new:
            left += [f"{name}: {line.strip()}" for line in new.splitlines() if MARK in line]
        changed[name] = ("\ufeff" if bom else "") + (new.replace("\n", "\r\n") if crlf else new)
        kinds += found
    if left:
        print("\n".join(left), "Nothing was changed: these would keep the mark", sep="\n")
        return 1
    if "--dry" not in sys.argv:
        for name, text in changed.items():
            (ROOT / name).write_bytes(text.encode("utf-8"))
    folders = Counter("/".join(name.split("/")[:2]) for name in changed)
    print(*(f"{count:4} {folder}" for folder, count in sorted(folders.items())), sep="\n")
    print(f"{len(changed)} files: {kinds['mark']} marks, {kinds['using']} usings, {kinds['text']} other places")
    return 0


if __name__ == "__main__":
    sys.exit(main())
