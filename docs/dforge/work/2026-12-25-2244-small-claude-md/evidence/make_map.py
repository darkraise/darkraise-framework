"""Wrote the first line-map.tsv: line, phase and planned file of every non-empty line, by ranges. Verdicts came later."""
import os
import subprocess

HERE = os.path.dirname(os.path.abspath(__file__))
CORE, UI, WPF, TESTS = "src/Darkraise/CLAUDE.md", "src/Darkraise.Win32UI/CLAUDE.md", "src/Darkraise.WpfEx/CLAUDE.md", "tests/CLAUDE.md"
MODULE = "src/Darkraise/{}/CLAUDE.md".format
GUIDE = "docs/guides/{}.md".format
RANGES = [
    (1, 3, 6, "CLAUDE.md"),
    (5, 53, 4, GUIDE("commands")),
    (55, 57, 4, GUIDE("ci")),
    (59, 59, 6, "CLAUDE.md"),
    (61, 63, 4, GUIDE("ci")),
    (65, 100, 6, "CLAUDE.md"),
    (101, 101, 4, GUIDE("ci")),
    (102, 113, 6, "CLAUDE.md"),
    (114, 117, 5, TESTS),
    (118, 118, 6, "CLAUDE.md"),
    (119, 121, 5, TESTS),
    (122, 122, 6, "CLAUDE.md"),
    (123, 124, 5, TESTS),
    (125, 126, 2, MODULE("Remote")),
    (127, 127, 5, TESTS),
    (129, 141, 2, UI),
    (143, 145, 6, "CLAUDE.md"),
    (146, 146, 2, MODULE("Imaging")),
    (147, 151, 6, "CLAUDE.md"),
    (153, 189, 2, CORE),
    (191, 196, 1, WPF),
    (198, 202, 2, CORE),
    (204, 206, 6, "CLAUDE.md"),
    (208, 218, 2, CORE),
    (219, 219, 2, MODULE("Text")),
    (220, 223, 2, CORE),
    (224, 224, 3, MODULE("Git")),
    (225, 225, 2, CORE),
    (226, 226, 3, MODULE("Jobs")),
    (227, 233, 2, CORE),
    (234, 234, 2, MODULE("Imaging")),
    (235, 239, 2, CORE),
    (240, 240, 2, MODULE("Data")),
    (241, 241, 2, MODULE("Remote")),
    (242, 242, 2, CORE),
    (244, 281, 2, UI),
    (283, 291, 2, "src/Darkraise.Testing/CLAUDE.md"),
    (293, 299, 5, GUIDE("projects")),
    (300, 310, 1, WPF),
    (311, 335, 5, GUIDE("projects")),
    (337, 349, 3, GUIDE("samples")),
    (351, 384, 1, WPF),
    (386, 454, 3, GUIDE("samples")),
    (456, 551, 3, MODULE("Jobs")),
    (553, 592, 3, GUIDE("samples")),
    (594, 716, 3, MODULE("Git")),
    (718, 724, 3, GUIDE("samples")),
    (726, 802, 1, WPF),
    (804, 807, 2, CORE),
    (809, 809, 1, WPF),
    (811, 811, 2, UI),
]

old = subprocess.run(["git", "show", "e3ad7d54d:CLAUDE.md"], cwd=HERE, capture_output=True, check=True).stdout.decode().split("\n")
with open(os.path.join(HERE, "line-map.tsv"), "x", encoding="utf-8", newline="\n") as out:
    for first, last, phase, file in RANGES:
        for number in range(first, last + 1):
            if old[number - 1].strip():
                out.write(f"{number}\t{phase}\t\t{file}\t\n")
