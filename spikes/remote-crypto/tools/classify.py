#!/usr/bin/env python3
"""Sorts the rows of a scan by the shape of the code around them, as an aid to the reading by hand.

  classify.py <listing> <scan.tsv> <compiler> <form> [--show CLASS[,CLASS...]] [--function REGEX] [--context N]
              [--second-pass] [--distinct]

For every jcc, div and indexed row that <scan.tsv> holds for <compiler> and <form>, finds the instruction in
<listing> by its line and names the shape it has:

  range      a jump to (or past) a call of a range-check or argument throw helper
  cookie     the stack-cookie comparison before a fail-fast call
  zeroing    the prologue loop that clears the frame, and its indexed stores
  probe      the prologue loop that touches each page of a large frame
  patchpoint a Tier0 on-stack-replacement counter and its helper call
  static     the check that a type's static constructor has run
  back       any other backward jump: a loop's back edge
  forward    any other forward jump
  element    an indexed load or store that is none of the above
  div        div or idiv

The shape is not the classification: `back`, `forward`, `element` and `div` rows are read in the listing, and the
shapes above them are checked against the source construct they come from. Without --show the output is one line
per function and tier with the count of each shape; --show prints the named shapes' rows with their context, and
with --distinct one line per function, shape and context, frame offsets left out, with the tiers and the lines it
stands for. --second-pass reads the rows of the callees pass (`r2r0:` lines) against the second listing.
"""
import argparse
import collections
import re
import sys

THROW = re.compile(
    r"RNGCHKFAIL|ThrowHelper|ThrowIndexOutOfRange|CORINFO_HELP_THROW|CORINFO_HELP_OVERFLOW|ThrowArgument"
    r"|ThrowObjectDisposed|RhpThrowEx|PlatformNotSupported|CreateCryptographicException"
)
FAIL_FAST = re.compile(r"CORINFO_HELP_FAIL_FAST|RhpFallbackFailFast")
PATCHPOINT = re.compile(r"CORINFO_HELP_PATCHPOINT")
STATIC = re.compile(r"GET_GCSTATIC_BASE|GET_NONGCSTATIC_BASE|__GetGCStaticBase|__GetNonGCStaticBase|ClassConstructorRunner")
JIT_LABEL = re.compile(r"^(G_M\d+_IG\d+):")
AOT_ADDRESS = re.compile(r"^\s+([0-9A-Fa-f]{4,16}):\s+(.*\S)\s*$")
OBJDUMP_COMMENT = re.compile(r"\s+#\s.*$")
OBJDUMP_SIZE = re.compile(r"\b([A-Z]*WORD|BYTE) PTR\b")
AOT_TARGET = re.compile(r"^\S+\s+([0-9A-Fa-f]+)\b")
JUMP = re.compile(r"^(?:j[a-z]+|loop[a-z]*)$")


def instruction_text(raw, compiler):
    if compiler == "aot":
        match = AOT_ADDRESS.match(raw)
        if not match:
            return None
        # objdump writes `QWORD PTR` and a `# <address> <symbol>` comment where dumpbin writes `qword ptr [symbol]`.
        text = OBJDUMP_SIZE.sub(lambda size: size.group(0).lower(), OBJDUMP_COMMENT.sub("", match.group(2)))
        return re.sub(r"\s+", " ", text)
    if raw.startswith((" ", "\t")) and raw.strip() and not raw.lstrip().startswith(";"):
        return re.sub(r"\s+", " ", raw.strip())
    return None


class Listing:
    def __init__(self, path, compiler):
        with open(path, encoding="utf-8", errors="replace") as handle:
            self.lines = handle.read().splitlines()
        self.compiler = compiler
        self.start = {}  # line -> first line of its function
        self.target = {}  # (function start, label or address) -> line
        start = 0
        for number, raw in enumerate(self.lines, 1):
            if compiler == "jit":
                if raw.startswith("; Assembly listing for method"):
                    start = number
                label = JIT_LABEL.match(raw)
                if label:
                    self.target[(start, label.group(1))] = number
            else:
                if raw and not raw.startswith((" ", "\t")) and raw.rstrip().endswith(":"):
                    start = number
                address = AOT_ADDRESS.match(raw)
                if address:
                    self.target[(start, address.group(1).upper().lstrip("0"))] = number
            self.start[number] = start

    def text(self, number):
        return instruction_text(self.lines[number - 1], self.compiler) if 0 < number <= len(self.lines) else None

    def step(self, number, direction):
        """The nearest instruction line after (or before) `number` in the same function."""
        start = self.start.get(number)
        number += direction
        while 0 < number <= len(self.lines) and self.start.get(number) == start:
            if self.text(number):
                return number
            number += direction
        return None

    def jump_target(self, number):
        text = self.text(number)
        operand = text.split()[-1]
        if self.compiler == "jit":
            relative = re.search(r"(-?\d+) instr$", text)
            if relative:
                at = number
                for _ in range(abs(int(relative.group(1)))):
                    at = self.step(at, -1 if int(relative.group(1)) < 0 else 1) or at
                return at
            return self.target.get((self.start[number], operand))
        # dumpbin: `jg 00000001400646D1`; objdump: `jg e3137 <symbol+0x217>`.
        address = AOT_TARGET.match(text)
        return self.target.get((self.start[number], address.group(1).upper().lstrip("0"))) if address else None

    def context(self, number, count):
        lines, at = [], number
        for _ in range(count):
            at = self.step(at, -1)
            if at is None:
                break
            lines.append(self.text(at))
        return list(reversed(lines))


def shape(listing, number, kind):
    text = listing.text(number) or ""
    if kind == "div":
        return "div"
    if kind == "indexed":
        if re.search(r"\[(?:rsp|rbp|rax)\+(?:rax|rbp|rsp)\b", text) and re.match(
            r"v?mov(?:aps|ups|dqa|dqu)\b.*, ?[xy]mm\d+$", text
        ):
            return "zeroing"
        return "element"

    following = listing.text(listing.step(number, 1) or 0) or ""
    target = listing.jump_target(number)
    landing, at = "", target
    if target and not listing.text(target):
        at = listing.step(target, 1)
    for _ in range(4):  # a throw block loads its argument before the call
        text_at = listing.text(at or 0)
        if not text_at:
            break
        landing += " ; " + text_at
        if text_at.startswith(("call", "j", "ret")):
            break
        at = listing.step(at, 1)
    backward = target is not None and target <= number

    if FAIL_FAST.search(following):
        return "cookie"
    ahead, at = following, listing.step(number, 1)
    for _ in range(3):  # the helper's arguments are loaded between the jump and the call
        at = listing.step(at or 0, 1) if at else None
        ahead += " ; " + (listing.text(at or 0) or "")
    if PATCHPOINT.search(landing) or PATCHPOINT.search(ahead):
        return "patchpoint"
    if THROW.search(landing) or (THROW.search(following) and not backward):
        return "range"
    if STATIC.search(landing) or STATIC.search(following):
        return "static"
    if backward:
        body = [listing.text(at) for at in range(target, number) if listing.text(at)]
        if body and all(re.match(r"(?:v?mov(?:aps|ups|dqa|dqu)\b.*\[(?:rsp|rbp|rax)\+|add r)", line) for line in body):
            return "zeroing"
        if body and all(re.match(r"(?:lea r|sub r|test |cmp |mov )", line) for line in body) and any(
            re.match(r"test (?:dword|byte) ptr \[r", line) for line in body
        ):
            return "probe"
        return "back"
    return "forward"


def main(argv):
    parser = argparse.ArgumentParser()
    parser.add_argument("listing")
    parser.add_argument("scan")
    parser.add_argument("compiler", choices=("jit", "aot"))
    parser.add_argument("form")
    parser.add_argument("--show", default="")
    parser.add_argument("--function")
    parser.add_argument("--context", type=int, default=3)
    parser.add_argument("--second-pass", action="store_true")
    parser.add_argument("--distinct", action="store_true")
    arguments = parser.parse_args(argv)

    listing = Listing(arguments.listing, arguments.compiler)
    show = set(filter(None, arguments.show.split(",")))
    only = re.compile(arguments.function) if arguments.function else None
    counts = collections.OrderedDict()
    distinct = collections.OrderedDict()
    with open(arguments.scan, encoding="utf-8") as handle:
        for line in handle:
            function, compiler, tier, _, form, kind, instruction = line.rstrip("\n").split("\t")
            if compiler != arguments.compiler or form != arguments.form or kind not in ("jcc", "div", "indexed"):
                continue
            if only and not only.search(function):
                continue
            if instruction.startswith("r2r0:") != arguments.second_pass:
                continue
            number = int(instruction.removeprefix("r2r0:").split(":", 1)[0])
            if listing.text(number) is None:
                continue
            name = shape(listing, number, kind)
            counts.setdefault((function, tier), collections.Counter())[name] += 1
            if name in show:
                before = " | ".join(listing.context(number, arguments.context))
                text = f"{before} || {listing.text(number)}"
                if arguments.distinct:
                    key = re.sub(r"\[(r[sb]p)[+-][0-9A-Fa-fx]+h?\]", r"[\1+N]", text)
                    key = re.sub(r"\b(G_M\d+_IG\d+|[0-9A-F]{9,16})\b", "L", key)
                    distinct.setdefault((function, name, key), []).append(f"{tier}@{number}")
                else:
                    print(f"{function}	{tier}	{name}	{number}	{text}")
    for (function, name, key), places in distinct.items():
        print(f"{function}	{name}	x{len(places)}	{key}	{' '.join(places)}")
    if not show:
        for (function, tier), counter in counts.items():
            print(f"{function}\t{tier}\t" + " ".join(f"{name}={count}" for name, count in sorted(counter.items())))
    return 0


if __name__ == "__main__":
    sys.stdout.reconfigure(encoding="utf-8", newline="\n")
    sys.exit(main(sys.argv[1:]))
