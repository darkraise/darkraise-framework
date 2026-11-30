#!/usr/bin/env python3
"""Proves the one-provider data build: the data test app published with -p:DataDrivers=none holds no type of
Darkraise.Data.Drivers.Postgres.

ILC writes every compiled symbol's mangled name into the map file (IlcGenerateMapFile), with the namespace's dots
turned into underscores. One matcher reads both maps: it must find PostgresSource in the default build's map (else a
renamed mangling would let the check pass vacuously), nothing in the none build's map, and the default binary must
be the larger.

    python3 tools/data/map_check.py --default <map> --none <map> --default-binary <file> --none-binary <file>

Exit: 0 the driver is gone from the none build; 1 it is not, or the check would be vacuous; 2 bad usage.
"""

import argparse
import os
import re
import sys

DRIVER = re.compile(r"Darkraise_Data_Drivers_Postgres_\w+")
CONTROL = "PostgresSource"
SHOWN = 5


def symbols(path):
    with open(path, encoding="utf-8", errors="replace") as handle:
        return sorted(set(DRIVER.findall(handle.read())))


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    for name in ("--default", "--none", "--default-binary", "--none-binary"):
        parser.add_argument(name, required=True)
    args = parser.parse_args(argv)
    for path in (args.default, args.none, args.default_binary, args.none_binary):
        if not os.path.isfile(path):
            parser.error(f"no such file: {path}")

    default, none = symbols(args.default), symbols(args.none)
    default_size, none_size = os.path.getsize(args.default_binary), os.path.getsize(args.none_binary)
    problems = []
    if not any(CONTROL in symbol for symbol in default + none):
        problems.append(f"matcher found {CONTROL} in neither map")
    elif not any(CONTROL in symbol for symbol in default):
        problems.append(f"matcher found {CONTROL} only in the none map")
    if none:
        noun = "symbol" if len(none) == 1 else "symbols"
        problems.append(
            f"the none build holds {len(none)} Darkraise_Data_Drivers_Postgres {noun}: " + ", ".join(none[:SHOWN])
        )
    if default_size <= none_size:
        problems.append(
            f"the default binary ({default_size} bytes) is not larger than the none binary ({none_size} bytes)"
        )

    print(f"default: {len(default)} driver symbols, {default_size} bytes; none: {len(none)} driver symbols, {none_size} bytes")
    for problem in problems:
        print(f"::error::driver selection: {problem}")
    if problems:
        return 1
    print("driver selection: postgres removed")
    return 0


if __name__ == "__main__":
    sys.exit(main())
