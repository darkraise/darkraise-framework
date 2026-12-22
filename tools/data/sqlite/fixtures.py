#!/usr/bin/env python3
"""The SQLite engine's fixtures under tests/assets/verification/sqlite, written through Python's sqlite3 module.

  tools/data/sqlite/fixtures.py            write every fixture and fixtures.json
  tools/data/sqlite/fixtures.py --check    regenerate into a temporary folder and exit 1 when a fixture's decoded rows
                                           or structure differ from fixtures.json, or the committed file's do

--out DIR names another folder than the committed one. Writing the committed folder also writes the seeds of the
data-sqlite-file and data-sqlite-journal fuzz targets (write_seeds). fixtures.json holds the SQLite version that wrote the files,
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
import subprocess
import sys
import tempfile

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__)))))
FIXTURES = os.path.join(ROOT, "tests", "assets", "verification", "sqlite")
SEEDS = os.path.join(ROOT, "tests", "assets", "verification", "fuzz", "data-sqlite-file", "seeds")
JOURNAL_SEEDS = os.path.join(ROOT, "tests", "assets", "verification", "fuzz", "data-sqlite-journal", "seeds")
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


JOURNAL_MAGIC = bytes.fromhex("d9d505f920a163d7")

# Run in a child process, which os._exit ends in the middle of its last transaction, so the journal stays hot. argv:
# the database, the journal mode, then each transaction's statements separated by ";"; every transaction but the last
# commits.
CRASH_SCRIPT = r"""
import os, sqlite3, sys
path, mode, transactions = sys.argv[1], sys.argv[2], sys.argv[3:]
connection = sqlite3.connect(path, isolation_level=None)
connection.execute("PRAGMA journal_mode=%s" % mode)
connection.execute("PRAGMA cache_size=8")
for number, statements in enumerate(transactions):
    connection.execute("BEGIN")
    for statement in statements.split(";"):
        connection.execute(statement)
    if number < len(transactions) - 1:
        connection.execute("COMMIT")
os._exit(0)
"""


def build_journal_base(path, rows=60):
    """A 1,024-byte-page table, committed, for the journal fixtures to change."""
    connection = connect(path, 1024)
    connection.execute("CREATE TABLE t(id INTEGER PRIMARY KEY, n INTEGER, v BLOB)")
    rng = random.Random(37)
    connection.execute("BEGIN")
    for i in range(rows):
        connection.execute("INSERT INTO t(n, v) VALUES (?, ?)", (i, bytes(rng.randrange(256) for _ in range(120))))
    connection.execute("COMMIT")
    connection.close()


def crash(path, mode, *transactions):
    subprocess.run([sys.executable, "-c", CRASH_SCRIPT, path, mode, *transactions], check=True)
    with open(path + "-journal", "rb") as handle:
        if handle.read(1) in (b"", b"\0"):
            raise SystemExit("%s: the crashed transaction left no hot journal" % path)


def segments(path):
    """The journal's segment headers that carry the magic, as (offset, record count)."""
    with open(path, "rb") as handle:
        data = handle.read()
    found, offset = [], 0
    while offset + 28 <= len(data) and data[offset : offset + 8] == JOURNAL_MAGIC:
        records, _, _, sector, page_size = struct.unpack_from(">IIIII", data, offset + 8)
        found.append((offset, records))
        offset = (offset + sector + records * (page_size + 8) + sector - 1) // sector * sector
    return found


def build_hot_spilled(path):
    """A transaction that spilled pages into the database, ended by os._exit: a hot journal of several segments."""
    build_journal_base(path)
    crash(
        path,
        "DELETE",
        "WITH RECURSIVE c(i) AS (SELECT 1 UNION ALL SELECT i + 1 FROM c WHERE i < 200) "
        "INSERT INTO t(n, v) SELECT i, zeroblob(300) FROM c;UPDATE t SET n = n + 1 WHERE id % 3 = 0",
    )
    if len(segments(path + "-journal")) < 2:
        raise SystemExit("%s: the journal has fewer than two segments" % path)


def build_stale_persist(path):
    """A PERSIST transaction that rewrote every page committed, then a shorter one spilled and ended by os._exit: the
    hot journal's segments lie over the start of the committed transaction's longer, stale ones."""
    build_journal_base(path, rows=400)
    crash(path, "PERSIST", "UPDATE t SET n = n + 1, v = zeroblob(130)", "UPDATE t SET n = n - 1 WHERE id <= 120")
    if os.path.getsize(path + "-journal") <= sum(r for _, r in segments(path + "-journal")) * 1032 + 4096:
        raise SystemExit("%s: the stale transaction's journal is not longer than the hot one" % path)


def build_zero_length_journal(path):
    """An empty journal beside the database: not hot."""
    build_journal_base(path)
    open(path + "-journal", "wb").close()


def build_zeroed_header(path):
    """A PERSIST journal left by a commit: its header zeroed, its records still there; not hot."""
    build_journal_base(path)
    connection = sqlite3.connect(path, isolation_level=None)
    connection.execute("PRAGMA journal_mode=PERSIST")
    connection.execute("UPDATE t SET n = -n")
    connection.close()
    with open(path + "-journal", "rb") as handle:
        data = handle.read()
    if len(data) <= 28 or any(data[:28]):
        raise SystemExit("%s: the PERSIST journal's header is not zeroed" % path)


def unfinalized(path):
    """The database after a committed PERSIST transaction, with that transaction's journal header written back, as a
    crash between the database's sync and the journal's finalization leaves them: rolling it back restores the state
    before the transaction. The zeroed nonce is found from the first record's checksum."""
    build_journal_base(path)
    with sqlite3.connect(path) as probe:
        before_pages = probe.execute("PRAGMA page_count").fetchone()[0]
    connection = sqlite3.connect(path, isolation_level=None)
    connection.execute("PRAGMA journal_mode=PERSIST")
    connection.execute("UPDATE t SET n = n * 10, v = zeroblob(200) WHERE id <= 30")
    connection.close()
    with open(path + "-journal", "rb") as handle:
        data = bytearray(handle.read())
    page_size = 1024
    record = page_size + 8
    for sector in (4096, 512, 1024, 2048, 8192, 16384, 32768, 65536):
        nonces = set()
        count = (len(data) - sector) // record
        for i in range(count):
            at = sector + i * record
            page = struct.unpack_from(">I", data, at)[0]
            content = data[at + 4 : at + 4 + page_size]
            checksum = struct.unpack_from(">I", data, at + 4 + page_size)[0]
            if not 1 <= page <= before_pages:
                nonces.add(None)
                break
            nonces.add((checksum - sum(content[j] for j in range(page_size - 200, 0, -200))) & 0xFFFFFFFF)
        if count > 0 and len(nonces) == 1 and None not in nonces:
            break
    else:
        raise SystemExit("%s: no sector size fits the PERSIST journal" % path)
    data[:28] = JOURNAL_MAGIC + struct.pack(">IIIII", count, nonces.pop(), before_pages, sector, page_size)
    return data, sector


def super_journal_record(name, sector, offset):
    """pager.c writeSuperJournal: page number PAGER_SJ_PGNO, the name, its length, its checksum and the magic, at the
    sector after the records."""
    raw = name.encode("utf-8")
    start = (offset + sector - 1) // sector * sector
    lock_page = 0x40000000 // 1024 + 1
    body = struct.pack(">I", lock_page) + raw + struct.pack(">II", len(raw), sum(raw) & 0xFFFFFFFF) + JOURNAL_MAGIC
    return start, body


def build_super_journal(path, present):
    """A hot journal naming a super-journal: rolled back when the super-journal exists and is not empty, finalized as
    committed when it does not."""
    data, sector = unfinalized(path)
    name = os.path.basename(path) + "-super"
    start, body = super_journal_record(name, sector, len(data))
    data.extend(bytes(start - len(data)))
    data.extend(body)
    with open(path + "-journal", "wb") as handle:
        handle.write(data)
    if present:
        # SQLite lists its child journals, each ending in a zero byte; an empty file reads as no super-journal.
        with open(os.path.join(os.path.dirname(path), name), "wb") as handle:
            handle.write(os.path.basename(path).encode("utf-8") + b"-journal\0")


WAL_FRAME = 1024 + 24


def wal_connection(path):
    """A connection in WAL mode that leaves its log as it is when it closes."""
    connection = sqlite3.connect(path, isolation_level=None)
    connection.setconfig(sqlite3.SQLITE_DBCONFIG_NO_CKPT_ON_CLOSE, True)
    connection.execute("PRAGMA journal_mode=WAL")
    connection.execute("PRAGMA wal_autocheckpoint=0")
    return connection


def close_wal(path, connection):
    """Closes the connection and drops the shared-memory index, which no reader of the fixtures uses."""
    connection.close()
    if os.path.exists(path + "-shm"):
        os.remove(path + "-shm")
    if not os.path.exists(path + "-wal") or os.path.getsize(path + "-wal") <= 32:
        raise SystemExit("%s: no log was left" % path)


def wal_commits(connection):
    """Three commits: one that grows the database, one that changes pages the first one wrote, one that frees pages."""
    connection.execute("INSERT INTO t(n, v) SELECT n + 1000, zeroblob(300) FROM t")
    connection.execute("UPDATE t SET n = -n WHERE id % 5 = 0")
    connection.execute("DELETE FROM t WHERE id BETWEEN 70 AND 90")


def build_wal(path):
    """Commits in the log that no checkpoint copied into the database file."""
    build_journal_base(path)
    connection = wal_connection(path)
    wal_commits(connection)
    close_wal(path, connection)


def build_wal_torn(path):
    """The last commit's last frame cut in half, as a crash in the middle of its write leaves it: that commit is gone."""
    build_wal(path)
    size = os.path.getsize(path + "-wal")
    if (size - 32) % WAL_FRAME:
        raise SystemExit("%s: the log does not end with a frame" % path)
    os.truncate(path + "-wal", size - WAL_FRAME // 2)


def build_wal_restarted(path):
    """A log restarted after a full checkpoint: a short new run in front of the frames of the older, longer one."""
    build_journal_base(path)
    connection = wal_connection(path)
    wal_commits(connection)
    busy, frames, copied = connection.execute("PRAGMA wal_checkpoint(RESTART)").fetchone()
    if busy or frames != copied:
        raise SystemExit("%s: the checkpoint did not finish" % path)
    connection.execute("UPDATE t SET n = 7 WHERE id = 3")
    close_wal(path, connection)
    if os.path.getsize(path + "-wal") < 32 + frames * WAL_FRAME:
        raise SystemExit("%s: the older run's frames are gone" % path)


def build_wal_uncommitted(path):
    """Frames that a transaction ended by os._exit had spilled, behind the last commit: no part of the database."""
    build_journal_base(path)
    subprocess.run(
        [sys.executable, "-c", CRASH_SCRIPT, path, "WAL", "UPDATE t SET n = n + 1", "UPDATE t SET n = 0, v = zeroblob(400)"],
        check=True,
    )
    os.remove(path + "-shm")
    with open(path + "-wal", "rb") as handle:
        data = handle.read()
    commits = [struct.unpack_from(">I", data, at + 4)[0] for at in range(32, len(data) - WAL_FRAME + 1, WAL_FRAME)]
    if not any(commits) or commits[-1]:
        raise SystemExit("%s: no uncommitted frame follows the last commit" % path)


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
    "hot-spilled.db": (build_hot_spilled, "a hot journal of several segments from a spilled transaction ended by os._exit", {}),
    "stale-persist.db": (build_stale_persist, "a hot PERSIST journal before a larger committed transaction's stale segments", {}),
    "zero-length-journal.db": (build_zero_length_journal, "an empty journal: not hot", {}),
    "zeroed-header-journal.db": (build_zeroed_header, "a PERSIST journal with its header zeroed: not hot", {}),
    "super-journal-present.db": (lambda p: build_super_journal(p, True), "a hot journal naming a super-journal that exists: rolled back", {}),
    "super-journal-missing.db": (lambda p: build_super_journal(p, False), "a hot journal naming a super-journal that is gone: finalized, not rolled back", {}),
    "wal.db": (build_wal, "commits in a write-ahead log that no checkpoint copied", {}),
    "wal-torn.db": (build_wal_torn, "a log whose last frame is cut in half: its last commit is gone", {}),
    "wal-restarted.db": (build_wal_restarted, "a restarted log with an older run's frames behind the new one's", {}),
    "wal-uncommitted.db": (build_wal_uncommitted, "a log ending in spilled frames of a transaction ended by os._exit", {}),
}

# Files beside a fixture that its journal names, copied with it.
COMPANIONS = {"super-journal-present.db": ["super-journal-present.db-super"]}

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
        for companion in COMPANIONS.get(os.path.basename(path), []):
            shutil.copyfile(os.path.join(os.path.dirname(path), companion), os.path.join(folder, companion))
        result = header(copy)
        # A hot journal is rolled back only through a writable connection, and a super-journal's name is relative to
        # the working directory.
        mode = "rw" if has["journal"] or has["wal"] else "ro"
        cwd = os.getcwd()
        os.chdir(folder)
        connection = sqlite3.connect("file:%s?mode=%s" % (copy, mode), uri=True, isolation_level=None)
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
            os.chdir(cwd)
        return result
    finally:
        shutil.rmtree(folder)


def write(out):
    os.makedirs(out, exist_ok=True)
    entries = {}
    for name, (build, covers, shapes) in FIXTURES_TABLE.items():
        path = os.path.join(out, name)
        for stale in [path + suffix for suffix in ("", "-journal", "-wal", "-shm")] + [os.path.join(out, c) for c in COMPANIONS.get(name, [])]:
            if os.path.exists(stale):
                os.remove(stale)
        build(path)
        entry = {"covers": covers}
        if name in COMPANIONS:
            entry["companions"] = COMPANIONS[name]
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
    return {key: value for key, value in entry.items() if key not in ("covers", "indexShapes", "companions")}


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
    """The fuzz targets' seeds. data-sqlite-file: each fixture under 300 KB without a journal or log, once behind selector
    byte 0 (the read-only mode, -s0) and once behind 1 (the read-write mode, -s1). data-sqlite-journal: a selector byte,
    the database's length as four bytes big-endian, the database, then what is beside it: a journal behind selector 0, a
    write-ahead log behind 3 and again behind 7, which has the target seal the log's checksums anew, and either of them
    behind 8 more than its first, the read-only mode."""
    for folder in (SEEDS, JOURNAL_SEEDS):
        os.makedirs(folder, exist_ok=True)
        for name in os.listdir(folder):
            os.remove(os.path.join(folder, name))
    for name in FIXTURES_TABLE:
        path = os.path.join(out, name)
        with open(path, "rb") as handle:
            data = handle.read()
        stem = os.path.splitext(name)[0]
        log = next((path + suffix for suffix in ("-journal", "-wal") if os.path.exists(path + suffix)), None)
        if log is None:
            seeds = {stem + "-s%d" % selector: bytes([selector]) + data for selector in (0, 1)}
            folder = SEEDS
        else:
            with open(log, "rb") as handle:
                body = struct.pack(">I", len(data)) + data + handle.read()
            seeds = {stem + "-s%d" % selector: bytes([selector]) + body for selector in ((3, 7, 11) if log.endswith("-wal") else (0, 8))}
            folder = JOURNAL_SEEDS
        for seed_name, seed in seeds.items():
            if len(seed) <= SEED_MAX_BYTES:
                with open(os.path.join(folder, seed_name), "wb") as handle:
                    handle.write(seed)


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
