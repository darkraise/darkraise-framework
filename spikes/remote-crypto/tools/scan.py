#!/usr/bin/env python3
"""Lists what the emitted-code reading has to classify.

  scan.py <listing> <os> <compiler> <form> [--entries F] [--units F] [--only REGEX] [--second-pass]

reads a JIT listing (DOTNET_JitDisasm output) or a NativeAOT one (dumpbin or objdump output, already reduced by
--closure) and writes tab-separated rows

  function  compiler  tier  os  form  kind  instruction

with kind one of
  listed   one row per function listing, always; the instruction column holds the listing's own name
  inlined  a unit of units.txt with no code of its own in the listing
  jcc      a conditional jump
  div      div or idiv
  indexed  a memory operand with an index register (lea and nop excepted: they read nothing)
  call     a call, or a jump to another function; the instruction column holds the callee

The instruction column of jcc, div and indexed rows is `<line in the listing>: <instruction>`, and under
--second-pass `r2r0:<line>: <instruction>`, the line being one of the second listing.
<compiler> is jit or aot. --only keeps the functions, entries and units whose Type:Method name the expression
finds (a form of the wide product changes Field51 and the 51 ladder and nothing else). --second-pass marks the listing of the callees pass (DOTNET_ReadyToRun=0), which holds
no entry and no unit: the checks below and the inlined rows are skipped.

Exit 1 with `scan: no listing for <entry>` when an entry of entries.txt has no listing, and with
`scan: no optimised listing for <entry>` when a jit listing holds an entry at an unoptimised tier only.

  scan.py --closure <whole disassembly> [--entries F] [--units F] [--callees F]

writes the functions the reading covers: those of the entries and units, every function of the spike assembly
they reach by a call or a jump, and the functions callees.txt names (Type:Method, where a character a symbol
cannot hold reads as an underscore). No other runtime function is followed.
"""
import argparse
import os
import re
import sys

SPIKE_PREFIX = "remote_crypto_spike_"

JIT_HEADER = re.compile(r"^; Assembly listing for method (.+) \(([^()]+)\)\s*$")
JIT_INSTRUCTION = re.compile(r"^\s+([a-z][a-z0-9.]*)\b\s*(.*?)\s*$")
DUMPBIN_LABEL = re.compile(r"^(\S.*):\s*$")
DUMPBIN_INSTRUCTION = re.compile(r"^\s+[0-9A-F]{8,16}:\s+([a-z][a-z0-9]*)\b\s*(.*?)\s*$")
OBJDUMP_LABEL = re.compile(r"^[0-9a-f]+ <(.+)>:\s*$")
OBJDUMP_INSTRUCTION = re.compile(r"^\s*[0-9a-f]+:\s+((?:(?:data16|cs|ds|es|fs|gs|ss|lock|rep|repz|repnz|notrack|bnd)\s+)*)([a-z][a-z0-9]*)\b\s*(.*?)\s*$")

REGISTER = re.compile(
    r"^(?:r(?:[abcd]x|[sd]i|[sb]p|ip|8|9|1[0-5])[dwb]?|e(?:[abcd]x|[sd]i|[sb]p|ip)|[abcd][xlh]|[sd]il?|[sb]pl?"
    r"|[xyz]mm\d+)$"
)
CONDITIONAL_JUMP = re.compile(r"^(?:j(?!mp$)[a-z]+|loop[a-z]*)$")
UNOPTIMISED = ("Tier0", "Instrumented Tier0")


class Function:
    def __init__(self, name, label, tier, line):
        self.name = name  # Type:Method, or the whole symbol when the type is not one the reading names
        self.label = label  # the listing's own name for it
        self.tier = tier
        self.line = line
        self.rows = []  # (kind, instruction)
        self.calls = []  # callee labels, for the closure
        self.text = []  # the listing's lines, for the closure


def read_names(path):
    with open(path, encoding="utf-8") as handle:
        return [line.strip() for line in handle if line.strip()]


def split_name(name):
    kind, _, method = name.partition(":")
    return kind, method


def is_optimised(tier):
    return tier not in UNOPTIMISED and "MinOpts" not in tier


def jit_name(signature):
    """`Ns.Type:Method(args):ret` -> `Type:Method`."""
    owner, _, rest = signature.partition(":")
    owner = owner.split("[", 1)[0].rsplit(".", 1)[-1]
    method = rest.split("(", 1)[0]
    return f"{owner}:{method}"


def aot_name(symbol, types):
    """`..._Type__Method[_<digits>]` -> (`Type:Method[_<digits>]`, `Type:Method`); the symbol itself otherwise."""
    for kind in types:
        marker = f"_{kind}__"
        at = symbol.find(marker)
        if at < 0 and symbol.startswith(f"{kind}__"):
            at, marker = 0, f"{kind}__"
        if at >= 0:
            method = symbol[at + len(marker) :]
            return f"{kind}:{method}", f"{kind}:{re.sub(r'_[0-9]+$', '', method)}"
    return symbol, symbol


def mangle(name):
    """A Type:Method name as a symbol spells it: `Math:<BigMul>g__Fallback|48_0` -> `Math:_BigMul_g__Fallback_48_0`."""
    kind, method = split_name(name)
    return f"{kind}:{re.sub(r'[^A-Za-z0-9_]', '_', method)}"


def memory_operands(operands):
    return re.findall(r"\[([^\]]*)\]", operands)


def has_index(operands):
    for inside in memory_operands(operands):
        registers = [token for token in re.split(r"[+\-*\s]+", inside) if REGISTER.match(token)]
        if len(registers) >= 2 or (registers and "*" in inside):
            return True
    return False


def classify(function, line, mnemonic, operands, callee):
    """Adds the rows one instruction gives. `callee` is the function a call or an outward jump names, or None."""
    text = f"{mnemonic} {operands}".strip()
    if callee is not None:
        function.rows.append(("call", callee))
        function.calls.append(callee)
        return
    if CONDITIONAL_JUMP.match(mnemonic):
        function.rows.append(("jcc", f"{line}: {text}"))
    elif mnemonic in ("div", "idiv"):
        function.rows.append(("div", f"{line}: {text}"))
    elif mnemonic not in ("lea", "nop", "align") and has_index(operands):
        function.rows.append(("indexed", f"{line}: {text}"))


def parse_jit(lines):
    functions, current = [], None
    for number, raw in enumerate(lines, 1):
        header = JIT_HEADER.match(raw)
        if header:
            current = Function(jit_name(header.group(1)), header.group(1), header.group(2), number)
            functions.append(current)
            continue
        if current is None or raw.startswith(";"):
            continue
        if re.match(r"^\s*\d+: JIT compiled ", raw):
            current = None
            continue
        match = JIT_INSTRUCTION.match(raw)
        if not match or raw.rstrip().endswith(":"):
            continue
        mnemonic, operands = match.group(1), re.sub(r"\s+", " ", match.group(2))
        callee = None
        if mnemonic in ("call", "tail.jmp") or (mnemonic == "jmp" and operands.startswith("[")):
            callee = operands[1:-1] if operands.startswith("[") and operands.endswith("]") else operands
        classify(current, number, mnemonic, operands, callee)
    return functions


def parse_aot(lines, types):
    functions, current = [], None
    labels = set()
    for raw in lines:
        match = OBJDUMP_LABEL.match(raw) or (DUMPBIN_LABEL.match(raw) if not raw.startswith((" ", "\t")) else None)
        if match:
            labels.add(match.group(1))

    for number, raw in enumerate(lines, 1):
        label = OBJDUMP_LABEL.match(raw)
        if not label and not raw.startswith((" ", "\t")):
            label = DUMPBIN_LABEL.match(raw)
            if label and label.group(1) not in labels:
                label = None
        if label:
            symbol = label.group(1)
            current = Function(aot_name(symbol, types)[0], symbol, "-", number)
            functions.append(current)
            current.text.append(raw)
            continue
        if current is None:
            continue
        current.text.append(raw)

        match = OBJDUMP_INSTRUCTION.match(raw)
        if match:
            mnemonic, operands = match.group(2), re.sub(r"\s+", " ", match.group(3))
            target = re.search(r"<([^>]+)>\s*$", operands)
            symbol = re.sub(r"[+-]0x[0-9a-f]+$", "", target.group(1)) if target else None
        else:
            match = DUMPBIN_INSTRUCTION.match(raw)
            if not match:
                continue
            mnemonic, operands = match.group(1), re.sub(r"\s+", " ", match.group(2))
            symbol = operands if operands in labels else None

        callee = None
        if mnemonic == "call":
            callee = symbol or operands
        elif mnemonic == "jmp" and symbol and symbol != current.label:
            callee = symbol
        elif symbol == current.label:
            symbol = None
        classify(current, number, mnemonic, operands, callee)
    return functions


def unit_of(function, compiler, types):
    return aot_name(function.label, types)[1] if compiler == "aot" else function.name


def scan(arguments, out, err):
    entries = read_names(arguments.entries)
    units = read_names(arguments.units)
    types = sorted({split_name(name)[0] for name in entries + units}, key=len, reverse=True)
    with open(arguments.listing, encoding="utf-8", errors="replace") as handle:
        lines = handle.read().splitlines()

    compiler = arguments.compiler
    functions = parse_jit(lines) if compiler == "jit" else parse_aot(lines, types)
    if arguments.second_pass:
        for function in functions:
            function.rows = [(kind, text if kind == "call" else f"r2r0:{text}") for kind, text in function.rows]
    if arguments.only:
        only = re.compile(arguments.only)
        entries = [name for name in entries if only.search(name)]
        units = [name for name in units if only.search(name)]
        functions = [function for function in functions if only.search(unit_of(function, compiler, types))]
    own = {}
    for function in functions:
        own.setdefault(unit_of(function, compiler, types), []).append(function)

    inlined = []
    if not arguments.second_pass:
        for entry in entries:
            listings = own.get(entry, [])
            if not listings:
                print(f"scan: no listing for {entry}", file=err)
                return 1
            if compiler == "jit" and not any(is_optimised(function.tier) for function in listings):
                print(f"scan: no optimised listing for {entry}", file=err)
                return 1
        inlined = [unit for unit in units if unit not in own]

    def row(function, tier, kind, instruction):
        print("\t".join((function, compiler, tier, arguments.os, arguments.form, kind, instruction)), file=out)

    for function in functions:
        row(function.name, function.tier, "listed", function.label)
        for kind, instruction in function.rows:
            row(function.name, function.tier, kind, instruction)
    for unit in inlined:
        row(unit, "-", "inlined", "no code of its own in this listing")
    return 0


def closure(arguments, out, err):
    entries = read_names(arguments.entries)
    units = read_names(arguments.units)
    callees = read_names(arguments.callees) if os.path.exists(arguments.callees) else []
    types = sorted({split_name(name)[0] for name in entries + units}, key=len, reverse=True)
    callee_types = sorted({split_name(name)[0] for name in callees}, key=len, reverse=True)
    with open(arguments.closure, encoding="utf-8", errors="replace") as handle:
        lines = handle.read().splitlines()

    functions = parse_aot(lines, types)
    by_label = {}
    for function in functions:
        by_label.setdefault(function.label, function)

    wanted = set(entries + units)
    kept = {function.label for function in functions if aot_name(function.label, types)[1] in wanted}
    for entry in entries:
        if not any(aot_name(label, types)[1] == entry for label in kept):
            print(f"scan: no listing for {entry}", file=err)
            return 1

    pending = list(kept)
    while pending:
        for callee in by_label[pending.pop()].calls:
            if callee.startswith(SPIKE_PREFIX) and callee in by_label and callee not in kept:
                kept.add(callee)
                pending.append(callee)

    named = {mangle(name) for name in callees}
    kept |= {function.label for function in functions if named & set(map(mangle, aot_name(function.label, callee_types)))}

    for function in functions:
        if function.label in kept and by_label[function.label] is function:
            for line in function.text:
                print(line, file=out)
    return 0


def main(argv, out=sys.stdout, err=sys.stderr):
    root = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..")
    parser = argparse.ArgumentParser(description="Lists what the emitted-code reading has to classify.")
    parser.add_argument("listing", nargs="?")
    parser.add_argument("os", nargs="?")
    parser.add_argument("compiler", nargs="?", choices=("jit", "aot"))
    parser.add_argument("form", nargs="?")
    parser.add_argument("--entries", default=os.path.join(root, "entries.txt"))
    parser.add_argument("--units", default=os.path.join(root, "units.txt"))
    parser.add_argument("--callees", default=os.path.join(root, "callees.txt"))
    parser.add_argument("--only", metavar="REGEX")
    parser.add_argument("--second-pass", action="store_true")
    parser.add_argument("--closure", metavar="DISASSEMBLY")
    arguments = parser.parse_args(argv)

    if arguments.closure:
        return closure(arguments, out, err)
    if arguments.form is None:
        parser.print_usage(err)
        return 2
    return scan(arguments, out, err)


if __name__ == "__main__":
    sys.stdout.reconfigure(encoding="utf-8", newline="\n")
    sys.exit(main(sys.argv[1:]))
