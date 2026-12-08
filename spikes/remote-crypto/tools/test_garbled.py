#!/usr/bin/env python3
"""Tests of garbled.py.

Run: python spikes/remote-crypto/tools/test_garbled.py
"""
import os
import sys
import unittest

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

import garbled  # noqa: E402

CLEAN = """\
; Assembly listing for method Spike.Ntt:Forward(System.Span`1[short]) (Tier1-OSR)
; Emitting BLENDED_CODE for generic X64 + VEX on Windows

G_M000_IG01:                ;; offset=0x0000
       sub      rsp, 72
       mov      qword ptr [rsp+0xC8], r14
       align    [2 bytes for IG06]
G_M000_IG02:
       jge      SHORT G_M000_IG04
       ret      

; Total bytes of code 262

 179: JIT compiled Spike.Ntt:Forward(System.Span`1[short]) [Tier1-OSR @0x79, IL size=120, code size=262]
RWD00  	dq	0123456789ABCDEFh
"""

# Lines of a listing two threads wrote at once (jit-windows-x64-BigMul.txt as first taken in Task 5).
INTERLEAVED = [
    "qword ptr ; rbp based frame",
    "[rsp+0xC8], r14",
    "G_M000_IG01:[rsp+                ;; offset=0x0000",
    " mov      eax, dword ptr [       lea      rax+0x08]",
    "             vxorps    align    xmm4, xmm4, xmm4",
    "G_M000_IG09:                ;; offset=0x00ED 248: JIT compiled Spike.Block:Enter(byref) [Tier1, IL size=49, code size=75]",
    "       mov             mov      qword ptr [rsp+0xB8]edx, 65",
]


class GarbledTests(unittest.TestCase):
    def test_clean_listing(self):
        self.assertEqual(garbled.garbled(CLEAN.split("\n")), [])

    def test_interleaved_lines(self):
        for line in INTERLEAVED:
            self.assertEqual(garbled.garbled([line]), [(1, line)], line)

    def test_line_numbers(self):
        lines = CLEAN.split("\n")
        lines.insert(4, INTERLEAVED[0])
        self.assertEqual(garbled.garbled(lines), [(5, INTERLEAVED[0])])


if __name__ == "__main__":
    unittest.main()
