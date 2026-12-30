#!/usr/bin/env python3
"""The Public Suffix List as the cookies read it: public_suffixes.bin in src/Darkraise/Web/Networking.

The list (https://publicsuffix.org, MPL-2.0) is fetched, or read from a file. Both of its parts go in, ICANN's and the
private one, because a site is counted by both.

    python3 tools/webview/public_suffixes.py [--check] [--source FILE]

--check compares the committed file with the list; when that has a newer version it names both and ends with 1.

The file: the length of the list's version and the version; then the blocks of the rules' tree, the first for the last
labels of the names. An entry of a block is a byte (the length of the label, 0x40: a rule ends here, 0x80: more labels
follow), the label, and for 0x80 the place of the block of the labels before it, three bytes from the start of the file,
the low one first. A zero byte ends a block. The label of a wildcard is "*" and that of an exception begins with "!".
"""

import argparse
import re
import sys
import urllib.request
from pathlib import Path

URL = "https://publicsuffix.org/list/public_suffix_list.dat"
OUT = Path(__file__).resolve().parents[2] / "src/Darkraise/Web/Networking/public_suffixes.bin"
MAX_SOURCE = 4 << 20
IS_RULE, HAS_MORE = 0x40, 0x80


def ascii_label(label):
    return label if label.isascii() else "xn--" + label.encode("punycode").decode("ascii")


def tree_of(source):
    tree = {}
    for line in source.splitlines():
        rule = line.split()[0] if line.strip() else ""
        if not rule or rule.startswith("//"):
            continue
        exception = rule.startswith("!")
        labels = [ascii_label(label) for label in rule.lstrip("!").split(".")]
        if exception:
            labels[0] = "!" + labels[0]
        node = tree
        for i, label in enumerate(reversed(labels)):
            is_last = i == len(labels) - 1
            fits = re.fullmatch(r"[a-z0-9_-]{1,62}", label) or is_last and re.fullmatch(r"\*|![a-z0-9-]{1,62}", label)
            if not fits:
                raise SystemExit(f"{rule} does not fit the file's form")
            entry = node.setdefault(label, [False, {}])
            entry[0] |= is_last
            node = entry[1]
    return tree


def packed(source):
    version = re.search(r"^// VERSION: ([\x21-\x7e]{1,60})$", source, re.MULTILINE)
    if not version:
        raise SystemExit("the list has no version")
    out = bytearray([len(version[1])]) + version[1].encode("ascii")
    waiting = [(None, tree_of(source))]
    if len(waiting[0][1]) < 1000 or "===BEGIN PRIVATE DOMAINS===" not in source:
        raise SystemExit("the list is not whole")
    for mark, block in waiting:
        if mark is not None:
            out[mark : mark + 3] = len(out).to_bytes(3, "little")
        for label, (is_rule, more) in sorted(block.items()):
            out.append(len(label) | (IS_RULE if is_rule else 0) | (HAS_MORE if more else 0))
            out += label.encode("ascii")
            if more:
                waiting.append((len(out), more))
                out += bytes(3)
        out.append(0)
    return bytes(out)


def version_of(data):
    return data[1 : 1 + data[0]].decode("ascii")


def main():
    parser = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    parser.add_argument("--check", action="store_true")
    parser.add_argument("--source", type=Path)
    options = parser.parse_args()
    if options.source:
        source = options.source.read_bytes()
    else:
        with urllib.request.urlopen(URL, timeout=60) as answer:
            source = answer.read(MAX_SOURCE + 1)
    if len(source) > MAX_SOURCE:
        raise SystemExit("the list is larger than expected")
    data = packed(source.decode("utf-8"))
    if not options.check:
        OUT.write_bytes(data)
        print(f"{OUT.name}: {len(data)} bytes, list {version_of(data)}")
        return 0
    committed = OUT.read_bytes()
    if committed == data:
        print(f"{OUT.name} is the list of {version_of(data)}")
        return 0
    print(f"{OUT.name} is not the list: it has {version_of(committed)}, the list is {version_of(data)}", file=sys.stderr)
    return 1


if __name__ == "__main__":
    sys.exit(main())
