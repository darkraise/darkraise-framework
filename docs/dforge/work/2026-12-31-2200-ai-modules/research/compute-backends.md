# Compute backends: managed SIMD on the CPU, Vulkan compute on the GPU

Read and measured on 2026-12-31. Marks: **[M]** measured on this host, **[D]** read in documentation or source on that
date, **[I]** inference. Unknown is written as Unknown.

Prototypes (kept, but `/tmp` is a RAM disk and does not survive a reboot), under
`/tmp/claude-0/-root-darkraise-framework/25903136-1a1a-488e-8aa3-5a9cfa999a59/scratchpad/compute-backends/`:

| Folder | Holds |
|---|---|
| `cpu2/Program.cs` | Q4_K kernels (row dot, 16-row packed), chunk-claiming pool, prefill and out-of-cache runs. Reuse this one |
| `cpu/Program.cs` | f32 dot and GEMM, f16 conversion, exp, softmax, RMS norm, RoPE, `Parallel.For` latency, mmap. Its pool is flawed (2.6) |
| `vulkan/Program.cs`, `matvec_q4k.comp` | Vulkan 1.3 device from C#, one Q4_K matrix-vector shader checked against C# |
| `vulkaninfo.txt`, `lvpinfo.txt` | full reports of the RTX 2060 and of lavapipe |
| `root/usr/bin`, `icd/`, `layer/` | glslang, spirv-tools, lavapipe and validation layer unpacked from Debian packages, not installed |
| `dl/llama.cpp` | sources at commit `e805ea6e42`; `llamabin/` is the official binary b13865 |

## 1. What decides the design

1. **VNNI cannot be reached from C# on this CPU.** .NET 10 has no `Avx512Vnni` class. `AvxVnni.IsSupported` is false here,
   although CPUID reports `avx512_vnni` [M]. .NET 11 adds `AvxVnni.V512` [D]; the framework targets .NET 10.
2. **It does not matter for 4-bit weights.** With 16 rows interleaved, sums stay in 16 bits and `vpmaddubsw` is enough:
   about 150 GMAC/s on one thread against 31-34 for the usual row-by-row dot product [M].
3. **Kernels need `[MethodImpl(MethodImplOptions.AggressiveOptimization)]`.** Without it the same kernel ran at 21.6 instead
   of 154-184 GMAC/s, best of 400 calls [M]; the cause, code still in tier 0, is [I] from the run with tiering off.
4. **A NativeAOT build gets neither AVX2 nor AVX-512 by default** [D, not run]. Section 2.2.
5. **Generation is bound by memory, prefill by arithmetic.** RAM gives about 40-45 GB/s here at 4 threads and no more after [M].
6. **The Vulkan path from C# works with no package.** The first shader reached 218 GB/s of Q4_K weights; llama.cpp's
   equivalent operator reaches 245 GB/s on the same card [M].
7. **Require Vulkan 1.3.** It guarantees device addresses, timeline semaphores, synchronization2, subgroup size control and
   integer dot product. A shader that reads only 32-bit words needs no 8-bit or 16-bit storage feature.
8. **Cooperative matrix is worth 2.2 times on prefill and nothing on generation** on this card [M]. It is a later step.
9. **Commit SPIR-V compiled from GLSL by a tool script.** llama.cpp now compiles 3,375 variants at run time and pays 23 s
   on a cold start [M].
10. **Generate the Vulkan structures from `vk.xml`.** A hand-counted offset was wrong by four fields: the NVIDIA driver ran
    normally, and only the validation layer reported it [M].

## 2. CPU backend

Host [M]: Ryzen 9 8945HX (Zen 4), 12 logical CPUs on 11 physical cores (13 and 29 are siblings), 3 cores in one L3 domain and
8 in the other. **The machine was busy during every run (load average 15-31, shared host), so numbers are best-of-N, repeat
runs differ by up to 40 %, and they are lower bounds.**

### 2.1 What the .NET 10 BCL has

- **`TensorPrimitives`, `Tensor<T>`: a NuGet package.** "the APIs still require referencing the System.Numerics.Tensors NuGet
  package" [D: learn.microsoft.com/dotnet/core/whats-new/dotnet-10/libraries]. No such assembly is in the 10.0.16 reference
  pack [M]. The core library therefore cannot use it.
- In the BCL: `Vector64/128/256/512<T>` with `FusedMultiplyAdd`, `MultiplyAddEstimate`, `Exp`, `Log`, `Log2`, `Sin`, `Cos`,
  `SinCos`, `Widen`, `Narrow`, `Shuffle`, `Sum`, `Dot`, `ConditionalSelect` [M: reference pack].
- x86 classes: `Avx2`, `Fma`, `Avx512F/BW/CD/DQ/Vbmi/Vbmi2` (each with `.VL`), `Avx10v1`, `Avx10v2` (JIT support off by
  default), `AvxVnni`, `AvxVnniInt8`, `AvxVnniInt16`, `Gfni` [M, D].
- **Absent in .NET 10:** AVX-512 VNNI, AVX-512 BF16, F16C, AMX, and on Arm I8MM and BF16 [M: no class in the reference
  pack]. I8MM and BF16 are also absent from the Arm folder of .NET 11 [D: dotnet/runtime `release/11.0`].
- Arm: `AdvSimd`, `Dp` (`DotProduct`, `DotProductBySelectedQuadruplet`), `Sve`, `Sve2` [M: reference pack].
- `AvxVnni` is a preview API only up to .NET 8 [D]. It reports the VEX form, found on Intel Alder Lake and later and on Zen 5 [I].
- `Vector<T>` is 32 bytes here even with AVX-512 [M]. Use the fixed widths.
- `(float)Half` is software code in .NET 10: 0.5 G values/s [M]. .NET 11 uses F16C [D].

Runtime report on this host: `Vector512.IsHardwareAccelerated`, `Avx512F`, `BW`, `Vbmi`, `Vbmi2`, `Fma` true; `AvxVnni`,
`AvxVnniInt8`, `Avx10v1` false [M]. `DOTNET_EnableAVX512=0` turns the AVX-512 tier off, which is how CI can test AVX2 [M].

### 2.2 NativeAOT

ILC 10.0 treats only SSE4.2, AES, GFNI and SHA as "maybe present". Its source says "we do not indicate support for AVX, or any
other instruction set which uses the VEX encodings" [D: dotnet/runtime `release/10.0`,
`src/coreclr/tools/Common/InstructionSetHelpers.cs`]. So `Avx2.IsSupported` compiles to false [I from that source; not run,
because this host has no linker]. The application must set `<IlcInstructionSet>`, and the program then requires that hardware [D:
`nativeaot/docs/optimizing.md`]. With `avx2` listed, `avxvnni` becomes a run-time check; with AVX-512 listed, its v2 and v3
groups do. On Arm64 `dotprod` is a run-time check by default.
Consequence: a good `Vector128` kernel must exist, the README must name the property, and the engine should report its tier.
Many samples here publish AOT.

### 2.3 Tiers

| Tier | Test | Integer product | f32 |
|---|---|---|---|
| 512 | `Avx512BW.IsSupported` | `Avx512BW.MultiplyAddAdjacent` twice | `Vector512.FusedMultiplyAdd` |
| 256 | `Avx2` and `Fma` | same in 256 bits; `AvxVnni.MultiplyWideningAndAdd` if present | `Fma.MultiplyAdd` |
| Arm | `Dp.IsSupported` | `Dp.DotProduct` (`sdot`), by-element form for packed rows | `AdvSimd.FusedMultiplyAdd` |
| 128 | `Vector128.IsHardwareAccelerated` | `Ssse3.MultiplyAddAdjacent`, or widening | `Vector128` |
| scalar | - | reference for tests | - |

The existing `SimdSupport` (`src/Darkraise/Imaging/Pixels`) stops at 256 bits, and `Ocr/Network/DotProduct.cs` widens to 16
bits. Inference needs its own table of `delegate*` chosen once. Sums differ between tiers in the last bits, so tests compare
with a tolerance (about 1e-5 relative was observed [M]).

### 2.4 Quantized matrix product

GGUF blocks [D: `ggml-common.h`]: `block_q4_K` = 144 bytes for 256 weights: `half d`, `half dmin`, `scales[12]`, `qs[128]`.
Weight = `d*scale*q - dmin*min`, 8 sub-blocks of 32, 6-bit scale and min. Nibble order: byte `64-group*32 + i%32`, low nibble
for the first 32 weights, high nibble for the next. Activations become `block_q8_K` = `float d`, `sbyte qs[256]`,
`short bsums[16]`, clamped to [-127, 127].

**Packed layout (the recommended one).** 16 rows together, 2368 bytes for 16 blocks of 144 (2304): `ushort D[16]`,
`DMin[16]`, `byte Scales[8][16]`, `Mins[8][16]`, `Qs[32][64]`. Each 64-byte line has 4 consecutive weights of each of the 16
rows; the low nibbles are group g, the high nibbles group g+1. Inner step:

```csharp
lo = bits & 0x0F; hi = (bits >> 4) & 0x0F;                       // 64 unsigned weights each
s += MultiplyAddAdjacent(lo, Broadcast4(x + 0)) + MultiplyAddAdjacent(hi, Broadcast4(x + 4));   // int16
// after 4 lines (one sub-block): i += MultiplyAddAdjacent(s, scalePairs);                       // int32
```

Why 16 bits are enough: one step adds at most 15*127*2 = 3810, a sub-block has 8 steps, 30480 < 32767. For 5-bit weights 4
steps fit (31496), for 6-bit 2 (32004). Q8 has no room: use the sign trick and widen at every step [I for Q5, Q6 and Q8].

| Kernel, one thread [M] | GMAC/s |
|---|---|
| Q4_K row dot, ggml's AVX2 shape, `(float)Half` and memory round trips | 13-15 |
| same, with bit-level half conversion and scales kept in registers, AVX2 | 34 |
| same, AVX-512BW | 31 |
| packed 16 rows x 1 column | 105-107 |
| packed 16 rows x 4 columns | 146-169 |

| Threads [M] | 1 | 2 | 4 | 6 | 8 | 10 | 12 |
|---|---|---|---|---|---|---|---|
| Prefill 6144x2048 by 128 columns, GMAC/s, run 1 | 155 | 306 | 590 | 769 | 1068 | 687 | 649 |
| run 2 | 151 | 292 | 537 | 639 | 664 | 669 | 1134 |
| 0.94 GB of weights x 1 vector, packed, GB/s, run 1 / 2 | 28 / 24 | 34 / 35 | 41 / 44 | 40 / 43 | 44 / 45 | - | 40 / 40 |
| same, unpacked AVX-512 row dot, GB/s, run 1 / 2 | 16 / 14 | 27 / 27 | 40 / 43 | 38 / 37 | 50 / 41 | - | 41 / 39 |

**Yardstick: llama.cpp b13865, CPU, Qwen3-1.7B Q4_K_M (1.03 GiB)** [M], tokens/s:

| Threads | 1 | 4 | 6 | 8 | 12 |
|---|---|---|---|---|---|
| prompt 256 | 69 | 234 | 306 | 358 | 293 |
| generate 32 | 24.5 | 40 | 38 | 39 | 29 |

The layers of that model need 1.41 GMAC per token, so 69 tokens/s is 97 GMAC/s on one thread with everything included. Our
kernel alone is above that, so parity is realistic, not proven [I]. AVX2-only and Arm speed of the packed kernel: Unknown (an
8-row and a 4-row variant are needed).

Blocking: the packed panel (16 rows x 2048 weights = 19 KB) stays in L1 or L2 while all columns of the batch pass; hand out 128
rows per chunk. A naive order that streams the matrix for every 4 columns falls to memory speed (38-52 GMAC/s, one thread) [M].

Packing copies the weights, so mapped pages cannot be used directly. Scalar single-thread packing is 0.31 GB/s [M]: vectorize
and thread it, or have the convert tool write a packed cache file. Unpacked row dot over mapped pages is the low-memory mode; at
4 threads or more it generates as fast.

### 2.5 f32 and the other kernels

- Zen 4 loads 64 bytes per cycle, so a dot product (two loads per FMA) gives 68-71 GFLOP/s with AVX2 and with AVX-512 alike [M].
  A register-blocked 6x32 kernel with packed B gives about 150 [M]. Matmul 768³: row dots 50-55, blocked and packed 109-135
  GFLOP/s [M]. **Never build matmul from dot products.** Blocks used: k 256, 96 rows, 32-column panels.
- f16 to f32: `((h & 0x7fff) << 13)` read as float, times 2^112 (5.192296858534828e33f), OR the sign shifted by 16; for a result
  >= 65536 OR `0x7f800000`. 12-13 G values/s, identical to the BCL for all 65,536 inputs [M].
- `Vector512.Exp` is accurate but slow. A degree-6 polynomial with `Avx512F.Scale` has relative error 1.1e-7 and makes SiLU cost
  0.20-0.22 ns per value against 0.5-1.6 (BCL) and 3 (scalar) [M]. Use it for SiLU, sigmoid, GELU and softmax.
- Softmax: subtract the maximum, exp, sum, scale. 0.6-1.6 ns per value with the BCL exp [M].
- GELU: BERT and most encoders use the erf form, others the tanh form or `x*sigmoid(1.702x)`; the model file decides [I]. erf by
  a polynomial (Abramowitz-Stegun 7.1.26 has error 1.5e-7) over the same exp.
- RMS norm 0.07-0.10 ns, RoPE 0.05 ns per value [M]. RoPE on adjacent pairs is `Permute4x32(v, 0xB1)` with
  `FusedMultiplyAddSubtract` and precomputed cos and sin. GGUF Llama weights are permuted for that pairing; Qwen and Gemma
  rotate the two halves instead [I: confirm in the model-format research].
- Layer norm: mean and variance in one pass, epsilon from the model.

### 2.6 Threads

| Empty job [M] | p50 | p99 |
|---|---|---|
| `Parallel.For`, 4 / 8 / 12 | 1.5-2.3 us | 3.3-10 us, and 1.7-2.1 KB allocated each time |
| pool with fixed shares, 12 | 1.0 us | **6,009 us** in one run |
| chunk-claiming pool, 2-12 | 0.0-0.5 us | 0.2-2.0 us |

A token has several hundred small operators, so use a persistent pool. Fixed shares fail when the OS takes one worker away. The
protocol in `cpu2`:

- One 64-bit ticket: job number in the high half, chunks left in the low half. A worker claims with `CompareExchange`, so a
  late worker can never take a chunk of another job, and one that holds no chunk delays nobody.
- The caller works too, then waits until the count of finished chunks reaches zero.
- Workers spin about 50 us and then `Monitor.Wait`. The sleeper count is raised before the ticket is read again, so no wake is lost.
- Still to add: exceptions, cancellation, one job at a time.

Default threads: generation needs few (4 was best), prefill all physical cores. The BCL gives logical CPUs only
(`Environment.ProcessorCount`) and has no portable thread affinity. Make both counts options.

### 2.7 Mapped weights

`MemoryMappedFile.CreateFromFile(path, Open, null, 0, Read)`, `CreateViewAccessor`,
`SafeMemoryMappedViewHandle.AcquirePointer`; no native import in our code, so `CorePortabilityTests` stays green. First touch of
1.11 GB already in the page cache: 75 ms, then 4 ms; `RandomAccess.Read` in 64 MB pieces: 4.6 GB/s [M; the file was on a RAM
disk, so a real disk is slower]. The BCL has no `madvise` and no huge pages: warm up with the pool, one read per 4 KB. The
view must outlive every kernel call: take a reference per run and release it at dispose. A file cut short while mapped ends
the process with SIGBUS on Linux [I]; check all tensor offsets against the length when opening. For KV cache and scratch use
`NativeMemory.AlignedAlloc(size, 64)`.

## 3. Vulkan: what is required and what is optional

Guaranteed by version [D: `<feature>` entries of Khronos `vk.xml`, header 372], and found here [M]:

| Feature | Guaranteed from | RTX 2060, 595.99.02, API 1.4.329 | lavapipe, Mesa 25.0.7, API 1.4.305 |
|---|---|---|---|
| `timelineSemaphore` | 1.2 | yes | yes |
| `bufferDeviceAddress`, `vulkanMemoryModel` | 1.3 | yes | yes |
| `synchronization2`, `maintenance4` | 1.3 | yes | yes |
| `subgroupSizeControl`, `computeFullSubgroups` | 1.3 | yes; min = max = 32 | yes; 8 |
| `shaderIntegerDotProduct` | 1.3 (speed not promised) | yes; only the `4x8BitPacked` forms are accelerated | yes; packed signed not accelerated |
| `shaderInt16`, `shaderInt8`, `storageBuffer8/16BitAccess`, `scalarBlockLayout`, `pushDescriptor` | 1.4 | yes | storage, int8, int16 and scalar yes |
| `shaderFloat16` | never | yes | yes |
| `shaderInt64` | never on its own | yes | yes |
| `VK_KHR_cooperative_matrix` | never | yes | **no** |
| `VK_NV_cooperative_matrix2`, `VK_NV_cooperative_vector` | never | yes | no |
| `VK_KHR_shader_bfloat16`, `VK_EXT_external_memory_host`, `VK_EXT_memory_budget`, `VK_EXT_device_fault` | never | yes | not checked |

Limits here [M]: push constants 256 bytes (1.3 promises 128 [I]), shared memory 49,152 bytes (lavapipe 32,768), 1,024
invocations per workgroup, `maxStorageBufferRange` 4 GiB - 1 (**lavapipe 128 MiB**), storage offset alignment 16, `timestampPeriod` 1.

Cooperative matrix shapes here [M], all of subgroup scope: f16 x f16 to f16 or f32 with 16x16 k16, 16x8 k16, 16x8 k8;
i8 x i8 to i32 and u8 x u8 to u32 with 16x16 k32 and 16x8 k32; bf16 x bf16 to f32 with 16x16 k16.

**Required:** Vulkan 1.3, `bufferDeviceAddress`, `timelineSemaphore`, `synchronization2`, `maintenance4` (for a workgroup size
from a specialization constant), `scalarBlockLayout`, `shaderInt8` (for `unpack8`; masks and shifts remove the need),
subgroup arithmetic in compute.
**Optional, each with a fallback:** `shaderFloat16` with 16-bit storage (else f32 arithmetic, `unpackHalf2x16`); accelerated packed
dot product (else float product); cooperative matrix (else the scalar tile kernel); memory budget (else the heap size).

**What each is worth: llama.cpp on this card, Qwen3-1.7B Q4_K_M, flash attention on** [M]:

| Path | prompt 512, t/s | generate 128, t/s |
|---|---|---|
| `NV_cooperative_matrix2` | 5,622 | 166 |
| `KHR_cooperative_matrix` | 4,349 | 171 |
| no cooperative matrix, integer dot product | 2,558 | 171 |
| neither, f16 | 1,999 | 175 |
| neither, f32 only | 1,268 | 175 |

So the first epic can leave cooperative matrices out and lose nothing in generation.

## 4. The device from C#

- **Loader:** `vulkan-1.dll` on Windows, `libvulkan.so.1` on Linux, `libvulkan.1.dylib` on macOS (then
  `/usr/local/lib/libvulkan.1.dylib`, then `libMoltenVK.dylib`). Use `NativeLibrary.TryLoad`; a missing loader means "no GPU",
  not an exception. Take one export, `vkGetInstanceProcAddr`, and get everything else through it as
  `delegate* unmanaged`; use `vkGetDeviceProcAddr` for device functions. No `DllImport` is needed.
- **A non-null pointer proves nothing.** The loader returned one for `vkGetPhysicalDeviceCooperativeMatrixPropertiesKHR` with a
  driver that lacks the extension, and the call crashed the process [M]. Ask `vkEnumerateDeviceExtensionProperties` first.
- **Structures: generate them** from `vk.xml` with a script in `tools/`, only those in use, and commit the result.
- **Device choice:** API >= 1.3, all required features; discrete before integrated before CPU; let the caller choose by index or
  name. Never choose a CPU device (lavapipe) unless asked: it did 5 GMAC/s, 30 times less than one thread of our own kernel [M].
- **Queue:** a compute family without the graphics bit (family 2 here, 8 queues), else any compute family. Transfer-only
  families exist (family 1) and can come later. A queue needs external synchronization: one lock per queue.
- **Dispose** in reverse order after `vkDeviceWaitIdle`.

### 4.1 Memory

Heaps here [M]: 0 = 12 GiB device local (budget 10.31, because something outside this container holds 1.28 GB); 1 = 13.5 GiB
host; 2 = 246 MiB device local and host visible (no resizable BAR). Host types: coherent, and coherent plus cached.

- Weights, KV cache, scratch: `DEVICE_LOCAL`. Upload staging: host visible and coherent. Readback: also `HOST_CACHED`.
- Order as in llama.cpp [D: `ggml_vk_create_buffer_device`]: integrated GPU or resizable BAR: local + visible + coherent, so no
  staging; otherwise local only. By default it does not fall back to host memory.
- Staging to device: 13.3 GB/s [M], so 2.5 GB take about 0.2 s plus the disk. Copy mapped file, ring of 2-3 staging buffers, device.
- Few large allocations: llama.cpp limits a block to 1 GiB. Read the budget before loading and refuse with numbers.
- `VK_EXT_external_memory_host` could import mapped pages (alignment 4,096); llama.cpp switches it off on MoltenVK [D]. Skip it at first.

### 4.2 Binding

| Way | For | Against |
|---|---|---|
| Buffer device address in push constants | no sets, pools or updates; offsets are additions; no range limit (lavapipe's 128 MiB, 4 GiB); used by the prototype | wrong addresses are not bounds-checked; open MoltenVK bug |
| Push descriptors | robust access; simple | guaranteed only in 1.4; range and alignment limits |
| Descriptor sets | works everywhere; what llama.cpp uses for most shaders (12 bindings, pooled) | bookkeeping |

Recommendation: device addresses only. The MoltenVK bug [D: github.com/KhronosGroup/MoltenVK/issues/2876, open]: freeing any
address-capable buffer while unrelated work runs can lose the device. **Free buffers only when the queue is idle** and it does
not arise [I]. llama.cpp turns device addresses off on MoltenVK for it.

### 4.3 Commands, barriers, waiting

- **Record once, submit many times.** 32 dispatches: 1,040 us of GPU work in 1,075 us of wall time when the recorded buffer is
  submitted again; an empty submit with its wait costs 11-20 us [M]. llama.cpp also captures and replays unchanged graphs [D].
  Put the values that change per token (position, KV length, input address) into a small parameter buffer read by address, not
  into push constants, so that one recording serves all steps; use indirect dispatch when sizes change [I].
- **Barriers:** one global `VkMemoryBarrier2` (shader write and copy write to shader read/write and copy read/write) between
  dependent operators; none between independent ones, such as the Q, K and V products. No per-buffer barriers. Add host read
  before a readback.
- **One timeline semaphore per queue**, value = submission number; wait with `vkWaitSemaphores` and a finite timeout. `VK_TIMEOUT`
  is 2, a success code. llama.cpp sleeps on a fence at about 80 % of the graph and then spins on the last one [D].
- **Split long work.** Windows resets a GPU after 2 seconds (`TdrDelay`) and stops the machine after 5 resets in 60 seconds
  [D: learn.microsoft.com/windows-hardware/drivers/display/tdr-registry-keys]. llama.cpp submits every 100 nodes or at most every
  200 GFLOP, less on weak AMD GPUs [D]. Aim at 100 ms or less per submission, measured by timestamps [I]; that is also the
  latency of a cancellation, because submitted work cannot be recalled.
- **Device lost** (`VK_ERROR_DEVICE_LOST`, -4): the `VkDevice` never recovers, its objects must still be destroyed, and a new
  device can usually be created from the same physical device [D: spec, "Lost Device"]. Mark the backend dead, fail the run
  with a result, reload the weights into a new device on the next run. `VK_EXT_device_fault` gives the reason.
- **Pipelines:** first creation 22-24 ms with NVIDIA's cache off, 1.6-3 ms from it [M]. Create them in parallel when loading;
  a `VkPipelineCache` file helps with drivers that keep none [I].

### 4.4 Validation

`VK_INSTANCE_LAYERS=VK_LAYER_KHRONOS_validation`, plus `VK_LAYER_PATH` if not installed; no code is needed. Then
`VK_LAYER_VALIDATE_SYNC=1` for missing barriers, or `VK_LAYER_GPUAV_ENABLE=1` for bad addresses (alone, not with core checks).
Messages go to standard output, so a test must search it for `Validation Error`, or register a `VK_EXT_debug_utils` messenger.
It found two real faults in a 100-line prototype that gave right results on NVIDIA: features never enabled, and
`maintenance4` missing [M]. The corrected prototype is clean on both drivers with synchronization validation [M].

## 5. Shaders

**Recommendation: GLSL sources, compiled by a script in `tools/` to SPIR-V that is committed and embedded as a resource.**

| | GLSL to committed SPIR-V | SPIR-V emitted from C# | Compiler at run time |
|---|---|---|---|
| Runtime dependency | none | none | shaderc: excluded |
| Reviewable | source yes, binary no | poorly | yes |
| Variants | specialization constants, a few `#define` | unlimited, can fuse operators | unlimited |
| Tools for a contributor | glslang and spirv-tools, only when a shader changes | none | - |
| Cost | binaries in git (8.0 KB for the prototype, 5.5 KB after `spirv-opt -O`) | our own compiler back end: structured control flow, layouts, capabilities; its size is Unknown | 23 s cold start for llama.cpp against 1.4 s warm [M] |

llama.cpp has gone the third way: the binary has 177 `.comp` sources and 3,375 recipes and links shaderc, partly to splice
generated element-wise code into kernels [D, M]. We need far fewer: five or six weight formats and about twenty operators, with workgroup size,
rows, subgroup size and activation as specialization constants. Emission from C# stays possible later: a pipeline takes words,
whatever made them.

Rules for the script: pin the versions; `glslangValidator -V --target-env vulkan1.3 -g0`, then `spirv-val --target-env
vulkan1.3`; write a manifest with the hash of each source, and have a test compare it, so a forgotten compile fails without the tools. Two
runs of the same version gave identical bytes [M]; other versions may differ, so compare binaries only at the pinned version.
`spirv-opt -O` changed nothing in speed on NVIDIA [M] and llama.cpp skips it there; other drivers are not measured.

Debian 13 packages [M]: `glslang-tools` 15.1.0+1.4.309.0-1 (`glslangValidator`; depends on `spirv-tools`), `spirv-tools`
2025.1~rc1-1 (`spirv-val`, `-opt`, `-dis`), `glslc` 2025.2-1 (optional), `vulkan-validationlayers` 1.4.309.0-1,
`mesa-vulkan-drivers` 25.0.7-2+deb13u1 (lavapipe). None is installed here; `libvulkan1` and `vulkan-tools` are.
This glslang accepts `GL_KHR_cooperative_matrix`, `GL_EXT_integer_dot_product` and `GL_NV_cooperative_matrix2`, but not
`GL_EXT_bfloat16` [M].

## 6. Kernels

| Kernel | Notes |
|---|---|
| Matrix x vector for f16, Q8_0, Q4_K, Q5_K, Q6_K | generation; one shader per format |
| Matrix x matrix, same formats | prefill, encoders, batches; tile kernel, integer dot product, later cooperative matrix |
| Quantize activations to int8 blocks with sums | for the integer path |
| Get rows from quantized weights | embeddings |
| Attention in one kernel: Q x Kᵀ, mask, softmax, x V | llama.cpp's `flash_attn`; plain and cross attention |
| RMS norm, layer norm; RoPE; add, multiply, scale | fuse norm + multiply, product + add |
| SiLU/GELU with gate (SwiGLU, GeGLU), GELU, ReLU, tanh | one shader with a constant |
| Softmax, argmax, top-k over the vocabulary | reading only top-k avoids 600 KB per sequence and step |
| Copy, KV write, KV reorder for beams | reorder by an index table is cheaper than copying [I] |
| Relative position bias (T5), disentangled attention (DeBERTa) | only for those models; may stay on the CPU at first |

llama.cpp's shapes on this card [D]: matrix x vector as in the prototype (each invocation a fixed part of a super-block, reduced
with `subgroupAdd`); the tile product loads both operands into shared memory, tiles of 128x128 (m x n) with 128 invocations, or
128x256 with 256 when `NV_cooperative_matrix2` is there. Tile size falls as shared memory falls.

Where the time goes, llama.cpp, Qwen3-1.7B [M: `GGML_VK_PERF_LOGGER`]:

- Prompt of 512, 88 ms: matrix products 72 ms (at about 20 TFLOP/s), attention 5.2, gate 3.6, add 2.4, norms and RoPE 3.8.
- One token, 5.7 ms: matrix-vector products 4.9 ms, of which the output matrix (151,936 x 2,048, Q6_K) alone 0.86.

Prototype kernel, Q4_K 6144x2048, GPU clock [M]:

| Workgroup / rows | 128/4 | 64/4 | 128/8 | 128/2 | 128/16 | 256/8 | 32/8 | 256/4 | 128/1 | llama.cpp |
|---|---|---|---|---|---|---|---|---|---|---|
| us | 32.5 | 32.7 | 33.0 | 35.2 | 38.4 | 38.7 | 39.7 | 40.2 | 43.5 | 28.9 |

Reading ideas in llama.cpp is fine; copying its shaders needs its MIT notice.

## 7. Targets on the RTX 2060

llama.cpp b13865, Vulkan, flash attention, Q4_K_M [M]:

| Model | prompt 512 | generate 128 | Batched generation (128 in, 64 out) |
|---|---|---|---|
| Qwen3-1.7B, 1.03 GiB | 5,622 t/s | 166-175 t/s | - |
| Qwen3-4B, 2.32 GiB | 2,477 t/s | 84 t/s | 8 sequences 284 t/s, 32 sequences 537 t/s |

The batch run had no warm-up, so its first rows include shader compilation; the 32-sequence row is the most reliable.
**Batching gives about 6 times** the single-sequence rate, which matters most for thousands of short game strings: plan
many sequences per step from the start.

Published, Llama 2 7B Q4_0 [D: github.com/ggml-org/llama.cpp/discussions/10879, read through a summarizing tool]: no RTX 2060 row was
found. Nearest: 2070 Super 1,199 / 64.6 t/s; 2080 Ti 1,888 / 97.6; 3060 with coopmat2 1,816 / 75.9.

Suggested gates [I], Qwen3-1.7B Q4_K_M: generation at least 120 t/s (70 % of llama.cpp), prompt at least 1,500 t/s without
cooperative matrix; on the CPU at least 30 t/s and 200 t/s with 8 threads. Gate the ratio to llama.cpp measured on the same day, because this host is shared.

## 8. Windows, macOS, CI

- **Windows:** the GPU driver installs `vulkan-1.dll`; ship nothing. Mind the 2-second limit. Not tested here.
- **macOS:** no system Vulkan. On Apple silicon with macOS 26 or later Khronos recommends **KosmicKrisp** (Mesa on Metal 4, Vulkan 1.4
  conformant since September 2026) and calls MoltenVK deprecated; older systems and Intel Macs need MoltenVK (Vulkan 1.4 API, macOS 12)
  [D: khronos.org/blog/from-portability-to-conformance-a-new-chapter-for-layered-vulkan-on-apple; MoltenVK user guide]. Through the
  loader, MoltenVK appears only with `VK_KHR_portability_enumeration` and flag `VK_INSTANCE_CREATE_ENUMERATE_PORTABILITY_BIT_KHR`.
  The user must install a driver or the application must ship one. Not tested here; the CPU backend is the macOS default.
- **CI without a GPU: lavapipe works.** The prototype gives right results on it, 2.8 ms per dispatch, validation clean [M]. On
  `ubuntu-24.04`: `apt-get install mesa-vulkan-drivers vulkan-validationlayers glslang-tools`, and
  `VK_DRIVER_FILES=/usr/share/vulkan/icd.d/lvp_icd.json` (Debian's name; check Ubuntu's). Noble has Mesa 25.2.8 [D: search result].
  The runner image readme names no Vulkan package [M].
- lavapipe has subgroup size 8 and no cooperative matrix, so it proves the portable path and catches the assumption "subgroup = 32".
  Cooperative matrix code needs a real GPU: a check on this host.
- Tests skip without a device, but an environment variable in CI must turn that skip into a failure.
- Tests compare each GPU kernel with the scalar reference with tolerance, odd sizes included. Windows and macOS runners: use of Vulkan
  there is Unknown.

## 9. Consequences for the design

- An `IComputeBackend` at operator level (matrix product, attention, norm), not single adds: each backend picks its own weight layout
  and fuses as it likes. Tensors are opaque handles; the backend packs weights when loading.
- Record a plan once per shape for both backends; run it many times.
- `Darkraise.Inference` in the core has no native import. `Darkraise.Inference.Vulkan` uses `NativeLibrary` and function pointers.
  `CorePortabilityTests` looks only for P/Invoke methods, so it would not notice function pointers in the core: extend it.
- Room for training later: keep f32 kernels, and do not assume in the plan that weights are read-only.

## 10. Order of work

1. Scalar reference and tests; f32 GEMM; f16 conversion; exp; pool.
2. Q8_0 and Q4_K packed kernels for AVX-512, AVX2, Arm, `Vector128`.
3. Vulkan device, memory, generated structures, shader script, lavapipe job.
4. GPU matrix x vector, attention, norms: generation. Then the tile product with integer dot product: prefill.
5. Cooperative matrix, KHR form first.

## 11. Open

- Whether the engine may multi-target `net11.0` later for `AvxVnni.V512` and hardware half conversion; the gain is not measured.
- AVX2-only, Arm, AMD, Intel, Windows and macOS: nothing was measured there.
- NativeAOT: the missing AVX2 comes from source reading; publish a small program on a machine with clang to confirm.
- CPU numbers on an idle machine.
- Whether the owner may install the packages of section 5 here, or the script unpacks them into a tool folder.
