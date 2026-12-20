#!/usr/bin/env python3
"""The SQLite engine's fixtures under tests/assets/verification/sqlite, written through Python's sqlite3 module.

  tools/data/sqlite/fixtures.py            write every fixture and fixtures.json
  tools/data/sqlite/fixtures.py --check    regenerate into a temporary folder and exit 1 when a fixture's decoded rows
                                           or structure differ from fixtures.json, or the committed file's do

--out DIR names another folder than the committed one. Writing the committed folder also writes the seeds of the
data-sqlite-file fuzz target (fuzz/data-sqlite-file/seeds): selector byte 0, then a fixture under 300 KB. fixtures.json holds the SQLite version that wrote the files,
what each covers, its structure (page size, page count, freelist count, encoding, reserved bytes, schema format,
auto-vacuum, schema rows, whether a journal or WAL is beside it) and its rows, all read back by Python, never by the
engine. A file with no schema yet has its text encoding unset (0), which SQLite reads as UTF-8. Bytes are not compared: they follow the SQLite build.

A rowid table's rows start with the rowid; rowidAlias names the column, counted from 0 after the rowid, that is an
alias of the rowid (INTEGER PRIMARY KEY), whose record holds NULL where the row shows the rowid. A WITHOUT ROWID
table's rows are its records. A value in fixtures.json is null, {"int": n}, {"real": "<IEEE 754 bits, 16 hex digits>"}, {"text": s} or
{"blob": "<hex>"}; a text or blob longer than 64 bytes is {"text_sha256" or "blob_sha256": digest, "length": n},
the digest and length taken over its UTF-8 bytes or raw bytes.
"""

import argparse
import hashlib
import json
import os
import random
import shutil
import sqlite3
import struct
import sys
import tempfile

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__)))))
FIXTURES = os.path.join(ROOT, "tests", "assets", "verification", "sqlite")
SEEDS = os.path.join(ROOT, "tests", "assets", "verification", "fuzz", "data-sqlite-file", "seeds")
SEED_MAX_BYTES = 300_000
INLINE = 64

# ---------------------------------------------------------------- building


def connect(path, page_size=4096, encoding=None, auto_vacuum=None):
    connection = sqlite3.connect(path, isolation_level=None)
    connection.execute("PRAGMA page_size=%d" % page_size)
    if encoding:
        connection.execute("PRAGMA encoding='%s'" % encoding)
    if auto_vacuum:
        connection.execute("PRAGMA auto_vacuum=%s" % auto_vacuum)
    connection.execute("PRAGMA journal_mode=DELETE")
    connection.execute("PRAGMA secure_delete=OFF")
    return connection


def mixed_value(rng, i):
    """One value of every storage class and integer width in turn, so each serial type appears."""
    kind = i % 12
    if kind == 0:
        return None
    if kind == 1:
        return 0
    if kind == 2:
        return 1
    if kind == 3:
        return rng.randint(-128, 127)
    if kind == 4:
        return rng.randint(-32768, 32767)
    if kind == 5:
        return rng.randint(-(1 << 23), (1 << 23) - 1)
    if kind == 6:
        return rng.randint(-(1 << 31), (1 << 31) - 1)
    if kind == 7:
        return rng.randint(-(1 << 47), (1 << 47) - 1)
    if kind == 8:
        return rng.randint(-(1 << 63), (1 << 63) - 1)
    if kind == 9:
        return rng.uniform(-1e9, 1e9)
    if kind == 10:
        return "text %d " % i + "x" * rng.randint(0, 40)
    return bytes(rng.randrange(256) for _ in range(rng.randint(0, 40)))


def build_pages(path, page_size):
    """Rows of every serial type, enough of them for interior table pages, an index and a second table."""
    rng = random.Random(page_size)
    connection = connect(path, page_size)
    connection.execute("CREATE TABLE t(id INTEGER PRIMARY KEY, a, b TEXT, c)")
    connection.execute("CREATE INDEX t_b ON t(b)")
    connection.execute("CREATE TABLE empty(x)")
    # At 65,536 bytes a page holds over a thousand short rows: wider keys give the table and index interior pages.
    pad = "p" * 250 if page_size == 65536 else ""
    rows = 400
    with connection:
        connection.execute("BEGIN")
        for i in range(1, rows + 1):
            connection.execute(
                "INSERT INTO t VALUES (?, ?, ?, ?)", (i * 3, mixed_value(rng, i), "b%05d" % rng.randrange(100000) + pad, mixed_value(rng, i + 5))
            )
        connection.execute("INSERT INTO t VALUES (?, 'largest', 'z', NULL)", ((1 << 63) - 1,))
        connection.execute("INSERT INTO t VALUES (?, 'smallest', 'a', NULL)", (-(1 << 63),))
    connection.close()


def build_overflow(path):
    """Values that spill onto overflow chains in the table and in an index, beside rows that do not."""
    rng = random.Random(7)
    connection = connect(path, 1024)
    connection.execute("CREATE TABLE t(id INTEGER PRIMARY KEY, body, tag TEXT)")
    connection.execute("CREATE INDEX t_tag ON t(tag)")
    with connection:
        connection.execute("BEGIN")
        for i, size in enumerate([10, 900, 1000, 1100, 3000, 20000, 100000, 5, 70000, 2]):
            body = bytes(rng.randrange(256) for _ in range(size)) if i % 2 else "".join(rng.choice("abcdefgh") for _ in range(size))
            tag = "tag-%d-" % i + "q" * (size // 40)
            connection.execute("INSERT INTO t VALUES (?, ?, ?)", (i + 1, body, tag))
    connection.close()


def build_freelist(path):
    """A freelist long enough for several trunk pages: 512-byte pages hold 126 leaves per trunk."""
    connection = connect(path, 512)
    connection.execute("CREATE TABLE keep(x)")
    connection.execute("CREATE TABLE gone(x)")
    with connection:
        connection.execute("BEGIN")
        connection.execute("INSERT INTO keep VALUES ('kept')")
        for i in range(300):
            connection.execute("INSERT INTO gone VALUES (?)", ("y" * 300 + str(i),))
    connection.execute("DROP TABLE gone")
    connection.close()


INDEXES = [
    ("i_binary", "CREATE INDEX i_binary ON words(w)", "w, rowid", [("BINARY", False)]),
    ("i_nocase", "CREATE INDEX i_nocase ON words(w COLLATE NOCASE)", "w COLLATE NOCASE, rowid", [("NOCASE", False)]),
    ("i_desc", "CREATE INDEX i_desc ON words(n DESC)", "n DESC, rowid", [("BINARY", True)]),
    ("i_rtrim", "CREATE INDEX i_rtrim ON words(w COLLATE RTRIM)", "w COLLATE RTRIM, rowid", [("RTRIM", False)]),
    (
        "i_pair",
        "CREATE INDEX i_pair ON words(n, w COLLATE NOCASE DESC)",
        "n, w COLLATE NOCASE DESC, rowid",
        [("BINARY", False), ("NOCASE", True)],
    ),
]


def build_indexes(path):
    """Indexes in each collation and direction over words that differ only in case or trailing spaces, and mixed types."""
    rng = random.Random(11)
    connection = connect(path, 1024)
    connection.execute("CREATE TABLE words(w, n)")
    for _, sql, _, _ in INDEXES:
        connection.execute(sql)
    stems = ["apple", "Apple", "APPLE", "apple ", "apple  ", "banana", "Banana", "b", "B", "", "zeta", "Zeta ", "éclair", "Éclair"]
    with connection:
        connection.execute("BEGIN")
        for i in range(300):
            choice = i % 9
            if choice < 6:
                w = rng.choice(stems) + ("" if rng.random() < 0.5 else str(rng.randrange(20)))
            elif choice == 6:
                w = rng.randint(-50, 50)
            elif choice == 7:
                w = rng.uniform(-50, 50)
            else:
                w = None if rng.random() < 0.5 else bytes([rng.randrange(256) for _ in range(3)])
            n = None if i % 17 == 0 else rng.choice([rng.randint(-1000, 1000), rng.uniform(-1000, 1000), str(rng.randrange(100))])
            connection.execute("INSERT INTO words VALUES (?, ?)", (w, n))
    connection.close()


def build_without_rowid(path):
    """A WITHOUT ROWID table whose primary key is text NOCASE then an integer descending, deep enough for interior pages."""
    rng = random.Random(13)
    connection = connect(path, 512)
    connection.execute("CREATE TABLE kv(k TEXT COLLATE NOCASE, n INTEGER, v, PRIMARY KEY (k, n DESC)) WITHOUT ROWID")
    with connection:
        connection.execute("BEGIN")
        seen = set()
        while len(seen) < 500:
            key = ("Key%03d" % rng.randrange(150), rng.randrange(-20, 20))
            folded = (key[0].lower(), key[1])
            if folded in seen:
                continue
            seen.add(folded)
            k = key[0] if rng.random() < 0.5 else key[0].upper()
            connection.execute("INSERT INTO kv VALUES (?, ?, ?)", (k, key[1], "v" * rng.randrange(60)))
    connection.close()


def build_utf16(path, encoding):
    """Text in UTF-16 with characters outside the BMP, and an index over it."""
    connection = connect(path, 1024, encoding=encoding)
    connection.execute("CREATE TABLE t(id INTEGER PRIMARY KEY, s TEXT)")
    connection.execute("CREATE INDEX t_s ON t(s)")
    values = ["hello", "", "ß", "日本語", "😀 grin", "a\u0000b", "Ωmega", "x" * 600]
    with connection:
        connection.execute("BEGIN")
        for i, value in enumerate(values):
            connection.execute("INSERT INTO t VALUES (?, ?)", (i + 1, value))
    connection.close()


def build_reserved(path):
    """32 reserved bytes per page. Python cannot set them, so a one-page file is patched before any table exists: the
    header's reserved count (offset 20) and page 1's cell content start (offset 105) move to the usable size."""
    page_size, reserved = 1024, 32
    connection = connect(path, page_size)
    connection.execute("PRAGMA user_version=1")
    connection.close()
    with open(path, "r+b") as handle:
        data = bytearray(handle.read())
        if len(data) != page_size:
            raise SystemExit("reserved: expected a one-page file")
        data[20] = reserved
        struct.pack_into(">H", data, 105, page_size - reserved)
        handle.seek(0)
        handle.write(data)
    rng = random.Random(17)
    connection = sqlite3.connect(path, isolation_level=None)
    connection.execute("CREATE TABLE t(id INTEGER PRIMARY KEY, v)")
    with connection:
        connection.execute("BEGIN")
        for i in range(200):
            connection.execute("INSERT INTO t VALUES (?, ?)", (i + 1, mixed_value(rng, i) if i % 10 else "o" * 2500))
    connection.close()


def build_auto_vacuum(path):
    """A full auto-vacuum file with pointer-map pages; the engine reads it and refuses writes (owner decision 3)."""
    connection = connect(path, 1024, auto_vacuum="FULL")
    connection.execute("CREATE TABLE t(id INTEGER PRIMARY KEY, v)")
    with connection:
        connection.execute("BEGIN")
        for i in range(300):
            connection.execute("INSERT INTO t VALUES (?, ?)", (i + 1, "p" * (i % 50) + str(i)))
        connection.execute("DELETE FROM t WHERE id % 3 = 0")
    connection.close()


def build_legacy(path):
    """Schema format 1 (SQLITE_DBCONFIG_LEGACY_FILE_FORMAT): DESC ignored in an index, no serial types 8 and 9."""
    connection = sqlite3.connect(path, isolation_level=None)
    connection.setconfig(sqlite3.SQLITE_DBCONFIG_LEGACY_FILE_FORMAT, True)
    connection.execute("PRAGMA page_size=1024")
    connection.execute("PRAGMA journal_mode=DELETE")
    connection.execute("CREATE TABLE t(id INTEGER PRIMARY KEY, n, s)")
    connection.execute("CREATE INDEX t_n ON t(n DESC)")
    with connection:
        connection.execute("BEGIN")
        for i in range(60):
            connection.execute("INSERT INTO t VALUES (?, ?, ?)", (i + 1, i % 3 - 1, "s%d" % i))
    connection.close()


def build_empty(path):
    """A database with no table: page 1 alone."""
    connection = connect(path, 4096)
    connection.execute("PRAGMA user_version=7")
    connection.close()


# name: (builder, what it covers, the shape of each index tree the engine is told, keyed by its sqlite_schema name, as
# (collation, descending) per column; a WITHOUT ROWID table's tree goes by the table's name)
FIXTURES_TABLE = {
    "page-512.db": (lambda p: build_pages(p, 512), "512-byte pages, every serial type, interior table and index pages", {"t_b": [("BINARY", False)]}),
    "page-1024.db": (lambda p: build_pages(p, 1024), "1,024-byte pages, every serial type", {"t_b": [("BINARY", False)]}),
    "page-4096.db": (lambda p: build_pages(p, 4096), "4,096-byte pages, every serial type", {"t_b": [("BINARY", False)]}),
    "page-65536.db": (lambda p: build_pages(p, 65536), "65,536-byte pages (header value 1), every serial type", {"t_b": [("BINARY", False)]}),
    "overflow.db": (build_overflow, "overflow chains in a table and an index", {"t_tag": [("BINARY", False)]}),
    "freelist.db": (build_freelist, "a freelist of several trunk pages", {}),
    "indexes.db": (build_indexes, "BINARY, NOCASE, RTRIM, DESC and two-column indexes over mixed types", {name: shape for name, _, _, shape in INDEXES}),
    "without-rowid.db": (build_without_rowid, "a WITHOUT ROWID table keyed NOCASE then DESC", {"kv": [("NOCASE", False), ("BINARY", True)]}),
    "utf16le.db": (lambda p: build_utf16(p, "UTF-16le"), "UTF-16le text and an index over it", {"t_s": [("BINARY", False)]}),
    "utf16be.db": (lambda p: build_utf16(p, "UTF-16be"), "UTF-16be text and an index over it", {"t_s": [("BINARY", False)]}),
    "reserved.db": (build_reserved, "32 reserved bytes per page, with overflow", {}),
    "auto-vacuum.db": (build_auto_vacuum, "full auto-vacuum with pointer-map pages", {}),
    "legacy-format.db": (build_legacy, "schema format 1: DESC ignored, no serial types 8 and 9", {"t_n": [("BINARY", False)]}),
    "empty.db": (build_empty, "no table: page 1 alone", {}),
}

# Fixtures whose index entries Python lists in B-tree order: index name -> (table, the ORDER BY giving that order)
INDEX_ORDERS = {
    "indexes.db": {name: ("words", order) for name, _, order, _ in INDEXES},
    "utf16le.db": {"t_s": ("t", "s, rowid")},
    "utf16be.db": {"t_s": ("t", "s, rowid")},
}

# ---------------------------------------------------------------- describing


def encode(value):
    if value is None:
        return None
    if isinstance(value, int):
        return {"int": value}
    if isinstance(value, float):
        return {"real": struct.pack(">d", value).hex()}
    if isinstance(value, str):
        raw = value.encode("utf-8", "surrogatepass")
        if len(raw) > INLINE:
            return {"text_sha256": hashlib.sha256(raw).hexdigest(), "length": len(raw)}
        return {"text": value}
    raw = bytes(value)
    if len(raw) > INLINE:
        return {"blob_sha256": hashlib.sha256(raw).hexdigest(), "length": len(raw)}
    return {"blob": raw.hex()}


def header(path):
    with open(path, "rb") as handle:
        data = handle.read(100)
    page_size = struct.unpack_from(">H", data, 16)[0]
    return {
        "pageSize": 65536 if page_size == 1 else page_size,
        "reservedBytes": data[20],
        "schemaFormat": struct.unpack_from(">I", data, 44)[0],
        "encoding": {0: "unset", 1: "UTF-8", 2: "UTF-16le", 3: "UTF-16be"}[struct.unpack_from(">I", data, 56)[0]],
        "autoVacuum": struct.unpack_from(">I", data, 52)[0] != 0,
    }


def describe(path, index_orders=None):
    """What Python reads from a fixture, opened from a copy so that a recovery never touches the committed files."""
    folder = tempfile.mkdtemp()
    try:
        copy = os.path.join(folder, os.path.basename(path))
        has = {}
        for suffix, key in (("", None), ("-journal", "journal"), ("-wal", "wal")):
            exists = os.path.exists(path + suffix)
            if key:
                has[key] = exists
            if exists:
                shutil.copyfile(path + suffix, copy + suffix)
        result = header(copy)
        connection = sqlite3.connect("file:%s?mode=ro" % copy, uri=True, isolation_level=None)
        connection.text_factory = lambda raw: raw.decode("utf-8", "surrogatepass")
        try:
            result["pageCount"] = connection.execute("PRAGMA page_count").fetchone()[0]
            result["freelistCount"] = connection.execute("PRAGMA freelist_count").fetchone()[0]
            result["journal"] = has["journal"]
            result["wal"] = has["wal"]
            check = connection.execute("PRAGMA integrity_check").fetchall()
            if check != [("ok",)]:
                raise SystemExit("%s: integrity_check: %s" % (path, check))
            schema = connection.execute("SELECT type, name, tbl_name, rootpage, sql FROM sqlite_schema ORDER BY rowid").fetchall()
            result["schema"] = [{"type": t, "name": n, "table": tb, "rootPage": r, "sql": s} for t, n, tb, r, s in schema]
            tables = {}
            for kind, name, _, _, sql in schema:
                if kind != "table" or name.startswith("sqlite_"):
                    continue
                alias = None
                if "WITHOUT ROWID" in sql.upper():
                    # The table's B-tree order is its primary key's order, which a full scan follows; the fixtures
                    # declare the key columns first, so a row lists the record's columns in order.
                    rows = connection.execute('SELECT * FROM "%s"' % name).fetchall()
                else:
                    rows = connection.execute('SELECT rowid, * FROM "%s" ORDER BY rowid' % name).fetchall()
                    keys = [(c[0], c[2]) for c in connection.execute('PRAGMA table_info("%s")' % name) if c[5]]
                    if len(keys) == 1 and keys[0][1].upper() == "INTEGER":
                        alias = keys[0][0]
                tables[name] = {"rowidAlias": alias, "rows": [[encode(v) for v in row] for row in rows]}
            result["tables"] = tables
            indexes = {}
            for name, (table, order) in sorted((index_orders or {}).items()):
                columns = [r[2] for r in connection.execute('PRAGMA index_info("%s")' % name).fetchall()]
                select = ", ".join('"%s"' % c for c in columns)
                rows = connection.execute('SELECT %s, rowid FROM "%s" INDEXED BY "%s" ORDER BY %s' % (select, table, name, order)).fetchall()
                indexes[name] = [[encode(v) for v in row] for row in rows]
            if indexes:
                result["indexEntries"] = indexes
        finally:
            connection.close()
        return result
    finally:
        shutil.rmtree(folder)


def write(out):
    os.makedirs(out, exist_ok=True)
    entries = {}
    for name, (build, covers, shapes) in FIXTURES_TABLE.items():
        path = os.path.join(out, name)
        for suffix in ("", "-journal", "-wal"):
            if os.path.exists(path + suffix):
                os.remove(path + suffix)
        build(path)
        entry = {"covers": covers}
        if shapes:
            entry["indexShapes"] = {index: [{"collation": c, "descending": d} for c, d in shape] for index, shape in shapes.items()}
        entry.update(describe(path, INDEX_ORDERS.get(name)))
        entries[name] = entry
    document = {
        "generator": "tools/data/sqlite/fixtures.py",
        "sqliteVersion": sqlite3.sqlite_version,
        "fixtures": entries,
    }
    with open(os.path.join(out, "fixtures.json"), "w", encoding="utf-8", newline="\n") as handle:
        handle.write(dump(document) + "\n")
    return document


def dump(document):
    """Indented JSON with each row of values on one line."""
    rows = []

    def mark(node):
        if isinstance(node, dict):
            return {key: mark(value) for key, value in node.items()}
        if isinstance(node, list):
            if node and all(isinstance(item, list) for item in node):
                rows.extend(node)
                return ["\0row%d" % i for i in range(len(rows) - len(node), len(rows))]
            return [mark(item) for item in node]
        return node

    text = json.dumps(mark(document), indent=1, ensure_ascii=False)
    for i in reversed(range(len(rows))):
        text = text.replace('"\\u0000row%d"' % i, json.dumps(rows[i], ensure_ascii=False, separators=(",", ":")))
    return text


def facts(entry):
    """What Python read back: the entry without what the generator states."""
    return {key: value for key, value in entry.items() if key not in ("covers", "indexShapes")}


def check(out):
    """Problems, one line each: a fixture missing, or one whose committed file or regenerated copy reads differently."""
    problems = []
    try:
        with open(os.path.join(out, "fixtures.json"), encoding="utf-8") as handle:
            committed = json.load(handle)["fixtures"]
    except (OSError, ValueError, KeyError) as error:
        return ["fixtures.json: %s" % error]
    folder = tempfile.mkdtemp()
    try:
        fresh = write(folder)["fixtures"]
        for name in sorted(set(committed) | set(fresh)):
            if name not in fresh:
                problems.append("unknown: %s" % name)
                continue
            if name not in committed or not os.path.exists(os.path.join(out, name)):
                problems.append("missing: %s" % name)
                continue
            if committed[name] != fresh[name]:
                problems.append("regenerated differs: %s" % name)
            if facts(committed[name]) != describe(os.path.join(out, name), INDEX_ORDERS.get(name)):
                problems.append("committed file differs: %s" % name)
    finally:
        shutil.rmtree(folder)
    return problems


def main(argv):
    parser = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    parser.add_argument("--check", action="store_true")
    parser.add_argument("--out", default=FIXTURES)
    args = parser.parse_args(argv)
    if args.check:
        problems = check(args.out)
        for problem in problems:
            print(problem)
        return 1 if problems else 0
    write(args.out)
    if os.path.abspath(args.out) == FIXTURES:
        write_seeds(args.out)
    print(args.out)
    return 0


def write_seeds(out):
    """The data-sqlite-file target's seeds: selector byte 0 (the read-only mode) and each fixture under 300 KB."""
    os.makedirs(SEEDS, exist_ok=True)
    for name in os.listdir(SEEDS):
        os.remove(os.path.join(SEEDS, name))
    for name in FIXTURES_TABLE:
        with open(os.path.join(out, name), "rb") as handle:
            data = handle.read()
        if len(data) <= SEED_MAX_BYTES:
            with open(os.path.join(SEEDS, os.path.splitext(name)[0] + "-s0"), "wb") as handle:
                handle.write(b"\x00" + data)


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
