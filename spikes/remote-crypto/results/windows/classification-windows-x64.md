# Emitted-code classification, Windows x64

**Result: no row is secret.** Of the 1402 conditional jumps, divisions and indexed operands that
`scan-windows-x64.tsv` holds, under the JIT and NativeAOT and under all three forms of `Field51`'s wide product,
every one is public. `results/secret-rows.tsv` holds its header line only.

## What was read

- Listings: `jit-windows-x64-<form>.txt` with its callees pass `jit-windows-x64-<form>.txt.r2r0.txt`, and
  `aot-windows-x64-<form>.txt`, for `<form>` = `BigMul`, `UInt128`, `Bmi2`. The JIT listings are around a `warm`
  run on the release runtime (the versions are in `probe-W-JIT.txt`); the NativeAOT listings are `dumpbin
  -disasm:nobytes` of the default publish (no `IlcInstructionSet`), reduced to the closure of contract C7.
- `ML-KEM` and `Field26` functions do not depend on the form and are scanned under `BigMul` only. The other two
  forms contribute `Field51`, `X25519:ScalarMult51`, `X25519:LadderStep51` and the runtime callees they add.
- JIT tiers that appeared: `Instrumented Tier0`, `MinOpts`, `Tier0`, `Tier0-FullOpts`, `Tier1`, `Tier1-OSR`. `Tier0-FullOpts` is the JIT skipping Tier0 for a method with a loop it cannot
  replace on the stack (every entry that has `stackalloc` and a loop); `MinOpts` appears only in the callees pass,
  for `CryptographicOperations.FixedTimeEquals`, which asks for it by attribute. Several methods were compiled at
  `Instrumented Tier0` twice; both listings are in the file and both were scanned.
- Everything here was taken at commit `0125613a8`, in which `Poly.SampleNtt` takes SHAKE128 in one call; the
  listings taken first, at `30116a522`, are in the history. The JIT writes a listing from two threads (the tiering
  thread compiles while the main thread does) and their output can interleave inside a line, which hides rows from
  the scan: the `BigMul` listing of `30116a522` held 78 such lines, across `Ntt:Forward` at `Tier1-OSR` and
  `Poly:Encode` at `Instrumented Tier0`, whose rows that scan gave partly to the wrong function. Each JIT listing
  here was taken again until `tools/garbled.py` found no such line, which `tools/disasm.sh` now does by itself.

## Totals

| Listing | Form | Functions | range | cookie | zeroing | probe | patchpoint | static | back | forward | element | div | Rows | Secret |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| jit | BigMul | 172 | 250 | 13 | 99 | 2 | 57 | 2 | 183 | 56 | 163 | 2 | 827 | 0 |
| jit callees pass | BigMul | 13 | 3 | 0 | 0 | 0 | 0 | 0 | 1 | 1 | 0 | 0 | 5 | 0 |
| aot | BigMul | 56 | 119 | 9 | 36 | 2 | 0 | 7 | 64 | 25 | 58 | 0 | 320 | 0 |
| jit | UInt128 | 49 | 15 | 1 | 30 | 0 | 2 | 0 | 22 | 1 | 1 | 0 | 72 | 0 |
| jit callees pass | UInt128 | 18 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 8 | 0 | 0 | 8 | 0 |
| aot | UInt128 | 15 | 15 | 1 | 24 | 0 | 0 | 0 | 9 | 2 | 1 | 0 | 52 | 0 |
| jit | Bmi2 | 49 | 15 | 1 | 30 | 0 | 2 | 0 | 22 | 1 | 1 | 0 | 72 | 0 |
| aot | Bmi2 | 14 | 15 | 1 | 20 | 0 | 0 | 0 | 9 | 0 | 1 | 0 | 46 | 0 |

The shapes are those `tools/classify.py` names from the code around a row. A shape is not the classification: the
next section says, per shape, which source construct produces it and why that construct is public, and the section
after it quotes the rows that were read one by one.

## Why each shape is public

Every index, slice bound, loop bound and condition of the source in the closure, by kind:

- **Indices and slices.** `X25519`: `k[t >> 3]` by the ladder's counter. `Field51`, `Field26`: constant offsets into
  the 32-byte input and output. `Ntt`: `r[j]`, `r[j + length]`, `Zetas[k]`, `Zetas[64 + i]` by loop counters.
  `Poly`: `r[j]`, `message[j >> 3]`, `bytes[at]`, `stream[at]`, `r[count]` by loop counters (`count` advances by
  rejection on the public seed's stream). `MlKem768`: slices at constant offsets and at multiples of a loop counter;
  `k[i]`, `secret[i]`, `rejection[i]` by the loop counter. No element of the source is indexed by a scalar bit, a
  limb, a coefficient or the comparison result.
- **Loops.** Every loop is a counted loop with a constant or public bound (255 ladder steps; squaring counts 2, 5,
  10, 20, 50, 100; 256, 128, 64, 32, 8, 3; the transform's `length` and `start`), except `Poly.SampleNtt`'s
  rejection loop and the bit-packing loops of `Poly.Encode` and `Poly.Decode`, whose conditions are the public seed's
  stream and a bit count.
- **Conditions.** `d == 10` in `Poly.Compress` (a parameter that is the constant 10 or 4), `transposed` in
  `MlKem768.SampleMatrix`, `low < Q` and `high < Q` in `Poly.SampleNtt` (public), and `montgomery > Q / 2` in
  `Ntt.BuildZetas` (a constant table built once). The source's conditions on secret values are the carries
  `l < low ? 1UL : 0UL` of `Field51.MulAdd` and `Field51.AddShifted`, and the flag of `MlKem768.SelectSecret`; the
  next section shows both emitted without a jump.

| Shape | What it is | Why public |
|---|---|---|
| range | a jump to a throw block (`CORINFO_HELP_RNGCHKFAIL`, a `ThrowHelper` method, `ThrowIndexOutOfRangeException`) | the bounds check of one of the indices or slices above; each compares a loop counter or a constant with a span's length |
| cookie | `cmp qword ptr [rsp+N], <cookie>; je` before a fail-fast call | the stack-cookie check of a method with `stackalloc` |
| zeroing | `add rax, 48; jne` and its three `movdqa`/`movaps` stores through `[rsp+rax+N]` or `[rbp+rax+N]` | the prologue clearing the frame; `rax` counts frame bytes |
| probe | `add rcx, rsp; jb`, and the page-touching loop | the stack probe of a large `stackalloc` |
| patchpoint | `cmp dword ptr [rbp-N], 0; jg` next to `CORINFO_HELP_PATCHPOINT` | the Tier0 on-stack-replacement counter |
| static | `test byte ptr [...], 1; je` or `cmp qword ptr [rax-8], 0; jne` before a static-base helper | whether `Ntt`'s, `Shake128`'s or `Shake256`'s static constructor has run |
| back | a backward jump | a loop's back edge: one of the loops above |
| forward | a forward jump | a loop's entry test, or one of the public conditions above |
| element | a load or store through `[base+index*scale]` | one of the indices above; the index register holds a loop counter |
| div | `idiv` | `Ntt.BuildZetas`, `% Q` on the constant table's own values, at start-up |

## Rows read one by one

How far the reading by hand went (`classify.py --show back,forward,element,div,static --distinct`):

- For every unit of `units.txt`, every entry and every function of `X25519`, `Field51` and `Field26`, under the JIT
  with `BigMul` and under NativeAOT with `BigMul`: each `back`, `forward`, `element` and `div` row was read with the
  instruction before it.
- For the other functions of the closure (`MlKem768`'s helpers, `Ntt:Reduce`, `ToMontgomery`, `BuildZetas`,
  `Poly:Encode`, `Decode`, `ToPositive`, `SampleNtt`), for the forms `UInt128` and `Bmi2`, and for the callees pass:
  each jump that is not a register or frame slot compared with a constant was read with two instructions before it;
  the jumps that are such a comparison, and the element accesses, were counted by shape with register names left
  out, not read one at a time.
- `range`, `cookie`, `zeroing`, `probe`, `patchpoint` rows were recognised by the code around them (the block a
  jump lands on, the instructions a loop holds) and checked on samples of each.

The rows that are not a counter compared with a constant:

- `X25519:ScalarMult51`, `ScalarMult26` (JIT `Tier0-FullOpts`, NativeAOT): `movzx rcx, byte ptr [rdi+rcx]` after
  `sar ecx, 3; cmp ecx, 32; jae` reads the scalar byte `k[t >> 3]`; `rcx` is the ladder counter. `dec ebp; jns` is
  the ladder's 255 steps. The bit then goes `sarx`, `and r14, 1`, `xor rbx, r14` into `CSwap`: no jump.
- `Field51:Mul`, `Square`, `MulAdd`, `AddShifted` (every form, tier and compiler): the carry `l < low ? 1UL : 0UL`
  is `setb` followed by `movzx` or `add`, 24 or 25 times in `Mul` and 14 or 15 in `Square` once inlined, once each
  in the Tier0 helpers. The only jump of `Mul` and `Square` is the frame-clearing loop.
- `Field51:CSwap`, `Field26:CSwap`: `neg`, `and`, `xor`; no jump beyond the frame-clearing loop at Tier0.
- `Field51:FromBytes`, `ToBytes`, `Field26:FromBytes`, `ToBytes` (Tier1): `cmp edx, 8; jl` and `jb` are the length
  checks of the 8-byte reads and writes on slices of the 32-byte buffer.
- `Poly:Compress`: `cmp edx, 10; je` and `jne` test the parameter `d`; at Tier1 and under NativeAOT the loop is
  split in two on it.
- `MlKem768:SelectSecret` (all tiers, NativeAOT): `neg` makes the mask from the flag's byte; the loop is
  `cmp r10d, 32; jl` and its three `jae` are the bounds checks of `k[i]`, `secret[i]` and `rejection[i]`. No jump
  reads the flag.
- `Ntt:BarrettReduce`, `Ntt:MontgomeryReduce`: no row at any tier or compiler.
- `Ntt:Forward`, `Inverse` (Tier1, `Tier1-OSR`, NativeAOT): `cmp edi, esi; jg`, `cmp ebx, edx; jle`,
  `cmp eax, r12d; jg` compare `j` with `start + length`; `[r10+2*rdx+0x10]` and `[rcx+rax*2+10h]` read `Zetas[k]`.
- `MlKem768:KeyGen`, `Encrypt`: `add rcx, rsp; jb` is the overflow test of the stack probe.
- `MlKem768:SampleMatrix`: `test eax, eax; je`, `test dil, dil; jne`, `test sil, sil; jne` read `transposed`.
- `MlKem768:SampleNoise`, `Transform`, `EncodeVector`, `Decrypt`, `Poly:Encode`: counters against a span's length
  or a constant kept in a register (`cmp r13d, edi; jl`, `dec ebp; je`).
- `Poly:SampleNtt` (JIT `Tier0-FullOpts`, NativeAOT; read whole, row by row): `cmp eax, 0xD01; jge` and
  `cmp r8d, 0xD01; jge` are `low < Q` and `high < Q`; `cmp edx, 256; jge` is `count < N` and `cmp edx, 256; je`
  (`jne` under NativeAOT) is `count == N` after the loop; `cmp ecx, esi; jge` and `test esi, esi; jg` compare `at`
  with the stream's length; the three `movzx` loads are `stream[at]`, `stream[at + 1]`, `stream[at + 2]` and the
  two `mov word ptr` stores are `r[count]`. `cmp byte ptr [...], 0; je` before the hash call is
  `Shake128.IsSupported`, and it lands on the `PlatformNotSupportedException` throw. `Shake128.HashData` is inlined
  under both compilers. The whole function handles the public seed and its stream.
- `UInt128:op_UnsignedRightShift`, `op_RightShift` (`UInt128` form): `test r8b, 64; je` and `test r8d, r8d; je`
  branch on the shift amount, which is the constant 64 at every call site.
- `CryptographicOperations:FixedTimeEquals`: `cmp eax, dword ptr [len]; je` compares the two lengths and
  `cmp eax, dword ptr [len]; jl` is its loop; the accumulated difference feeds no jump.
- `Ntt:BuildZetas`: two `idiv` and its loops, on the constant table.

## Calls

**Read** in the listing: every function of the spike assembly a unit or an entry reaches (the helpers of `X25519`,
`Field51`, `Field26`, `Ntt`, `Poly` and `MlKem768`).

**Added** to `callees.txt` and read. Under the JIT these are read in the form the JIT emits under
`DOTNET_ReadyToRun=0`, not the precompiled bytes:

| Callee | Called from | What the reading found |
|---|---|---|
| `Math:BigMul` | `Field51:Wide` at Tier0, form `BigMul` | one `mulx`, no jump |
| `Math:<BigMul>g__SoftwareFallback\|48_0` | `Field51:Mul` (25), `Square` (15), `Mul121665` (5) under NativeAOT, every form | 37 instructions, four `imul`, no jump, division or indexed operand; read in the NativeAOT listing (the JIT never compiled it on this host) |
| `UInt128:op_Multiply` | `Field51:Wide` at Tier0 and `Field51:Mul`, `Square` at Tier1, form `UInt128` | one `mulx`, two `imul`, no jump |
| `UInt128:op_UnsignedRightShift`, `op_RightShift` | the same, and `Field51:Mul` (25), `Square` (15), `Mul121665` (5) under NativeAOT | two jumps on the shift amount, a constant |
| `UInt128:op_Implicit`, `op_Explicit` | `Field51:Wide` at Tier0, form `UInt128` | moves, no jump |
| `CryptographicOperations:FixedTimeEquals` | `MlKem768:Decaps` | a length comparison and a loop over the length; compiled `MinOpts` |
| `BinaryPrimitives:ReadUInt64LittleEndian`, `WriteUInt64LittleEndian`, `ReadUInt32LittleEndian` | the Tier0 code of `FromBytes`, `ToBytes` and `Poly:SampleCbd` | the length check and one load or store |

**Terminal**: named, not read further.

- Throw paths behind a public condition: `CORINFO_HELP_RNGCHKFAIL`, `CORINFO_HELP_THROW`, `RhpThrowEx`,
  `ThrowHelper:ThrowArgumentOutOfRangeException` (both overloads), `ThrowArgumentException_DestinationTooShort`,
  `ThrowHelpers:ThrowIndexOutOfRangeException`, `PlatformNotSupportedException:.ctor`; and the stack-cookie failure
  `CORINFO_HELP_FAIL_FAST`, `RhpFallbackFailFast`.
- Runtime helpers: `CORINFO_HELP_COUNTPROFILE32`, `CORINFO_HELP_PATCHPOINT` (Tier0 counters),
  `CORINFO_HELP_MEMZERO`, `CORINFO_HELP_GET_GCSTATIC_BASE`, `CORINFO_HELP_GET_NONGCSTATIC_BASE`,
  `__GetGCStaticBase_…_Ntt`, `__GetNonGCStaticBase_…_Shake128`, `__GetNonGCStaticBase_…_Shake256`,
  `CORINFO_HELP_ASSIGN_REF`, `CORINFO_HELP_NEWARR_1_VC`, `RhpNewArrayFast`, `CORINFO_HELP_NEWSFAST`, `RhpNewFast`.
- The platform's hashes, which spec §3.2 takes from the platform: `SHA3_256:HashData`, `SHA3_512:HashData`,
  `Shake256:HashData` and `HashProviderDispenser+OneShotHashProvider:HashDataUsingPseudoHandle`, which is what
  `Shake128.HashData` becomes once inlined into `Poly:SampleNtt`.
- **Not read**, on the ground that they move or clear bytes by a public length and decide nothing on content:
  `Span<T>` and `ReadOnlySpan<T>` `Slice`, `.ctor(ptr,int)`, `op_Implicit`, `CopyTo`, `Clear`;
  `SpanHelpers:Memmove`, `SpanHelpers:ClearWithoutReferences`; `CryptographicOperations:ZeroMemory`. They carry
  secret bytes, so the note's part 6 names them. The same holds for what the callees above call in their own
  unoptimised code (`Tier0`, `Instrumented Tier0`, `MinOpts`): `ReadOnlySpan<T>` `get_Item` and `get_Length`,
  `MemoryMarshal:Read` and `Write`, `UInt128:.ctor`; an index or a length is their only condition.

## Inlined units

- JIT, every tier: `Poly:Decompress` has no code of its own. It landed in `MlKem768:Decrypt` (`Tier0-FullOpts`), its
  only caller, whose listing holds no call to it.
- NativeAOT: `Ntt:BarrettReduce` has no code of its own. It landed in its two callers, `Ntt:Inverse` and
  `Ntt:Reduce`.
- JIT: every other unit has a listing of its own at an optimised tier (units listed at `Tier0` and
  `Instrumented Tier0` only: none).
- Under the forms `UInt128` and `Bmi2` every `Field51` unit and `X25519:LadderStep51` has code of its own.

## The wide product, per form and compiler

Counted in `Field51:Mul` (25 products):

| Form | JIT Tier0 | JIT Tier1 | NativeAOT, default instruction set |
|---|---|---|---|
| `BigMul` | a call to `Math.BigMul` per product (itself one `mulx`) | 25 `mulx`, inline | 25 calls to `Math.BigMul`'s software fallback |
| `UInt128` | six calls per product (`op_Implicit` twice, `op_Multiply`, the shift, `op_Explicit` twice) | 17 `mulx` inline and 17 calls (`op_Multiply`, `op_UnsignedRightShift`) | 25 calls to the software fallback and 25 to `op_UnsignedRightShift` |
| `Bmi2` | one `mulx`, inline in `Field51:Wide` | 25 `mulx`, inline | 25 calls to the software fallback: `Bmi2.X64.IsSupported` is false at compile time, so the form is `BigMul` |

No form is one multiply instruction under NativeAOT's default instruction set; that is a cost finding, not a
constant-time one. `Field26:Mul` is 114 `imul` and no call under both compilers.

## Every function

One line per function listing. A function with no row has no conditional jump, division or indexed operand.

| Listing | Form | Function | Tier | Rows by shape (all public) |
|---|---|---|---|---|
| jit | BigMul | `X25519:ScalarMult51` | Tier0-FullOpts | range 1, cookie 1, zeroing 3, back 3, element 1 |
| jit | BigMul | `X25519:Clamp` | Tier0 | range 3 |
| jit | BigMul | `Field51:FromBytes` | Tier0 | none |
| jit | BigMul | `Field51:CSwap` | Tier0 | none |
| jit | BigMul | `X25519:LadderStep51` | Tier0 | zeroing 3, back 1 |
| jit | BigMul | `Field51:Add` | Tier0 | none |
| jit | BigMul | `Field51:Square` | Tier0 | none |
| jit | BigMul | `Field51:MulAdd` | Tier0 | none |
| jit | BigMul | `Field51:Wide` | Tier0 | none |
| jit | BigMul | `Field51:Carry` | Tier0 | none |
| jit | BigMul | `Field51:AddShifted` | Tier0 | none |
| jit | BigMul | `Field51:Sub` | Tier0 | none |
| jit | BigMul | `Field51:Mul` | Tier0 | zeroing 3, back 1 |
| jit | BigMul | `Field51:Mul121665` | Tier0 | none |
| jit | BigMul | `Field51:Pow250` | Tier0 | zeroing 3, back 1 |
| jit | BigMul | `Field51:SquareTimes` | Instrumented Tier0 | patchpoint 2, back 2 |
| jit | BigMul | `Field51:ToBytes` | Tier0 | none |
| jit | BigMul | `Field51:CarryFold` | Tier0 | none |
| jit | BigMul | `Field51:MulAdd` | Instrumented Tier0 | none |
| jit | BigMul | `Field51:Wide` | Instrumented Tier0 | none |
| jit | BigMul | `Field51:AddShifted` | Instrumented Tier0 | none |
| jit | BigMul | `Field51:Carry` | Instrumented Tier0 | none |
| jit | BigMul | `Field51:Mul` | Instrumented Tier0 | zeroing 3, back 1 |
| jit | BigMul | `Field51:Square` | Instrumented Tier0 | none |
| jit | BigMul | `Field51:Sub` | Instrumented Tier0 | none |
| jit | BigMul | `Field51:Add` | Instrumented Tier0 | none |
| jit | BigMul | `Field51:CSwap` | Instrumented Tier0 | none |
| jit | BigMul | `X25519:LadderStep51` | Instrumented Tier0 | zeroing 3, back 1 |
| jit | BigMul | `Field51:Mul121665` | Instrumented Tier0 | none |
| jit | BigMul | `Field51:MulAdd` | Tier1 | none |
| jit | BigMul | `Field51:Wide` | Tier1 | none |
| jit | BigMul | `Field51:CarryFold` | Instrumented Tier0 | none |
| jit | BigMul | `X25519:Clamp` | Instrumented Tier0 | range 3 |
| jit | BigMul | `Field51:FromBytes` | Instrumented Tier0 | none |
| jit | BigMul | `Field51:Pow250` | Instrumented Tier0 | zeroing 3, back 1 |
| jit | BigMul | `Field51:ToBytes` | Instrumented Tier0 | none |
| jit | BigMul | `Field51:AddShifted` | Tier1 | none |
| jit | BigMul | `Field51:Carry` | Tier1 | none |
| jit | BigMul | `Field51:Mul` | Tier1 | zeroing 3, back 1 |
| jit | BigMul | `Field51:Square` | Tier1 | none |
| jit | BigMul | `Field51:Sub` | Tier1 | none |
| jit | BigMul | `Field51:Add` | Tier1 | none |
| jit | BigMul | `Field51:CSwap` | Tier1 | none |
| jit | BigMul | `X25519:LadderStep51` | Tier1 | zeroing 3, back 1 |
| jit | BigMul | `Field51:Mul121665` | Tier1 | none |
| jit | BigMul | `Field51:SquareTimes` | Tier1 | back 1, forward 1 |
| jit | BigMul | `Field51:CarryFold` | Tier1 | none |
| jit | BigMul | `X25519:Clamp` | Tier1 | range 2 |
| jit | BigMul | `Field51:FromBytes` | Tier1 | range 8 |
| jit | BigMul | `Field51:Pow250` | Tier1 | zeroing 3, back 8 |
| jit | BigMul | `Field51:ToBytes` | Tier1 | range 6 |
| jit | BigMul | `X25519:ScalarMult26` | Tier0-FullOpts | range 1, cookie 1, zeroing 3, back 2, element 1 |
| jit | BigMul | `Field26:FromBytes` | Tier0 | zeroing 3, back 1 |
| jit | BigMul | `Field26:CSwap` | Tier0 | zeroing 3, back 1 |
| jit | BigMul | `X25519:LadderStep26` | Tier0 | zeroing 3, back 1 |
| jit | BigMul | `Field26:Add` | Tier0 | none |
| jit | BigMul | `Field26:Square` | Tier0 | zeroing 3, back 1 |
| jit | BigMul | `Field26:Carry` | Tier0 | none |
| jit | BigMul | `Field26:Sub` | Tier0 | none |
| jit | BigMul | `Field26:Mul` | Tier0 | zeroing 3, back 1 |
| jit | BigMul | `Field26:Mul121665` | Tier0 | none |
| jit | BigMul | `Field26:Invert` | Tier0 | zeroing 3, back 1 |
| jit | BigMul | `Field26:SquareTimes` | Instrumented Tier0 | patchpoint 2, back 2 |
| jit | BigMul | `Field26:ToBytes` | Tier0 | zeroing 3, back 1 |
| jit | BigMul | `Field26:CarryFold` | Tier0 | none |
| jit | BigMul | `Field26:Carry` | Instrumented Tier0 | none |
| jit | BigMul | `Field26:Mul` | Instrumented Tier0 | zeroing 3, back 1 |
| jit | BigMul | `Field26:Square` | Instrumented Tier0 | zeroing 3, back 1 |
| jit | BigMul | `Field26:Sub` | Instrumented Tier0 | none |
| jit | BigMul | `Field26:Add` | Instrumented Tier0 | none |
| jit | BigMul | `Field26:CSwap` | Instrumented Tier0 | zeroing 3, back 1 |
| jit | BigMul | `X25519:LadderStep26` | Instrumented Tier0 | zeroing 3, back 1 |
| jit | BigMul | `Field26:Mul121665` | Instrumented Tier0 | none |
| jit | BigMul | `Field26:Carry` | Tier1 | none |
| jit | BigMul | `Field26:Mul` | Tier1 | none |
| jit | BigMul | `Field26:CarryFold` | Instrumented Tier0 | none |
| jit | BigMul | `Field26:Square` | Tier1 | none |
| jit | BigMul | `Field26:Sub` | Tier1 | none |
| jit | BigMul | `Field26:Add` | Tier1 | none |
| jit | BigMul | `Field26:CSwap` | Tier1 | none |
| jit | BigMul | `X25519:LadderStep26` | Tier1 | zeroing 3, back 1 |
| jit | BigMul | `Field26:Mul121665` | Tier1 | none |
| jit | BigMul | `Field26:FromBytes` | Instrumented Tier0 | zeroing 3, back 1 |
| jit | BigMul | `Field26:Invert` | Instrumented Tier0 | zeroing 3, back 1 |
| jit | BigMul | `Field26:SquareTimes` | Tier1 | back 1, forward 1 |
| jit | BigMul | `Field26:ToBytes` | Instrumented Tier0 | zeroing 3, back 1 |
| jit | BigMul | `Field26:CarryFold` | Tier1 | none |
| jit | BigMul | `Field26:FromBytes` | Tier1 | range 8 |
| jit | BigMul | `Field26:Invert` | Tier1 | zeroing 3, back 9 |
| jit | BigMul | `Field26:ToBytes` | Tier1 | range 6 |
| jit | BigMul | `MlKem768:KeyGen` | Tier0-FullOpts | range 10, cookie 1, probe 1, back 2, forward 1, element 2 |
| jit | BigMul | `MlKem768:SampleMatrix` | Instrumented Tier0 | patchpoint 4, back 4, forward 2 |
| jit | BigMul | `Poly:SampleNtt` | Tier0-FullOpts | range 6, cookie 1, static 1, back 3, forward 6, element 5 |
| jit | BigMul | `MlKem768:SampleNoise` | Tier0-FullOpts | range 2, cookie 1, static 1, back 1, forward 2 |
| jit | BigMul | `Poly:SampleCbd` | Instrumented Tier0 | range 2, patchpoint 4, back 4, element 2 |
| jit | BigMul | `MlKem768:Transform` | Instrumented Tier0 | patchpoint 2, back 2 |
| jit | BigMul | `Ntt:Forward` | Instrumented Tier0 | range 12, patchpoint 6, back 6, element 10 |
| jit | BigMul | `Ntt:.cctor` | Tier0 | none |
| jit | BigMul | `Ntt:BuildZetas` | Instrumented Tier0 | range 1, patchpoint 3, back 3, forward 1, div 2 |
| jit | BigMul | `Ntt:MontgomeryReduce` | Tier0 | none |
| jit | BigMul | `Ntt:Reduce` | Instrumented Tier0 | range 4, patchpoint 2, back 2, element 2 |
| jit | BigMul | `Ntt:BarrettReduce` | Tier0 | none |
| jit | BigMul | `MlKem768:InnerProduct` | Instrumented Tier0 | patchpoint 2, back 2 |
| jit | BigMul | `Ntt:BaseMul` | Instrumented Tier0 | range 14, zeroing 6, patchpoint 2, back 4 |
| jit | BigMul | `Ntt:BaseMul` | Tier0 | range 12 |
| jit | BigMul | `Ntt:ToMontgomery` | Instrumented Tier0 | range 4, patchpoint 2, back 2, element 2 |
| jit | BigMul | `MlKem768:EncodeVector` | Instrumented Tier0 | patchpoint 2, back 2 |
| jit | BigMul | `MlKem768:Row` | Tier0 | none |
| jit | BigMul | `Poly:ToPositive` | Instrumented Tier0 | range 6, patchpoint 2, back 2, element 6 |
| jit | BigMul | `Poly:Encode` | Instrumented Tier0 | range 4, patchpoint 4, back 4, element 4 |
| jit | BigMul | `Ntt:Forward` | Tier1-OSR | range 6, back 5, forward 3, element 10 |
| jit | BigMul | `Ntt:MontgomeryReduce` | Instrumented Tier0 | none |
| jit | BigMul | `Ntt:BarrettReduce` | Instrumented Tier0 | none |
| jit | BigMul | `MlKem768:Row` | Instrumented Tier0 | none |
| jit | BigMul | `Ntt:MontgomeryReduce` | Tier1 | none |
| jit | BigMul | `Ntt:BarrettReduce` | Tier1 | none |
| jit | BigMul | `Ntt:BaseMul` | Tier1 | range 10, back 1, element 1 |
| jit | BigMul | `Ntt:Reduce` | Tier1 | range 1, back 2, forward 1, element 2 |
| jit | BigMul | `MlKem768:Row` | Tier1 | range 1 |
| jit | BigMul | `Poly:SampleCbd` | Tier1 | range 2, back 2, forward 1, element 1 |
| jit | BigMul | `Ntt:Forward` | Tier1 | range 3, back 3, forward 1, element 5 |
| jit | BigMul | `Poly:ToPositive` | Tier1 | range 1, back 2, forward 1, element 4 |
| jit | BigMul | `Poly:Encode` | Tier1 | range 2, back 2, forward 1, element 2 |
| jit | BigMul | `MlKem768:InnerProduct` | Tier1 | range 7, back 4, forward 1, element 3 |
| jit | BigMul | `Ntt:ToMontgomery` | Tier1 | range 1, back 2, forward 1, element 2 |
| jit | BigMul | `MlKem768:Transform` | Tier1 | range 4, back 5, forward 2, element 6 |
| jit | BigMul | `MlKem768:EncodeVector` | Tier1 | range 4, back 3, forward 2, element 4 |
| jit | BigMul | `MlKem768:SampleMatrix` | Tier1 | range 1, back 2, forward 2 |
| jit | BigMul | `MlKem768:Encaps` | Tier0 | cookie 1, zeroing 3, back 1 |
| jit | BigMul | `MlKem768:Encrypt` | Tier0-FullOpts | range 9, cookie 1, probe 1, back 5, forward 5, element 6 |
| jit | BigMul | `Ntt:Inverse` | Instrumented Tier0 | range 16, patchpoint 8, back 8, element 8 |
| jit | BigMul | `Poly:Compress` | Instrumented Tier0 | range 6, patchpoint 2, back 2, forward 2, element 4 |
| jit | BigMul | `Poly:FromMessage` | Instrumented Tier0 | range 4, patchpoint 2, back 2, element 4 |
| jit | BigMul | `MlKem768:Add` | Instrumented Tier0 | range 6, patchpoint 2, back 2, element 6 |
| jit | BigMul | `Ntt:Inverse` | Tier1-OSR | range 8, back 6, forward 6, element 12 |
| jit | BigMul | `MlKem768:Encaps` | Instrumented Tier0 | cookie 1, zeroing 3, back 1 |
| jit | BigMul | `Ntt:Inverse` | Tier1 | range 4, back 5, forward 2, element 6 |
| jit | BigMul | `Poly:Compress` | Tier1 | range 1, back 2, forward 3, element 2 |
| jit | BigMul | `MlKem768:Add` | Tier1 | range 3, back 2, forward 1, element 4 |
| jit | BigMul | `MlKem768:Encaps` | Tier1 | range 2, cookie 1 |
| jit | BigMul | `Poly:FromMessage` | Tier1 | range 2, back 1, element 2 |
| jit | BigMul | `MlKem768:Decaps` | Tier0 | cookie 1, zeroing 3, back 1 |
| jit | BigMul | `MlKem768:Decrypt` | Tier0-FullOpts | range 7, cookie 1, back 8, forward 5, element 13 |
| jit | BigMul | `Poly:ToMessage` | Instrumented Tier0 | range 6, patchpoint 2, back 2, element 4 |
| jit | BigMul | `MlKem768:SelectSecret` | Instrumented Tier0 | range 6, patchpoint 2, back 2, element 6 |
| jit | BigMul | `MlKem768:Decaps` | Instrumented Tier0 | cookie 1, zeroing 3, back 1 |
| jit | BigMul | `MlKem768:SelectSecret` | Tier1 | range 3, back 1, element 3 |
| jit | BigMul | `MlKem768:Decaps` | Tier1 | range 5, cookie 1, back 2, forward 1, element 6 |
| jit | BigMul | `Poly:ToMessage` | Tier1 | range 4, back 2, forward 1, element 2 |
| jit callees pass | BigMul | `BinaryPrimitives:ReadUInt64LittleEndian` | Tier0 | none |
| jit callees pass | BigMul | `Math:BigMul` | Tier0 | none |
| jit callees pass | BigMul | `BinaryPrimitives:WriteUInt64LittleEndian` | Tier0 | none |
| jit callees pass | BigMul | `Math:BigMul` | Instrumented Tier0 | none |
| jit callees pass | BigMul | `Math:BigMul` | Tier1 | none |
| jit callees pass | BigMul | `BinaryPrimitives:ReadUInt64LittleEndian` | Instrumented Tier0 | none |
| jit callees pass | BigMul | `BinaryPrimitives:WriteUInt64LittleEndian` | Instrumented Tier0 | none |
| jit callees pass | BigMul | `BinaryPrimitives:ReadUInt64LittleEndian` | Tier1 | range 1 |
| jit callees pass | BigMul | `BinaryPrimitives:WriteUInt64LittleEndian` | Tier1 | range 1 |
| jit callees pass | BigMul | `BinaryPrimitives:ReadUInt32LittleEndian` | Tier0 | none |
| jit callees pass | BigMul | `BinaryPrimitives:ReadUInt32LittleEndian` | Instrumented Tier0 | none |
| jit callees pass | BigMul | `BinaryPrimitives:ReadUInt32LittleEndian` | Tier1 | range 1 |
| jit callees pass | BigMul | `CryptographicOperations:FixedTimeEquals` | MinOpts | back 1, forward 1 |
| aot | BigMul | `S_P_CoreLib_System_Math___BigMul_g__SoftwareFallback_48_0` | - | none |
| aot | BigMul | `System_Security_Cryptography_System_Security_Cryptography_CryptographicOperations__FixedTimeEquals` | - | back 1, forward 1 |
| aot | BigMul | `MlKem768:KeyGen` | - | range 10, cookie 1, probe 1, back 1, forward 1 |
| aot | BigMul | `MlKem768:Encaps` | - | range 2, cookie 1 |
| aot | BigMul | `MlKem768:Decaps` | - | range 5, cookie 1, zeroing 4, static 1 |
| aot | BigMul | `MlKem768:SelectSecret` | - | range 3, back 1, element 3 |
| aot | BigMul | `MlKem768:Encrypt` | - | range 7, cookie 1, probe 1, back 2, forward 1 |
| aot | BigMul | `MlKem768:Decrypt` | - | range 4, cookie 1, back 2, element 3 |
| aot | BigMul | `MlKem768:SampleMatrix` | - | range 1, back 2, forward 2 |
| aot | BigMul | `MlKem768:SampleNoise` | - | range 3, cookie 1, static 1, back 1, forward 1 |
| aot | BigMul | `MlKem768:Transform` | - | range 1, back 1, forward 1 |
| aot | BigMul | `MlKem768:InnerProduct` | - | range 2, back 1 |
| aot | BigMul | `MlKem768:Add` | - | range 3, back 2, forward 1, element 5 |
| aot | BigMul | `MlKem768:EncodeVector` | - | range 3, back 1 |
| aot | BigMul | `Ntt:MontgomeryReduce` | - | none |
| aot | BigMul | `Ntt:Forward` | - | range 3, static 1, back 3, forward 1, element 5 |
| aot | BigMul | `Ntt:Inverse` | - | range 4, static 1, back 5, forward 2, element 9 |
| aot | BigMul | `Ntt:BaseMul` | - | range 7, static 1, back 1, element 1 |
| aot | BigMul | `Ntt:ToMontgomery` | - | range 1, back 2, forward 1, element 4 |
| aot | BigMul | `Ntt:Reduce` | - | range 1, back 2, forward 1, element 2 |
| aot | BigMul | `Ntt:BaseMul_0` | - | range 4 |
| aot | BigMul | `Poly:Compress` | - | range 1, back 3, forward 2, element 2 |
| aot | BigMul | `Poly:Decompress` | - | range 1, back 2, forward 1, element 4 |
| aot | BigMul | `Poly:FromMessage` | - | range 2, back 1, element 2 |
| aot | BigMul | `Poly:ToMessage` | - | range 4, back 2, forward 1, element 2 |
| aot | BigMul | `Poly:SampleCbd` | - | range 3, back 2, element 1 |
| aot | BigMul | `Poly:SampleNtt` | - | range 7, cookie 1, static 2, back 3, forward 4, element 5 |
| aot | BigMul | `Poly:ToPositive` | - | range 1, back 2, forward 1, element 4 |
| aot | BigMul | `Poly:Encode` | - | range 2, back 2, forward 1, element 2 |
| aot | BigMul | `Poly:Decode` | - | range 2, back 1, forward 2, element 2 |
| aot | BigMul | `Field26:get_One` | - | none |
| aot | BigMul | `Field26:Add` | - | none |
| aot | BigMul | `Field26:Sub` | - | none |
| aot | BigMul | `Field26:Mul` | - | none |
| aot | BigMul | `Field26:Square` | - | none |
| aot | BigMul | `Field26:Mul121665` | - | none |
| aot | BigMul | `Field26:Invert` | - | zeroing 4, back 8 |
| aot | BigMul | `Field26:CSwap` | - | none |
| aot | BigMul | `Field26:FromBytes` | - | range 8 |
| aot | BigMul | `Field26:ToBytes` | - | range 6 |
| aot | BigMul | `Field51:get_One` | - | none |
| aot | BigMul | `Field51:Add` | - | none |
| aot | BigMul | `Field51:Sub` | - | none |
| aot | BigMul | `Field51:Mul` | - | zeroing 4 |
| aot | BigMul | `Field51:Square` | - | zeroing 4 |
| aot | BigMul | `Field51:Mul121665` | - | none |
| aot | BigMul | `Field51:Invert` | - | back 1 |
| aot | BigMul | `Field51:CSwap` | - | none |
| aot | BigMul | `Field51:FromBytes` | - | range 8 |
| aot | BigMul | `Field51:ToBytes` | - | range 6 |
| aot | BigMul | `Field51:Pow250` | - | zeroing 4, back 7 |
| aot | BigMul | `X25519:ScalarMult51` | - | range 1, cookie 1, zeroing 4, back 1, element 1 |
| aot | BigMul | `X25519:ScalarMult26` | - | range 1, cookie 1, zeroing 4, back 1, element 1 |
| aot | BigMul | `X25519:LadderStep51` | - | zeroing 4 |
| aot | BigMul | `X25519:LadderStep26` | - | zeroing 4 |
| aot | BigMul | `X25519:Clamp` | - | range 2 |
| jit | UInt128 | `X25519:ScalarMult51` | Tier0-FullOpts | range 1, cookie 1, zeroing 3, back 3, element 1 |
| jit | UInt128 | `Field51:FromBytes` | Tier0 | none |
| jit | UInt128 | `Field51:CSwap` | Tier0 | none |
| jit | UInt128 | `X25519:LadderStep51` | Tier0 | zeroing 3, back 1 |
| jit | UInt128 | `Field51:Add` | Tier0 | none |
| jit | UInt128 | `Field51:Square` | Tier0 | none |
| jit | UInt128 | `Field51:MulAdd` | Tier0 | none |
| jit | UInt128 | `Field51:Wide` | Tier0 | none |
| jit | UInt128 | `Field51:Carry` | Tier0 | none |
| jit | UInt128 | `Field51:AddShifted` | Tier0 | none |
| jit | UInt128 | `Field51:Sub` | Tier0 | none |
| jit | UInt128 | `Field51:Mul` | Tier0 | zeroing 3, back 1 |
| jit | UInt128 | `Field51:Mul121665` | Tier0 | none |
| jit | UInt128 | `Field51:Pow250` | Tier0 | zeroing 3, back 1 |
| jit | UInt128 | `Field51:SquareTimes` | Instrumented Tier0 | patchpoint 2, back 2 |
| jit | UInt128 | `Field51:ToBytes` | Tier0 | none |
| jit | UInt128 | `Field51:CarryFold` | Tier0 | none |
| jit | UInt128 | `Field51:MulAdd` | Instrumented Tier0 | none |
| jit | UInt128 | `Field51:Wide` | Instrumented Tier0 | none |
| jit | UInt128 | `Field51:AddShifted` | Instrumented Tier0 | none |
| jit | UInt128 | `Field51:Carry` | Instrumented Tier0 | none |
| jit | UInt128 | `Field51:Mul` | Instrumented Tier0 | zeroing 3, back 1 |
| jit | UInt128 | `Field51:Square` | Instrumented Tier0 | none |
| jit | UInt128 | `Field51:Sub` | Instrumented Tier0 | none |
| jit | UInt128 | `Field51:Add` | Instrumented Tier0 | none |
| jit | UInt128 | `Field51:CSwap` | Instrumented Tier0 | none |
| jit | UInt128 | `X25519:LadderStep51` | Instrumented Tier0 | zeroing 3, back 1 |
| jit | UInt128 | `Field51:Mul121665` | Instrumented Tier0 | none |
| jit | UInt128 | `Field51:MulAdd` | Tier1 | none |
| jit | UInt128 | `Field51:Wide` | Tier1 | none |
| jit | UInt128 | `Field51:AddShifted` | Tier1 | none |
| jit | UInt128 | `Field51:Carry` | Tier1 | none |
| jit | UInt128 | `Field51:Mul` | Tier1 | zeroing 3, back 1 |
| jit | UInt128 | `Field51:Square` | Tier1 | none |
| jit | UInt128 | `Field51:Sub` | Tier1 | none |
| jit | UInt128 | `Field51:Add` | Tier1 | none |
| jit | UInt128 | `Field51:CarryFold` | Instrumented Tier0 | none |
| jit | UInt128 | `Field51:FromBytes` | Instrumented Tier0 | none |
| jit | UInt128 | `Field51:Pow250` | Instrumented Tier0 | zeroing 3, back 1 |
| jit | UInt128 | `Field51:ToBytes` | Instrumented Tier0 | none |
| jit | UInt128 | `Field51:CSwap` | Tier1 | none |
| jit | UInt128 | `X25519:LadderStep51` | Tier1 | zeroing 3, back 1 |
| jit | UInt128 | `Field51:Mul121665` | Tier1 | none |
| jit | UInt128 | `Field51:SquareTimes` | Tier1 | back 1, forward 1 |
| jit | UInt128 | `Field51:CarryFold` | Tier1 | none |
| jit | UInt128 | `Field51:FromBytes` | Tier1 | range 8 |
| jit | UInt128 | `Field51:Pow250` | Tier1 | zeroing 3, back 8 |
| jit | UInt128 | `Field51:ToBytes` | Tier1 | range 6 |
| jit callees pass | UInt128 | `UInt128:op_Implicit` | Tier0 | none |
| jit callees pass | UInt128 | `UInt128:op_Multiply` | Tier0 | none |
| jit callees pass | UInt128 | `Math:BigMul` | Tier0 | none |
| jit callees pass | UInt128 | `UInt128:op_RightShift` | Tier0 | none |
| jit callees pass | UInt128 | `UInt128:op_UnsignedRightShift` | Tier0 | forward 2 |
| jit callees pass | UInt128 | `UInt128:op_Explicit` | Tier0 | none |
| jit callees pass | UInt128 | `UInt128:op_Implicit` | Instrumented Tier0 | none |
| jit callees pass | UInt128 | `UInt128:op_Explicit` | Instrumented Tier0 | none |
| jit callees pass | UInt128 | `UInt128:op_Multiply` | Instrumented Tier0 | none |
| jit callees pass | UInt128 | `Math:BigMul` | Instrumented Tier0 | none |
| jit callees pass | UInt128 | `UInt128:op_RightShift` | Instrumented Tier0 | none |
| jit callees pass | UInt128 | `UInt128:op_UnsignedRightShift` | Instrumented Tier0 | forward 2 |
| jit callees pass | UInt128 | `UInt128:op_Implicit` | Tier1 | none |
| jit callees pass | UInt128 | `UInt128:op_Explicit` | Tier1 | none |
| jit callees pass | UInt128 | `UInt128:op_Multiply` | Tier1 | none |
| jit callees pass | UInt128 | `Math:BigMul` | Tier1 | none |
| jit callees pass | UInt128 | `UInt128:op_RightShift` | Tier1 | forward 2 |
| jit callees pass | UInt128 | `UInt128:op_UnsignedRightShift` | Tier1 | forward 2 |
| aot | UInt128 | `S_P_CoreLib_System_Math___BigMul_g__SoftwareFallback_48_0` | - | none |
| aot | UInt128 | `S_P_CoreLib_System_UInt128__op_UnsignedRightShift` | - | forward 2 |
| aot | UInt128 | `Field51:get_One` | - | none |
| aot | UInt128 | `Field51:Add` | - | none |
| aot | UInt128 | `Field51:Sub` | - | none |
| aot | UInt128 | `Field51:Mul` | - | zeroing 4 |
| aot | UInt128 | `Field51:Square` | - | zeroing 4 |
| aot | UInt128 | `Field51:Mul121665` | - | zeroing 4 |
| aot | UInt128 | `Field51:Invert` | - | back 1 |
| aot | UInt128 | `Field51:CSwap` | - | none |
| aot | UInt128 | `Field51:FromBytes` | - | range 8 |
| aot | UInt128 | `Field51:ToBytes` | - | range 6 |
| aot | UInt128 | `Field51:Pow250` | - | zeroing 4, back 7 |
| aot | UInt128 | `X25519:ScalarMult51` | - | range 1, cookie 1, zeroing 4, back 1, element 1 |
| aot | UInt128 | `X25519:LadderStep51` | - | zeroing 4 |
| jit | Bmi2 | `X25519:ScalarMult51` | Tier0-FullOpts | range 1, cookie 1, zeroing 3, back 3, element 1 |
| jit | Bmi2 | `Field51:FromBytes` | Tier0 | none |
| jit | Bmi2 | `Field51:CSwap` | Tier0 | none |
| jit | Bmi2 | `X25519:LadderStep51` | Tier0 | zeroing 3, back 1 |
| jit | Bmi2 | `Field51:Add` | Tier0 | none |
| jit | Bmi2 | `Field51:Square` | Tier0 | none |
| jit | Bmi2 | `Field51:MulAdd` | Tier0 | none |
| jit | Bmi2 | `Field51:Wide` | Tier0 | none |
| jit | Bmi2 | `Field51:Carry` | Tier0 | none |
| jit | Bmi2 | `Field51:AddShifted` | Tier0 | none |
| jit | Bmi2 | `Field51:Sub` | Tier0 | none |
| jit | Bmi2 | `Field51:Mul` | Tier0 | zeroing 3, back 1 |
| jit | Bmi2 | `Field51:Mul121665` | Tier0 | none |
| jit | Bmi2 | `Field51:Pow250` | Tier0 | zeroing 3, back 1 |
| jit | Bmi2 | `Field51:SquareTimes` | Instrumented Tier0 | patchpoint 2, back 2 |
| jit | Bmi2 | `Field51:ToBytes` | Tier0 | none |
| jit | Bmi2 | `Field51:CarryFold` | Tier0 | none |
| jit | Bmi2 | `Field51:MulAdd` | Instrumented Tier0 | none |
| jit | Bmi2 | `Field51:Wide` | Instrumented Tier0 | none |
| jit | Bmi2 | `Field51:AddShifted` | Instrumented Tier0 | none |
| jit | Bmi2 | `Field51:Carry` | Instrumented Tier0 | none |
| jit | Bmi2 | `Field51:Mul` | Instrumented Tier0 | zeroing 3, back 1 |
| jit | Bmi2 | `Field51:Square` | Instrumented Tier0 | none |
| jit | Bmi2 | `Field51:Sub` | Instrumented Tier0 | none |
| jit | Bmi2 | `Field51:Add` | Instrumented Tier0 | none |
| jit | Bmi2 | `Field51:CSwap` | Instrumented Tier0 | none |
| jit | Bmi2 | `X25519:LadderStep51` | Instrumented Tier0 | zeroing 3, back 1 |
| jit | Bmi2 | `Field51:Mul121665` | Instrumented Tier0 | none |
| jit | Bmi2 | `Field51:MulAdd` | Tier1 | none |
| jit | Bmi2 | `Field51:CarryFold` | Instrumented Tier0 | none |
| jit | Bmi2 | `Field51:FromBytes` | Instrumented Tier0 | none |
| jit | Bmi2 | `Field51:Pow250` | Instrumented Tier0 | zeroing 3, back 1 |
| jit | Bmi2 | `Field51:ToBytes` | Instrumented Tier0 | none |
| jit | Bmi2 | `Field51:Wide` | Tier1 | none |
| jit | Bmi2 | `Field51:AddShifted` | Tier1 | none |
| jit | Bmi2 | `Field51:Carry` | Tier1 | none |
| jit | Bmi2 | `Field51:Mul` | Tier1 | zeroing 3, back 1 |
| jit | Bmi2 | `Field51:Square` | Tier1 | none |
| jit | Bmi2 | `Field51:Sub` | Tier1 | none |
| jit | Bmi2 | `Field51:Add` | Tier1 | none |
| jit | Bmi2 | `Field51:CSwap` | Tier1 | none |
| jit | Bmi2 | `X25519:LadderStep51` | Tier1 | zeroing 3, back 1 |
| jit | Bmi2 | `Field51:Mul121665` | Tier1 | none |
| jit | Bmi2 | `Field51:SquareTimes` | Tier1 | back 1, forward 1 |
| jit | Bmi2 | `Field51:CarryFold` | Tier1 | none |
| jit | Bmi2 | `Field51:FromBytes` | Tier1 | range 8 |
| jit | Bmi2 | `Field51:Pow250` | Tier1 | zeroing 3, back 8 |
| jit | Bmi2 | `Field51:ToBytes` | Tier1 | range 6 |
| aot | Bmi2 | `S_P_CoreLib_System_Math___BigMul_g__SoftwareFallback_48_0` | - | none |
| aot | Bmi2 | `Field51:get_One` | - | none |
| aot | Bmi2 | `Field51:Add` | - | none |
| aot | Bmi2 | `Field51:Sub` | - | none |
| aot | Bmi2 | `Field51:Mul` | - | zeroing 4 |
| aot | Bmi2 | `Field51:Square` | - | zeroing 4 |
| aot | Bmi2 | `Field51:Mul121665` | - | none |
| aot | Bmi2 | `Field51:Invert` | - | back 1 |
| aot | Bmi2 | `Field51:CSwap` | - | none |
| aot | Bmi2 | `Field51:FromBytes` | - | range 8 |
| aot | Bmi2 | `Field51:ToBytes` | - | range 6 |
| aot | Bmi2 | `Field51:Pow250` | - | zeroing 4, back 7 |
| aot | Bmi2 | `X25519:ScalarMult51` | - | range 1, cookie 1, zeroing 4, back 1, element 1 |
| aot | Bmi2 | `X25519:LadderStep51` | - | zeroing 4 |
