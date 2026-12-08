#!/usr/bin/env python3
"""Tests of scan.py: each feeds it a fixture listing and its own entries.txt and units.txt.

Run: python spikes/remote-crypto/tools/test_scan.py
"""
import io
import os
import sys
import tempfile

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

import scan  # noqa: E402

ENTRY = "X25519:ScalarMult51"

JIT_HEAD = """\
; Assembly listing for method Spike.{name} ({tier})
; Emitting BLENDED_CODE for generic X64 + VEX on Windows
; {tier} code

G_M000_IG01:                ;; offset=0x0000
"""

JIT_TAIL = """\

; Total bytes of code 42

   7: JIT compiled Spike.{name} [{tier}, IL size=204, code size=42]
"""

ENTRY_SIGNATURE = "X25519:ScalarMult51(System.ReadOnlySpan`1[byte],System.Span`1[byte])"

KINDS_BODY = """\
       push     rbx
       mov      rax, qword ptr [rbp-0x10]
       mov      rax, qword ptr [rdx+8*rcx]
       lea      rax, [rdx+8*rcx]
       div      rcx
       call     [System.Math:BigMul(ulong,ulong,byref):ulong]
       jne      SHORT G_M000_IG02
       jmp      SHORT G_M000_IG02

G_M000_IG02:                ;; offset=0x0020
       ret
"""

BRANCH_FREE_BODY = """\
       mov      rax, rcx
       mul      rdx
       add      rax, rdx
       ret
"""


def jit(name, tier, body):
    return JIT_HEAD.format(name=name, tier=tier) + body + JIT_TAIL.format(name=name, tier=tier)


def run(listing, os_name, compiler, form, entries=(ENTRY,), units=(), extra=()):
    """Runs scan.main on a fixture; returns (exit code, rows as lists of columns, stderr text)."""
    with tempfile.TemporaryDirectory() as directory:
        paths = {}
        for name, text in (
            ("listing.txt", listing),
            ("entries.txt", "".join(line + "\n" for line in entries)),
            ("units.txt", "".join(line + "\n" for line in units)),
        ):
            paths[name] = os.path.join(directory, name)
            with open(paths[name], "w", encoding="utf-8", newline="\n") as handle:
                handle.write(text)
        out, err = io.StringIO(), io.StringIO()
        code = scan.main(
            [
                paths["listing.txt"],
                os_name,
                compiler,
                form,
                "--entries",
                paths["entries.txt"],
                "--units",
                paths["units.txt"],
                *extra,
            ],
            out,
            err,
        )
    rows = [line.split("\t") for line in out.getvalue().splitlines()]
    assert all(len(row) == 7 for row in rows), rows
    return code, rows, err.getvalue()


def of(rows, function):
    return [row for row in rows if row[0] == function]


def kinds(rows):
    return [row[5] for row in rows]


def test_kinds():
    code, rows, _ = run(jit(ENTRY_SIGNATURE, "Tier1", KINDS_BODY), "windows", "jit", "BigMul", units=("Field51:Mul",))
    assert code == 0
    mine = of(rows, ENTRY)
    assert kinds(mine) == ["listed", "indexed", "div", "call", "jcc"], mine
    by_kind = {row[5]: row[6] for row in mine}
    assert "jne" in by_kind["jcc"]
    assert "div      rcx".split()[0] in by_kind["div"] and "rcx" in by_kind["div"]
    assert "[rdx+8*rcx]" in by_kind["indexed"] and "mov" in by_kind["indexed"]
    assert "System.Math:BigMul" in by_kind["call"]
    for row in mine:
        assert row[1:5] == ["jit", "Tier1", "windows", "BigMul"], row
    assert not any("jmp" in row[6] or "lea" in row[6] or "[rbp-0x10]" in row[6] for row in mine), mine


def test_branch_free():
    code, rows, _ = run(jit(ENTRY_SIGNATURE, "Tier1", BRANCH_FREE_BODY), "windows", "jit", "BigMul")
    assert code == 0
    assert kinds(rows) == ["listed"], rows
    assert rows[0][0] == ENTRY


def test_inlined_unit():
    # Field51:Mul121665 has code of its own; it must not be taken for the unit Field51:Mul.
    listing = jit(ENTRY_SIGNATURE, "Tier1", BRANCH_FREE_BODY) + jit(
        "Field51:Mul121665(byref):Spike.Field51", "Tier1", BRANCH_FREE_BODY
    )
    code, rows, _ = run(listing, "windows", "jit", "BigMul", units=("Field51:Mul",))
    assert code == 0
    inlined = [row for row in rows if row[5] == "inlined"]
    assert len(inlined) == 1 and inlined[0][0] == "Field51:Mul", rows
    assert kinds(of(rows, "Field51:Mul121665")) == ["listed"], rows


DUMPBIN = """\
Microsoft (R) COFF/PE Dumper Version 14.51.36260.0

Dump of file remote-crypto-spike.exe

File Type: EXECUTABLE IMAGE

remote_crypto_spike_Spike_X25519__ScalarMult51:
  000000014006A7E0: push        rbx
  000000014006A7E2: cmp         ecx,20h
  000000014006A7E5: jb          000000014006A7F0
  000000014006A7E7: idiv        rcx
  000000014006A7EA: call        S_P_CoreLib_System_Math___BigMul_g__SoftwareFallback_48_0
  000000014006A7F0: ret
  000000014006A7F1: CC CC CC CC CC CC CC CC CC CC CC CC CC CC CC  IIIIIIIIIIIIIII
remote_crypto_spike_Spike_Field51__Mul121665:
  000000014006A800: ret
remote_crypto_spike_Spike_Field51__CSwap_0:
  000000014006A810: ret
"""


def test_dumpbin():
    code, rows, _ = run(DUMPBIN, "windows", "aot", "BigMul", units=("Field51:Mul", "Field51:CSwap"))
    assert code == 0
    mine = of(rows, ENTRY)
    assert kinds(mine) == ["listed", "jcc", "div", "call"], mine
    for row in mine:
        assert row[1:5] == ["aot", "-", "windows", "BigMul"], row
    by_kind = {row[5]: row[6] for row in mine}
    assert "jb" in by_kind["jcc"] and "idiv" in by_kind["div"]
    assert "S_P_CoreLib_System_Math___BigMul_g__SoftwareFallback_48_0" in by_kind["call"]
    # Mul121665 is not Mul; an overload suffix (_0) still names the unit.
    inlined = [row[0] for row in rows if row[5] == "inlined"]
    assert inlined == ["Field51:Mul"], rows


OBJDUMP = """\

remote-crypto-spike:     file format elf64-x86-64


Disassembly of section __managedcode:

0000000000401000 <remote_crypto_spike_Spike_X25519__ScalarMult51>:
  401000:\tpush   rbx
  401001:\tcmp    ecx,0x20
  401004:\tjae    401010 <remote_crypto_spike_Spike_X25519__ScalarMult51+0x10>
  401006:\tmov    rax,QWORD PTR [rdx+rcx*8]
  40100a:\tlea    rax,[rdx+rcx*8]
  40100e:\tjmp    401010 <remote_crypto_spike_Spike_X25519__ScalarMult51+0x10>
  401010:\tcall   401200 <S_P_CoreLib_System_Math__BigMul>
  401015:\tnop    DWORD PTR [rax+rax*1+0x0]
  40101d:\tret

0000000000401200 <S_P_CoreLib_System_Math__BigMul>:
  401200:\tret
"""


def test_objdump():
    code, rows, _ = run(OBJDUMP, "linux", "aot", "BigMul")
    assert code == 0
    mine = of(rows, ENTRY)
    assert kinds(mine) == ["listed", "jcc", "indexed", "call"], mine
    by_kind = {row[5]: row[6] for row in mine}
    assert "jae" in by_kind["jcc"] and "[rdx+rcx*8]" in by_kind["indexed"]
    assert "S_P_CoreLib_System_Math__BigMul" in by_kind["call"]
    for row in mine:
        assert row[1:5] == ["aot", "-", "linux", "BigMul"], row


def test_missing_entry():
    listing = jit("Field51:Mul(byref,byref):Spike.Field51", "Tier1", BRANCH_FREE_BODY)
    code, rows, err = run(listing, "windows", "jit", "BigMul")
    assert code == 1
    assert "scan: no listing for X25519:ScalarMult51" in err, err
    assert rows == []


def test_tier0_only():
    tier0 = jit(ENTRY_SIGNATURE, "Tier0", KINDS_BODY)
    code, _, err = run(tier0, "windows", "jit", "BigMul")
    assert code == 1
    assert "scan: no optimised listing for X25519:ScalarMult51" in err, err

    # Instrumented Tier0 is not an optimised tier either.
    code, _, err = run(tier0 + jit(ENTRY_SIGNATURE, "Instrumented Tier0", KINDS_BODY), "windows", "jit", "BigMul")
    assert code == 1
    assert "scan: no optimised listing for X25519:ScalarMult51" in err, err

    code, rows, _ = run(tier0 + jit(ENTRY_SIGNATURE, "Tier1", KINDS_BODY), "windows", "jit", "BigMul")
    assert code == 0
    assert [row[2] for row in rows if row[5] == "listed"] == ["Tier0", "Tier1"], rows
    assert {row[2] for row in rows if row[5] == "jcc"} == {"Tier0", "Tier1"}, rows


CLOSURE = """\
Dump of file remote-crypto-spike.exe

S_P_CoreLib_System_Math__BigMul:
  0000000140001000: ret
S_P_CoreLib_System_Buffer__Memmove:
  0000000140001010: ret
remote_crypto_spike_Spike_X25519__ScalarMult51:
  0000000140002000: call        remote_crypto_spike_Spike_X25519__Clamp
  0000000140002005: call        S_P_CoreLib_System_Buffer__Memmove
  000000014000200A: jmp         remote_crypto_spike_Spike_Field51__Invert
remote_crypto_spike_Spike_X25519__Clamp:
  0000000140002010: call        remote_crypto_spike_Spike_Other__Helper
  0000000140002015: ret
remote_crypto_spike_Spike_Other__Helper:
  0000000140002020: call        S_P_CoreLib_System_Math__BigMul
  0000000140002025: ret
remote_crypto_spike_Spike_Field51__Invert:
  0000000140002030: ret
remote_crypto_spike_Spike_Cost__Run:
  0000000140002040: call        remote_crypto_spike_Spike_X25519__ScalarMult51
  0000000140002045: ret
"""


def test_closure():
    with tempfile.TemporaryDirectory() as directory:
        paths = {}
        for name, text in (
            ("full.txt", CLOSURE),
            ("entries.txt", ENTRY + "\n"),
            ("units.txt", ""),
            ("callees.txt", "Math:BigMul\n"),
        ):
            paths[name] = os.path.join(directory, name)
            with open(paths[name], "w", encoding="utf-8", newline="\n") as handle:
                handle.write(text)
        out, err = io.StringIO(), io.StringIO()
        code = scan.main(
            [
                "--closure",
                paths["full.txt"],
                "--entries",
                paths["entries.txt"],
                "--units",
                paths["units.txt"],
                "--callees",
                paths["callees.txt"],
            ],
            out,
            err,
        )
    assert code == 0, err.getvalue()
    labels = [line[:-1] for line in out.getvalue().splitlines() if line.endswith(":") and not line.startswith(" ")]
    # The entry, the spike functions it reaches by call or tail jump, then the named callee. Neither the
    # runtime function it calls (Memmove) nor its caller (Cost) is kept.
    assert labels == [
        "S_P_CoreLib_System_Math__BigMul",
        "remote_crypto_spike_Spike_X25519__ScalarMult51",
        "remote_crypto_spike_Spike_X25519__Clamp",
        "remote_crypto_spike_Spike_Other__Helper",
        "remote_crypto_spike_Spike_Field51__Invert",
    ], labels
    assert "call        remote_crypto_spike_Spike_Other__Helper" in out.getvalue()


if __name__ == "__main__":
    tests = [value for name, value in sorted(globals().items()) if name.startswith("test_") and callable(value)]
    failed = 0
    for test in tests:
        try:
            test()
            print(f"{test.__name__}: ok")
        except AssertionError as error:
            failed += 1
            print(f"{test.__name__}: FAIL {error}")
    print(f"{len(tests) - failed} of {len(tests)} tests pass")
    sys.exit(1 if failed else 0)
