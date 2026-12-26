"""Breaks the security rules of the Legacy profile one at a time and demands that the tests of planted.md go red (D3 of the plan).

    python docs/dforge/work/2026-12-26-0547-remote-legacy/evidence/planted.py                 every fault
    python docs/dforge/work/2026-12-26-0547-remote-legacy/evidence/planted.py --phase 4       those that planted.md gives phase 4
    python docs/dforge/work/2026-12-26-0547-remote-legacy/evidence/planted.py F1 F15          these

This file holds the faults of this part alone. The machinery is part 8's planted.py: it plants all faults in one build, each behind
`Planted.On("F1")`, runs the named tests with none switched on (all green, none skipped) and then once for each fault, and puts the
sources back however it ends. An entry:

    Fault("F12", "<file below src/Darkraise/Remote>", \"\"\"<text that stands there once>\"\"\", \"\"\"<its replacement>\"\"\", ["Class.Method", ...]),

It refuses to start when a file it changes differs from HEAD, so it runs after a commit, and nobody edits meanwhile.
Exit: 0 when every fault was found, 1 when one was not or the build failed, 2 for bad arguments or a tree that is not clean.
"""

import importlib.util
import pathlib
import sys

HERE = pathlib.Path(__file__).resolve().parent
PART_8 = HERE.parents[1] / "2026-12-25-2315-remote-certificates/evidence"


def load(name):
    """A script of part 8 as a module. Nothing is written beside it."""
    sys.dont_write_bytecode = True
    spec = importlib.util.spec_from_file_location(f"part_8_{name}", PART_8 / f"{name}.py")
    module = importlib.util.module_from_spec(spec)
    sys.modules[spec.name] = module  # its dataclass looks itself up there
    spec.loader.exec_module(module)
    return module


machinery = load("planted")
Fault = machinery.Fault

FAULTS = [
    Fault(
        "F15",
        "Ssh/Transport/SshAlgorithms.cs",
        """    public static SshAlgorithms Modern { get; } = new();""",
        """    public static SshAlgorithms Modern { get; } =
        Planted.On("F15") ? new() { Macs = [.. ModernMacs, SshMacAlgorithm.HmacSha256] } : new();""",
        [
            "LegacyPolicyTests.What_modern_sends_is_not_changed_by_a_byte",
            "LegacyConnectionTests.What_the_default_policy_offers_is_what_it_was",
        ],
    ),
    Fault(
        "F20",
        "Ssh/Transport/KexNegotiation.cs",
        """        Reaches(SshAlgorithms.Legacy, server) && !Reaches(SshAlgorithms.Modern, server);""",
        """        Reaches(SshAlgorithms.Legacy, server) && (Planted.On("F20") || !Reaches(SshAlgorithms.Modern, server));""",
        ["LegacyPolicyTests.A_policy_that_is_narrower_than_modern_is_not_sent_to_legacy"],
    ),
]

if __name__ == "__main__":
    machinery.FAULTS, machinery.HERE, machinery.__doc__ = FAULTS, HERE, __doc__
    if not FAULTS:
        machinery.stop("there is no entry yet")
    sys.exit(machinery.main())
