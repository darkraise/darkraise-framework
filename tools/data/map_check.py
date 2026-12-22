#!/usr/bin/env python3
"""Proves one data driver of three: the data test app published with -p:DataDrivers=postgres holds no type of
the MySQL and SQL Server drivers and providers (Darkraise.Data.Drivers.<name>, Darkraise.Data.Providers.<name>); with
-p:DataDrivers=mysql none of PostgreSQL's and SQL Server's; and with -p:DataDrivers=sqlserver none of PostgreSQL's and
MySQL's.

ILC writes every compiled symbol's mangled name into the map file (IlcGenerateMapFile), with the namespace's dots
turned into underscores. One matcher per namespace reads every map: the default build's map must hold each matcher's
control (PostgresSource, PostgresProvider, MySqlSource, MySqlProvider, SqlServerSource, SqlServerProvider), else a renamed
mangling would let the check pass vacuously and a default build missing one provider would pass; each single-provider
build's map must hold its own driver's control, else an empty or stale map would pass, and nothing of the namespaces it
leaves out; the default binary must be larger than each.

    python3 tools/data/map_check.py --default <map> --default-binary <file> --postgres <map> --postgres-binary <file>
        --mysql <map> --mysql-binary <file> --sqlserver <map> --sqlserver-binary <file>

Exit: 0 each build holds only its own provider; 1 one does not, or the check would be vacuous; 2 bad usage.
"""

import argparse
import os
import re
import sys

# (namespace prefix, what its symbols are called in the summary, the control symbol the default map must hold)
MATCHERS = (
    ("Darkraise_Data_Drivers_Postgres", "PostgreSQL driver", "PostgresSource"),
    ("Darkraise_Data_Providers_Postgres", "PostgreSQL provider", "PostgresProvider"),
    ("Darkraise_Data_Drivers_MySql", "MySQL driver", "MySqlSource"),
    ("Darkraise_Data_Providers_MySql", "MySQL provider", "MySqlProvider"),
    ("Darkraise_Data_Drivers_SqlServer", "SQL Server driver", "SqlServerSource"),
    ("Darkraise_Data_Providers_SqlServer", "SQL Server provider", "SqlServerProvider"),
)

# Each single-provider build, its own driver's (namespace prefix, control symbol), and the namespaces it must not hold.
BUILDS = (
    (
        "postgres",
        ("Darkraise_Data_Drivers_Postgres", "PostgresSource"),
        (
            "Darkraise_Data_Drivers_MySql",
            "Darkraise_Data_Providers_MySql",
            "Darkraise_Data_Drivers_SqlServer",
            "Darkraise_Data_Providers_SqlServer",
        ),
    ),
    (
        "mysql",
        ("Darkraise_Data_Drivers_MySql", "MySqlSource"),
        (
            "Darkraise_Data_Drivers_Postgres",
            "Darkraise_Data_Providers_Postgres",
            "Darkraise_Data_Drivers_SqlServer",
            "Darkraise_Data_Providers_SqlServer",
        ),
    ),
    (
        "sqlserver",
        ("Darkraise_Data_Drivers_SqlServer", "SqlServerSource"),
        (
            "Darkraise_Data_Drivers_Postgres",
            "Darkraise_Data_Providers_Postgres",
            "Darkraise_Data_Drivers_MySql",
            "Darkraise_Data_Providers_MySql",
        ),
    ),
)
SHOWN = 5


def symbols(text, prefix):
    return sorted(set(re.findall(prefix + r"_\w+", text)))


def read(path):
    with open(path, encoding="utf-8", errors="replace") as handle:
        return handle.read()


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    names = ("default",) + tuple(name for name, _, _ in BUILDS)
    for name in names:
        parser.add_argument(f"--{name}", required=True)
        parser.add_argument(f"--{name}-binary", required=True)
    args = parser.parse_args(argv)
    maps, sizes = {}, {}
    for name in names:
        map_path, binary = getattr(args, name), getattr(args, f"{name}_binary")
        for path in (map_path, binary):
            if not os.path.isfile(path):
                parser.error(f"no such file: {path}")
        maps[name], sizes[name] = read(map_path), os.path.getsize(binary)

    problems = []
    for prefix, _, control in MATCHERS:
        if not any(control in symbol for symbol in symbols(maps["default"], prefix)):
            problems.append(f"the default map holds no {control}")
    for name, (own, control), excluded in BUILDS:
        if not any(control in symbol for symbol in symbols(maps[name], own)):
            problems.append(f"the {name} map holds no {control}")
        for prefix in excluded:
            found = symbols(maps[name], prefix)
            if found:
                noun = "symbol" if len(found) == 1 else "symbols"
                problems.append(f"the {name} build holds {len(found)} {prefix} {noun}: " + ", ".join(found[:SHOWN]))
        if sizes["default"] <= sizes[name]:
            problems.append(
                f"the default binary ({sizes['default']} bytes) is not larger than the {name} binary"
                f" ({sizes[name]} bytes)"
            )

    for name in names:
        found = ", ".join(f"{len(symbols(maps[name], prefix))} {kind} symbols" for prefix, kind, _ in MATCHERS)
        print(f"{name}: {found}, {sizes[name]} bytes")
    for problem in problems:
        print(f"::error::driver selection: {problem}")
    if problems:
        return 1
    print("driver selection: each build holds only its own driver")
    return 0


if __name__ == "__main__":
    sys.exit(main())
