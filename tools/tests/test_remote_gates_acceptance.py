"""Acceptance tests for the Remote gates of the remote test servers spec (§3.9), written from the spec's text.

The spec calls "Remote review" gate 11; it is gate 19 since the module landed on a master that had taken 11 to 18, and
it carries the fields every review gate there has.

The clauses are compared with backticks removed: the manifest sets code and paths in backticks, the spec quotes each
clause inside one code span and so cannot.
"""

import os
import re
import sys
import unittest

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)

from test_gates_manifest import MANIFEST, parse  # noqa: E402

TITLES = [
    "Branch contains master",
    "No new project",
    "Conformance pending marks",
    "Fuzz floor",
    "Push run green",
    "Full corpus",
    "Untrusted-input contract",
    "Documentation",
    "Data review",
    "NativeAOT matrix",
    "Start gate",
    "Ratchet held",
    "Scene budgets",
    "Last sweep green",
    "Core suite",
    "Tool tests",
    "Asset sweep",
    "Visual capture",
    "Remote review",
    "Rest of the suite",
]

GATE_19 = {
    "Command": "true",
    "Evidence": "review",
    "Tier": "branch",
    "Budget": "1s",
    "Paths": "src/Darkraise/Remote/* src/Darkraise.Win32UI/Remote/* src/Darkraise.Win32UI/Platform/Windows/Remote/*",
    "Applies": (
        "changes under src/Darkraise/Remote/, src/Darkraise.Win32UI/Remote/ or"
        " src/Darkraise.Win32UI/Platform/Windows/Remote/"
    ),
    "Green": (
        "the reviewer names, for each kernel of Darkraise.Remote.Cryptography the change touches, every line where a"
        " secret could reach a branch, a table index, a division or another variable-time instruction, or that there"
        " is none, the line that compares a tag or MAC with CryptographicOperations.FixedTimeEquals before a byte of"
        " the payload is used, and the line that clears each key and intermediate secret; for each public member the"
        " change adds that carries a password, a passphrase or a private key, its type, which is not string; for each"
        " log call and exception message the change adds that carries text a peer supplied, the call that escapes it,"
        " and that no payload byte and no secret is logged at any level; for each path the change adds that can"
        " complete a key exchange, the line where the host key verifier is called before the keys are used; for each"
        " hash, MAC or cipher the change names by value or by mode (HashAlgorithmName, CipherMode), that it is not"
        " MD5, that nothing a connection negotiates has CBC, and that SHA-1 is there only for an algorithm that"
        " SshAlgorithms.Legacy holds and Modern does not; and for each type the change adds under"
        " src/Darkraise.Win32UI/Remote/ or src/Darkraise.Win32UI/Platform/Windows/Remote/, the core namespace that"
        " declares the contract it implements, and that it references no other Remote namespace but the root; a clause with nothing"
        " to name in the change is satisfied by saying so"
    ),
    "Why": (
        "remote R5 and the constant-time rule of the programme spec's §4.5 are not machine-checked; guard RG6 sees"
        " types and not an algorithm named by value or a cipher's mode; and the guards scan Darkraise.dll only, so the"
        " Windows half's rules (§4.2) are seen only by a reviewer."
    ),
}

# Gates 7 and 8 as they stood before this epic, and the exact text each addition inserts.
AMENDED = {
    (7, "Applies"): (
        "a parser or decoder of external input added or changed, a parser of bytes from a database server or a"
        " database file under src/Darkraise/Data/ included",
        [", and a parser of bytes from a peer or a file under src/Darkraise/Remote/"],
    ),
    (7, "Green"): (
        "for each such parser or decoder, the reviewer names the line where each declared size is checked against a"
        " caller-settable cap before the allocation it sizes (for a decoder: dimensions, pixel count, frame count,"
        " decompressed size, nesting depth; for a database parser: packet, row and field lengths, and nesting depth or"
        " chain length where the format nests or chains, such as array and composite values or page chains), the"
        " CancellationToken check in each row, block, object or message loop (a check once per bounded band of rows"
        " counts as the row loop's), for a database parser the line where the command timeout ends the read, and that"
        " malformed input fails only with a FileFormatException subclass (a decoder) or a DatabaseException subclass"
        " of the data module (a database parser); and the registered fuzz target that reaches it, which gate 4"
        " covered",
        [
            "; for a Remote parser: the identification line and the lines before it, packet, name-list and message"
            " lengths, channel, entry and request counts, key file size and line lengths, each against its"
            " RemoteLimits member",
            " and, for a Remote parser, in its packet, message, entry and line loops",
            ", for a Remote parser of peer bytes the line where the phase deadline or the keep-alive deadline ends the"
            " read",
            " or a RemoteException subclass (a Remote parser)",
        ],
    ),
    (7, "Why"): ("R2's three clauses and data R4's are not all machine-checked.", [" and remote R4's"]),
    (8, "Green"): (
        "each new public type is in a folder whose .editorconfig makes CS1591 an error, and each new module has a"
        " section in its folder's README.md whose sample equals the test body between // README:<name> and //"
        " README:end, checked by a test as CodecDocumentationTests does for src/Darkraise/Imaging/README.md; for"
        " src/Darkraise/Data/ the README is src/Darkraise/Data/README.md: the change that adds the module's first"
        " public type adds its first sample section and the test that holds it, and each later change that adds a"
        " public entry point an application calls first (a driver's source, a provider's Use<Provider> method, the"
        " context) adds or extends a section",
        [
            "; for src/Darkraise/Remote/ the README is src/Darkraise/Remote/README.md: each change that adds a public"
            " entry point an application calls first (a connection, a client, an endpoint, a forward, a store) adds or"
            " extends a section"
        ],
    ),
    (8, "Why"): ("R7 and data R7.", [" and remote R3"]),
}

WHY_ENDINGS = {
    2: "remote R1 puts the Remote module in core as well.",
    4: (
        "remote R4 gives every namespace that parses peer or file bytes a fuzz target (guard RG8); the epic that adds"
        " the parser registers it as a fuzz. asset, which this gate then reads."
    ),
    5: (
        "For the Remote module the run, which is the push run of a branch whose name starts with feat/remote (no other"
        " branch starts the servers), also holds guard rules RG1 to RG8 of src/Darkraise/Remote/INTERNALS.md (remote R1"
        " to R4) and, in its remote job, the Category=RemoteServer tests under the JIT and as the NativeAOT binary"
        " against the same servers with matching counts and the servers' offers equal to the committed record (remote"
        " R6 on linux-x64), and the client audit and the Terrapin scan (remote R5, remote R26), which run the module's own"
        " client and compare what it offers with tools/remote/modern.json."
    ),
}


def plain(text):
    return text.replace("`", "")


def read():
    with open(MANIFEST, encoding="utf-8") as handle:
        text = handle.read()
    return text, {number: (title, fields) for number, title, fields in parse(text)}


class GatesTests(unittest.TestCase):
    def test_gate_19_is_the_remote_review(self):
        text, gates = read()
        self.assertEqual(list(range(1, 21)), sorted(gates))
        self.assertEqual(TITLES, [gates[number][0] for number in sorted(gates)])
        self.assertLess(text.index("## 18. "), text.index("## 19. "))
        _, fields = gates[19]
        self.assertEqual(set(GATE_19), set(fields))
        for field, expected in GATE_19.items():
            with self.subTest(field=field):
                self.assertEqual(expected, plain(fields[field]))

    def test_no_gate_and_no_guide_asks_for_the_mark_of_an_experiment(self):
        """The Remote module is stable: a type that is added to it gets no mark."""
        root = os.path.dirname(os.path.dirname(os.path.dirname(MANIFEST)))
        guides = ["src/Darkraise/Remote/CLAUDE.md", "src/Darkraise/Remote/INTERNALS.md", "src/Darkraise.Win32UI/CLAUDE.md"]
        for path in ["docs/dforge/gates.md", *guides]:
            with self.subTest(path=path), open(os.path.join(root, path), encoding="utf-8") as handle:
                self.assertNotIn("DRREMOTE001", handle.read())

    def test_the_amended_gates_keep_their_text(self):
        _, gates = read()
        for (number, field), (before, additions) in AMENDED.items():
            with self.subTest(gate=number, field=field):
                current = plain(gates[number][1][field])
                for addition in additions:
                    self.assertEqual(1, current.count(addition), addition)
                    current = current.replace(addition, "", 1)
                self.assertEqual(before, current)
        for number, ending in WHY_ENDINGS.items():
            with self.subTest(gate=number, field="Why"):
                self.assertTrue(plain(gates[number][1]["Why"]).endswith(" " + ending))
        self.assertNotIn("stand-in", gates[5][1]["Why"])

    def test_the_preamble_names_every_review_gate(self):
        text, gates = read()
        head = " ".join(plain(text.split("\n## ", 1)[0]).split())
        self.assertIn("Evidence: review gates (7, 8, 9 and 19) are judged by the final reviewer", head)
        self.assertEqual([7, 8, 9, 19], [n for n in sorted(gates) if gates[n][1]["Evidence"] == "review"])

    def test_the_requirement_line_names_the_remote_prefix(self):
        text, _ = read()
        head = " ".join(plain(text.split("\n## ", 1)[0]).split())
        self.assertRegex(
            head,
            r"remote R<n> are the Remote programme spec's \(docs/dforge/specs/2026-12-07-remote-module-design\.md\)\.",
        )
        root = os.path.dirname(os.path.dirname(HERE))
        self.assertTrue(os.path.exists(os.path.join(root, "docs", "dforge", "specs", "2026-12-07-remote-module-design.md")))


if __name__ == "__main__":
    unittest.main()
