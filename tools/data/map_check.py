#!/usr/bin/env python3
"""Proves the one-provider data build: the data test app published with -p:DataDrivers=none holds no type of
Darkraise.Data.Drivers.Postgres or Darkraise.Data.Providers.Postgres.

ILC writes every compiled symbol's mangled name into the map file (IlcGenerateMapFile), with the namespace's dots
turned into underscores. One matcher per namespace reads both maps: each must find its control (PostgresSource for
the driver, PostgresProvider for the provider) in the default build's map, else a renamed mangling would let the check
pass vacuously, and nothing in the none build's map; the default binary must be the larger.

    python3 tools/data/map_check.py --default <map> --none <map> --default-binary <file> --none-binary <file>

Exit: 0 the driver and the provider are gone from the none build; 1 they are not, or the check would be vacuous;
2 bad usage.
"""

import argparse
import os
import re
import sys

# (namespace prefix, what its symbols are called in the summary, the control symbol the default map must hold)
MATCHERS = (
    ("Darkraise_Data_Drivers_Postgres", "driver", "PostgresSource"),
    ("Darkraise_Data_Providers_Postgres", "provider", "PostgresProvider"),
)
SHOWN = 5


def symbols(text, prefix):
    return sorted(set(re.findall(prefix + r"_\w+", text)))


def read(path):
    with open(path, encoding="utf-8", errors="replace") as handle:
        return handle.read()


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    for name in ("--default", "--none", "--default-binary", "--none-binary"):
        parser.add_argument(name, required=True)
    args = parser.parse_args(argv)
    for path in (args.default, args.none, args.default_binary, args.none_binary):
        if not os.path.isfile(path):
            parser.error(f"no such file: {path}")

    default_text, none_text = read(args.default), read(args.none)
    default_size, none_size = os.path.getsize(args.default_binary), os.path.getsize(args.none_binary)
    problems = []
    counts = {}
    for prefix, kind, control in MATCHERS:
        default, none = symbols(default_text, prefix), symbols(none_text, prefix)
        counts[kind] = (len(default), len(none))
        if not any(control in symbol for symbol in default + none):
            problems.append(f"matcher found {control} in neither map")
        elif not any(control in symbol for symbol in default):
            problems.append(f"matcher found {control} only in the none map")
        if none:
            noun = "symbol" if len(none) == 1 else "symbols"
            problems.append(f"the none build holds {len(none)} {prefix} {noun}: " + ", ".join(none[:SHOWN]))
    if default_size <= none_size:
        problems.append(
            f"the default binary ({default_size} bytes) is not larger than the none binary ({none_size} bytes)"
        )

    for side, index, size in (("default", 0, default_size), ("none", 1, none_size)):
        found = ", ".join(f"{counts[kind][index]} {kind} symbols" for _, kind, _ in MATCHERS)
        print(f"{side}: {found}, {size} bytes")
    for problem in problems:
        print(f"::error::driver selection: {problem}")
    if problems:
        return 1
    print("driver selection: postgres removed")
    return 0


if __name__ == "__main__":
    sys.exit(main())
