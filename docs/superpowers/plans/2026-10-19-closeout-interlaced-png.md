# Closeout plan 7: banded interlaced PNG decode Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: the skill the **Execution:** line names — dr-superpowers:subagent-driven-development for `subagent`, dr-superpowers:executing-plans for `inline`. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Resolve Part G of the framework closeout (spec section 10.2, cross-platform row 48, triage XP-48): the engine's interlaced PNG decode keeps only the even rows in memory and streams the odd rows in 256-row bands through `IRasterSink.WriteRows`, so its largest buffer is about half the image instead of all of it, and write the outcome into the registers.

**Architecture:** Adam7 passes 1 to 6 start on even rows and step by even amounts, and pass 7 is every odd row at full width (owner call OC-14). `PngDecoder.DecodeInterlaced` therefore scatters passes 1 to 6 into a buffer holding only the even rows, then walks the image top-down in 256-row bands: each band copies its even rows from that buffer and inflates its odd rows straight from pass 7, and goes to the sink in one `WriteRows`. An image one row tall has no pass 7, and the same band loop then flushes the even-row buffer on its own. A thread-static test seam reports the length of every buffer the decoder allocates or rents, so a test can bound the largest one.

**Tech Stack:** .NET 10, C# latest, the portable core `Darkraise` (`net10.0`, engine under `src/Darkraise/Imaging`), xUnit v3 on Microsoft Testing Platform, `tools/test.sh`, `tools/warnings.sh`, `csharpier`.

**Spec:** docs/superpowers/specs/2026-10-18-framework-closeout-design.md

**Execution:** subagent — `claude --model sonnet --effort high` — the repo's standing rule (`CLAUDE.md`, "Plans are executed subagent-driven") and spec section 13 execute every closeout plan subagent-driven; neither of the two tasks is heavy.

**Plan review:** 2026-10-19 — dr-superpowers:judge-opus — executability 18 / coherence 19 / coverage 19 / assumptions 17 (round 1)

**Parallelism:** sequential — the spec's execution strategy is sequential: `tools/test.sh` kills every darkraise process started since its run began and shuts the build servers down (`tools/lib.sh`), and Task 2 reads Task 1's commit.

## Global Constraints

- `Darkraise` (core) targets `net10.0` and stays portable: no native import (`CorePortabilityTests`), BCL only. Its portable tests run on Windows, Ubuntu and macOS, so the new test carries no Windows premise. `TreatWarningsAsErrors` with `AnalysisLevel=latest-recommended` is on in `Darkraise`: the change adds no warning and suppresses none (`tools/warnings.sh core Imaging/Formats/Png/` prints `total: 0`).
- Unchanged by this plan (spec 10.2): the `IRasterSink` contract (`src/Darkraise/Imaging/Formats/IRasterSink.cs`), the WIC decoder, `BmpDecoder`, `TileRasterSink`, `PngRowConverter`, `PngFilters`, `PngChunkReader`, the IDAT plausibility check (`compressedBytes < InterlacedRawBytes(header) / MaxDeflateRatio`, refused before any pixel buffer exists) and `InterlacedRawBytes` itself. `DecodeSequential` changes only by renting through the new `Rent` helper (same buffers, same sizes).
- The even-row buffer is allocated inside `DecodeInterlaced` with `GC.AllocateUninitializedArray<byte>(checked(stride * evenRowCount))`, keeping the `checked(...)` that triage item XP-47's close ruling cites, so that ruling stays true whichever of closeout plans 5 and 7 lands first.
- Files this plan may touch: `src/Darkraise/Imaging/Formats/Png/PngDecoder.cs`, `tests/Darkraise.Tests/Imaging/Formats/Png/PngDecoderTests.cs` (Task 1); `docs/superpowers/registers/2026-10-18-framework-closeout.md` row 7 and `docs/superpowers/registers/2026-10-09-cross-platform.md` row 48 (Task 2); git-ignored scratch files under `.superpowers/tmp/` (Task 2). No other file, and nothing in `../darkfoto` or `../darkraise-modder`.
- No test creates a window or popup HWND (`CLAUDE.md`, Testing and Build Gotchas); this plan's tests are pure decoder tests.
- No visual change: nothing here is drawn, so no capture, no driven Win32UI Demo check and no demo entry applies.
- Build and test only through `tools/build.sh` and `tools/test.sh` (they shut the build servers down and kill leftover test processes); any raw `dotnet` command is followed by `dotnet build-server shutdown`.
- Format every changed `.cs` file with `csharpier format <files>` (the standalone CLI, not `dotnet csharpier`) before committing.
- Execution runs on the branch `closeout-interlaced-png`, cut from `master` before Task 1. Before Task 1 the controller runs `git switch -c closeout-interlaced-png master` in this checkout (an in-place branch, not a worktree: the modder builds against this checkout, `CLAUDE.md`) and confirms `git rev-parse --abbrev-ref HEAD` prints `closeout-interlaced-png`. Task 2 reads `git log master..HEAD`, so no task commits on `master`.
- Commits are local, conventional (`<type>(<scope>): <subject>`, subject at most 50 characters, imperative, no period), one per task, no push. Each task's commit step has exactly one `git commit -m "<subject>"` line, which Task 2 looks up by subject. Files under `docs/superpowers/` are git-ignored: add them with `git add -f`.
- Every task's `**Triage:**` line lists the triage IDs it discharges one by one; Task 2 maps each ID to that task's commit.
- Comments explain why, never what; existing comments stay unless the code they describe changes.

## Contracts

- **`PngDecoder.BufferAcquiredForTests`** (Task 1; read only by Task 1's own test) — in `src/Darkraise/Imaging/Formats/Png/PngDecoder.cs`:

  ```csharp
  [ThreadStatic]
  internal static Action<int>? BufferAcquiredForTests;
  ```

  Invoked with the `Length` of every pixel or row buffer the decoder allocates (`GC.AllocateUninitializedArray`) or rents (`ArrayPool<byte>.Shared.Rent`, through the private `Rent(int)` helper, which reports the rented array's actual length, not the requested one). Null in production. Thread-static, so a test that sets it on its own thread never sees another test's decode.
- **Task 2's inputs:** the plan's first line starts `# Closeout plan 7`; Task 1's `**Triage:**` line and its commit subject `perf(png): decode interlaced PNGs in bands`, as written in this plan.

## Assumptions (evidence)

- Owner rulings of 2026-10-19 that override the spec where they conflict: (1) "Resolve all items you can resolve": XP-48 ends fixed with a test; (2) checks that depend on the owner's look are done by driving the Win32UI Demo: none applies here, nothing in this plan is visible; (3) master is fast-forwarded by the controller after each plan's clean final review, and this plan runs on its own in-place branch cut from master; (4) XP-9, XP-10 and XP-11 are not in this plan.
- The pass split is exact (OC-14): the Adam7 table (`PngDecoder.cs:18-27`) gives passes 1 to 6 `y0` in {0, 0, 4, 0, 2, 0} and `dy` in {8, 8, 8, 4, 4, 2}, so they touch even rows only, and together they cover every pixel of every even row once (the existing comment at `PngDecoder.cs:92-93` relies on all seven passes covering each pixel once; pass 7 covers none of the even rows). Pass 7 is `(0, 1, 1, 2)`: every odd row, full width, so its row length is `header.RowBytes(header.Width)` and its row count is `Height / 2`, exactly the odd rows of `[0, Height)`. An image one row tall has no pass 7 (`header.Height > y0` is false), so the band loop reads nothing from pass 7 and only flushes the even-row buffer, which is spec 10.2's "flushed in bands on its own" without a special case.
- The zlib stream is consumed in exactly the order master consumes it (passes 1 to 6 whole, then pass 7 row by row, each with its filter byte), so every malformed-file test (`Decode_FewerRowsThanDeclared_IsMalformed(true)`, the truncation and filter tests) fails at the same byte as before. What changes is that the sink receives bands before a fault in pass 7 surfaces; the sequential path already does that, and both callers dispose the sink on an exception (`using var builtInSink` at `src/Darkraise/Imaging/Formats/DocumentManager.Open.cs:289`, `using var sink` at `src/Darkraise/Imaging/Formats/Clipboard/ClipboardCodec.cs:94`).
- How the test observes the largest buffer (the spec leaves it open): a thread-static `Action<int>` seam on `PngDecoder`, fed by the one allocation line and the one `Rent` helper every buffer passes through. Rejected alternatives: `GC.GetAllocatedBytesForCurrentThread` counts a total, not a peak (spec 10.2); a recording sink sees only the spans handed to `WriteRows`, never the even-row buffer; GC memory info is process-wide and noisy under xUnit's parallel classes. The pattern already exists: `ImageEditorWorkspace.FaultBeforeAttachForTest` (`src/Darkraise.Imaging.Editor/ImageEditorWorkspace.cs:2872-2873`) and `MessageLoop.DrainYieldHookForTest` are internal static hooks that compile under the same `TreatWarningsAsErrors` and `latest-recommended` settings; core names its seams `*ForTests` (`CompositeCache.InsideInvalidateForTests`, `RecoveryManager.BeforePinForTests`). CA2211 checks externally visible fields only, and the field is internal. `Darkraise` grants internals to `Darkraise.Tests` (`src/Darkraise/Darkraise.csproj:21`). `PngDecoder.Decode` is synchronous, so the whole decode runs on the test's thread.
- The seam reports the pool's actual array length, which `ArrayPool<byte>.Shared` may round up to the next power of two, so a pooled 256-row band can count as up to twice its size. The test image (40 by 1,201, 16-bit RGBA, 8 bytes per pixel: 384,320 bytes) keeps that well under the bound: the band rents 81,920 bytes (131,072 at most after rounding, 34 percent), and the even-row buffer is 601 rows, 192,320 bytes (50.04 percent), the largest buffer, under the 230,592-byte bound. `MemoryRasterSink` (`tests/Darkraise.Imaging.Testing/MemoryRasterSink.cs`) is the recording sink: it refuses a write that is not the next row and records `RowsWritten` and `LargestWrite`, which `BmpDecoderTests` already uses for its band check (`BmpDecoderTests.cs:436`). With 1,201 rows written and no write over 256 rows, the image arrived in at least five bands.
- No allocation outside `PngDecoder` approaches the image size: `PngChunkReader` hands the IDAT payloads over as slices of the file (`PngChunkReader.cs:36`, `ImageData` is `IReadOnlyList<ReadOnlyMemory<byte>>`) and copies only palette, transparency and metadata chunks; `PngRowConverter` writes into the span it is given.
- The triage note's test path `tests/Darkraise.Tests/Imaging/Formats/PngDecoderTests.cs` (row 48's facts) is stale: the file is `tests/Darkraise.Tests/Imaging/Formats/Png/PngDecoderTests.cs`; `PngWicParityTests` is `tests/Darkraise.Win32UI.Tests/Imaging/Formats/Png/PngWicParityTests.cs`, namespace `Darkraise.Imaging.Tests.Formats.Png` in both suites.
- Other triage items about the PNG decoder, and why this plan takes none of them: XP-47 (unchecked arithmetic in the PNG and BMP decoders) and XP-117-m1 (`PngRowConverter` negative width) are engine `close` items, written by closeout plan 5's last task for its area (register row 11, spec section 13); this plan keeps XP-47's cited `checked(...)` true. XP-120-m1 (a wrong Adler-32 with intact data) is an engine test gap, and spec section 7 gives every engine test-gap and tidy item to closeout plan 5. The PNG encoder items (XP-50-1, XP-50-2, XP-50-3, XP-120-m2) and the parity-metadata gap XP-51-3 are not about the decoder and are plan 5's.
- Files other closeout plans may also touch, so the implementer re-reads them before editing: closeout plan 5 may edit `tests/Darkraise.Win32UI.Tests/Imaging/Formats/Png/PngWicParityTests.cs` (XP-51-3), `PngEncoder.cs` and its tests, `PngChunkReaderTests.cs`, and cross-platform register rows 47, 50, 51, 117 and 120; every closeout plan's last task edits `docs/superpowers/registers/2026-10-18-framework-closeout.md` (each its own row). This plan edits only closeout row 7 and cross-platform row 48, through `register set`, which rewrites one row and leaves the others as they are.
- No followups-note line names XP-48 (`rg -il interlac docs/superpowers/notes` on 2026-10-19 finds only the triage note and the 2026-10-09 to 2026-10-10 cross-platform 4 and 4b design notes, none a followups list), so Task 2 writes the two register rows only. Closeout register row 11 (the close-without-code rulings) is not touched: Part G has no `close` item.
- The closeout register's `check` fails today with one error, the Covers-cell limitation recorded as its row 21 (`register check`, 2026-10-19); an earlier closeout plan may have fixed it by the time Task 2 runs, so Task 2 accepts either that one error or none.
- Every red step's expected failure was reasoned from the source at master `1f2cacb0` (2026-10-19), not run: no build or test ran during planning, because other plans were being drafted on this machine at the same time. A task whose red step does not fail as stated stops and reports, rather than adjusting the test to fail.
- The Execution line names `subagent` although no task is heavy, which `plan-lint` may dispute: `CLAUDE.md` ("Plans are executed subagent-driven") and spec section 13 require it.

## Task index

1. Interlaced PNG decode keeps the even rows and streams pass 7 in bands
2. Close the Part G register rows

---

### Task 1: Interlaced PNG decode keeps the even rows and streams pass 7 in bands

**Files:**
- Modify: `src/Darkraise/Imaging/Formats/Png/PngDecoder.cs:13-16` (seam and `Rent` helper after the constants), `:61-63` (`DecodeSequential` rents through `Rent`), `:92-146` (`DecodeInterlaced` replaced)
- Test: `tests/Darkraise.Tests/Imaging/Formats/Png/PngDecoderTests.cs`

**Interfaces:**
- Consumes: nothing
- Produces: `PngDecoder.BufferAcquiredForTests` (Contracts), read only by this task's test

**Items:** 7

**Triage:** `XP-48`

**Implementer:** dr-superpowers:impl-sonnet-medium
**Evaluation:** files 1 - spec 0 - coupling 0 - risk 2 = 3
**Approach:** inline - skip 3: owner call OC-14 chose the even-row buffer and the streamed pass 7; the buffer seam follows the repository's internal static ForTest hook (skip 2)

Every interlaced PNG the engine opens goes through this method (`DocumentManager.Open`, the clipboard codec), so the existing `PngDecoderTests` rows, which cover every colour type, depth, transparency kind, filter, split IDAT, small image with empty passes, tall image across bands, plausibility and cancellation, both interlaced and not, are the safety net, and `PngWicParityTests` checks the result against WIC.

- [ ] **Step 1: Write the failing test**

In `tests/Darkraise.Tests/Imaging/Formats/Png/PngDecoderTests.cs`, add this test directly after `Decode_ATallImage_CrossesBands` (it ends just before `[Fact] public void Decode_TheTestBuildersPngs_RoundTrips()`):

```csharp
    // Tall enough that a pooled 256-row band, which the pool may round up to twice its size, stays well
    // under the bound, so the even-row buffer (601 of 1,201 rows) is the largest buffer the decoder holds.
    [Fact]
    public void Decode_ATallInterlacedImage_ArrivesInBands_AndNoDecoderBufferHoldsMoreThanSixtyPercentOfIt()
    {
        const int TallW = 40;
        const int TallH = 1201;
        int[] samples = PngFixture.Samples(TallW, TallH, 16, 6);
        byte[] file = PngFixture.Encode(TallW, TallH, 16, 6, interlaced: true, samples);
        long imageBytes = (long)TallW * TallH * TileFormat.Bgra16.BytesPerPixel;
        int largest = 0;
        PngDecoder.BufferAcquiredForTests = length => largest = Math.Max(largest, length);
        MemoryRasterSink sink;
        try
        {
            sink = Decode(file);
        }
        finally
        {
            PngDecoder.BufferAcquiredForTests = null;
        }

        Assert.Equal(TallH, sink.RowsWritten);
        Assert.Equal(Expected(TallW, TallH, 16, 6, samples, null, null), sink.Pixels);
        Assert.True(largest > 0, "the decoder reported no buffer");
        Assert.True(largest < imageBytes * 0.6, $"the largest buffer is {largest} bytes of a {imageBytes}-byte image");
        Assert.True(sink.LargestWrite <= TileFormat.TileSize, $"one write carried {sink.LargestWrite} rows");
    }
```

- [ ] **Step 2: Add the seam to the current decoder, with no behaviour change**

The test needs the seam to compile, and the red run must show master's whole-image buffer, so the seam goes in before the rewrite. In `src/Darkraise/Imaging/Formats/Png/PngDecoder.cs`:

1. Directly after the line `private const int MaxDeflateRatio = 1032;`, add:

```csharp

    // Told the length of every buffer the decoder allocates or rents, on this thread only, so a test can bound
    // the largest one: allocation counters report a total, not a peak, and a sink never sees the buffers.
    [ThreadStatic]
    internal static Action<int>? BufferAcquiredForTests;

    private static byte[] Rent(int length)
    {
        byte[] buffer = ArrayPool<byte>.Shared.Rent(length);
        BufferAcquiredForTests?.Invoke(buffer.Length);
        return buffer;
    }
```

2. In `DecodeSequential` and `DecodeInterlaced`, replace every `ArrayPool<byte>.Shared.Rent(` with `Rent(` (six occurrences: `current`, `previous` and `band` in `DecodeSequential`; `current`, `previous` and `converted` in `DecodeInterlaced`). The `ArrayPool<byte>.Shared.Return(...)` calls stay as they are.

3. In `DecodeInterlaced`, directly after the line `byte[] image = GC.AllocateUninitializedArray<byte>(checked(stride * header.Height));`, add:

```csharp
        BufferAcquiredForTests?.Invoke(image.Length);
```

- [ ] **Step 3: Run the test to verify it fails**

Run: `tools/test.sh --project core Decode_ATallInterlacedImage`
Expected: FAIL in `Decode_ATallInterlacedImage_ArrivesInBands_AndNoDecoderBufferHoldsMoreThanSixtyPercentOfIt` with `the largest buffer is 384320 bytes of a 384320-byte image`: master allocates the whole image (40 by 1,201 by 8 bytes) for the interlaced decode. The row count and pixel assertions before it pass, because master decodes correctly; master also writes all 1,201 rows in one `WriteRows`, which the last assertion would refuse. If it fails in any other way (a build error, a different assertion), stop and report.

- [ ] **Step 4: Replace `DecodeInterlaced`**

In `src/Darkraise/Imaging/Formats/Png/PngDecoder.cs`, replace the whole of `DecodeInterlaced`, from its comment (`// Each pass is a small image of its own; its pixels scatter into one full buffer, which every pass`) to its closing brace (after `sink.WriteRows(0, header.Height, image, stride);`), with:

```csharp
    // Passes 1 to 6 start on even rows and step by even amounts, and pass 7 is every odd row at full width.
    // So passes 1 to 6 scatter into a buffer of the even rows alone, half the image, which they cover
    // exactly once (it needs no clearing), and pass 7 then streams top-down: each band copies its even rows
    // from that buffer and inflates its odd rows in place, so no buffer ever holds the whole image. An image
    // one row tall has no pass 7, and the same loop flushes the even rows on their own. The even-row buffer
    // is allocated whole, so a header that declares far more rows than the compressed data could ever hold
    // is refused first.
    private static void DecodeInterlaced(
        Stream zlib,
        PngHeader header,
        PngRowConverter converter,
        IRasterSink sink,
        long compressedBytes,
        CancellationToken ct
    )
    {
        if (compressedBytes < InterlacedRawBytes(header) / MaxDeflateRatio)
            throw new MalformedFileException("The PNG image data is too small for its declared size.");
        int bpp = converter.OutputFormat.BytesPerPixel;
        int stride = header.Width * bpp;
        int evenRowCount = (header.Height + 1) / 2;
        byte[] evenRows = GC.AllocateUninitializedArray<byte>(checked(stride * evenRowCount));
        BufferAcquiredForTests?.Invoke(evenRows.Length);
        int maxRowBytes = header.RowBytes(header.Width);
        byte[] current = Rent(maxRowBytes);
        byte[] previous = Rent(maxRowBytes);
        byte[] converted = Rent(stride);
        byte[] band = Rent(stride * Math.Min(BandRows, header.Height));
        try
        {
            Span<byte> filter = stackalloc byte[1];
            for (int pass = 0; pass < Adam7.Length - 1; pass++)
            {
                ct.ThrowIfCancellationRequested();
                var (x0, y0, dx, dy) = Adam7[pass];
                int passWidth = header.Width > x0 ? (header.Width - x0 + dx - 1) / dx : 0;
                int passHeight = header.Height > y0 ? (header.Height - y0 + dy - 1) / dy : 0;
                if (passWidth == 0 || passHeight == 0)
                    continue;
                int rowBytes = header.RowBytes(passWidth);
                Array.Clear(previous, 0, rowBytes);
                for (int r = 0; r < passHeight; r++)
                {
                    var row = current.AsSpan(0, rowBytes);
                    zlib.ReadExactly(filter);
                    zlib.ReadExactly(row);
                    PngFilters.Unfilter(filter[0], row, previous.AsSpan(0, rowBytes), header.FilterUnit);
                    converter.Convert(row, passWidth, converted);
                    int evenRow = (y0 + (r * dy)) / 2;
                    for (int i = 0; i < passWidth; i++)
                        converted
                            .AsSpan(i * bpp, bpp)
                            .CopyTo(evenRows.AsSpan((evenRow * stride) + ((x0 + (i * dx)) * bpp), bpp));
                    (current, previous) = (previous, current);
                }
            }

            Array.Clear(previous, 0, maxRowBytes);
            for (int bandY = 0; bandY < header.Height; bandY += BandRows)
            {
                ct.ThrowIfCancellationRequested();
                int rows = Math.Min(BandRows, header.Height - bandY);
                for (int r = 0; r < rows; r++)
                {
                    int y = bandY + r;
                    var target = band.AsSpan(r * stride, stride);
                    if ((y & 1) == 0)
                    {
                        evenRows.AsSpan(y / 2 * stride, stride).CopyTo(target);
                        continue;
                    }
                    var row = current.AsSpan(0, maxRowBytes);
                    zlib.ReadExactly(filter);
                    zlib.ReadExactly(row);
                    PngFilters.Unfilter(filter[0], row, previous.AsSpan(0, maxRowBytes), header.FilterUnit);
                    converter.Convert(row, header.Width, target);
                    (current, previous) = (previous, current);
                }
                sink.WriteRows(bandY, rows, band.AsSpan(0, rows * stride), stride);
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(current);
            ArrayPool<byte>.Shared.Return(previous);
            ArrayPool<byte>.Shared.Return(converted);
            ArrayPool<byte>.Shared.Return(band);
        }
    }
```

`InterlacedRawBytes`, `SegmentStream`, `Decode` and `DecodeSequential` (apart from Step 2's `Rent` calls) stay as they are.

- [ ] **Step 5: Run the test to verify it passes**

Run: `tools/test.sh --project core Decode_ATallInterlacedImage`
Expected: PASS, 1 test.

- [ ] **Step 6: Run the PNG tests of both suites, then the core suite**

Run: `tools/test.sh --project core Formats.Png`
Expected: PASS, no failures: every `PngDecoderTests` row (interlaced and not), `PngChunkReaderTests`, `PngEncoderTests`.

Run: `tools/test.sh --project win32ui Formats.Png`
Expected: PASS, no failures, `PngWicParityTests` included (the managed decoder against WIC, interlaced fixtures among them).

Run: `tools/test.sh --project core`
Expected: PASS, no failures (about 3 minutes in Debug). Where the Git LFS corpus is not checked out, run `tools/test.sh --project core --exclude-trait Category=Corpus` instead and say so in the report.

- [ ] **Step 7: Format and check warnings**

```bash
csharpier format src/Darkraise/Imaging/Formats/Png/PngDecoder.cs tests/Darkraise.Tests/Imaging/Formats/Png/PngDecoderTests.cs
tools/warnings.sh core Imaging/Formats/Png/
```

Expected: csharpier reports the two files formatted; `tools/warnings.sh` ends with `total: 0`. If csharpier changed either file, rerun `tools/test.sh --project core Formats.Png` (with a build, not `--no-build`) and expect PASS.

- [ ] **Step 8: Commit**

```bash
git add src/Darkraise/Imaging/Formats/Png/PngDecoder.cs tests/Darkraise.Tests/Imaging/Formats/Png/PngDecoderTests.cs
git commit -m "perf(png): decode interlaced PNGs in bands"
```

### Task 2: Close the Part G register rows

**Files:**
- Modify: `docs/superpowers/registers/2026-10-18-framework-closeout.md` (row 7)
- Modify: `docs/superpowers/registers/2026-10-09-cross-platform.md` (row 48)
- Create (git-ignored, not committed): `.superpowers/tmp/plan7-close.sh`, `.superpowers/tmp/plan7-items.tsv`, `.superpowers/tmp/plan7-commits.txt`

**Interfaces:**
- Consumes: Task 1's `**Triage:**` line and its commit subject (Contracts, Task 2's inputs).
- Produces: nothing

**Items:** 7

**Triage:** none (register close-out for Part G: spec section 13; closeout register row 7, cross-platform register row 48)

**Implementer:** dr-superpowers:impl-sonnet-low
**Evaluation:** files 1 - spec 0 - coupling 1 - risk 0 = 2

How the commit is found: the script reads this plan file (the one file under `docs/superpowers/plans/` whose first line starts `# Closeout plan 7`), takes each task's `**Triage:**` line and its `git commit -m "<subject>"` line, and looks the subject up in `git log --format='%h %s' master..HEAD`. XP-48 is then matched to the commit of the task whose `**Triage:**` line names it. Before it writes anything, it checks that XP-48 has a commit, and stops if it has none.

| Target | Row | Item | Outcome |
|---|---|---|---|
| closeout register | row 7 | Part G as a whole | done, with the commit |
| cross-platform register | row 48 | XP-48 | done, with the commit |

- [ ] **Step 1: Write the close-out script**

Run this block; it writes `.superpowers/tmp/plan7-close.sh` and checks its syntax (the quoted heredoc delimiter keeps every `$` literal until the script runs):

```bash
mkdir -p .superpowers/tmp
cat > .superpowers/tmp/plan7-close.sh <<'SCRIPT'
#!/usr/bin/env bash
set -euo pipefail
cd "$(git rev-parse --show-toplevel)"
REG=C:/Users/Darkraise/.claude-alt2/plugins/cache/darkraise/dr-superpowers/1.34.1/scripts/register
PLAN=$(rg -l '^# Closeout plan 7' docs/superpowers/plans)
[ "$(printf '%s\n' "$PLAN" | wc -l)" -eq 1 ] || { echo "expected one plan file, got: $PLAN" >&2; exit 1; }
D=$(date +%F)
MAP=.superpowers/tmp/plan7-items.tsv
COMMITS=.superpowers/tmp/plan7-commits.txt
CLOSEOUT=docs/superpowers/registers/2026-10-18-framework-closeout.md
XPREG=docs/superpowers/registers/2026-10-09-cross-platform.md
SPEC=docs/superpowers/specs/2026-10-18-framework-closeout-design.md

# 1. Item ID -> commit of the task whose **Triage:** line names it.
git log --format='%h %s' master..HEAD > "$COMMITS"
: > "$MAP"
items=""
while IFS= read -r line; do
  line=${line%$'\r'}
  case "$line" in
    '### Task '*) items="" ;;
    '**Triage:**'*) items=$(grep -oE '[A-Z]+(-[A-Za-z0-9]+)+' <<<"$line" | tr '\n' ' ' || true) ;;
    *'git commit -m "'*)
      subject=${line#*git commit -m \"}
      subject=${subject%%\"*}
      hash=$(awk -v s="$subject" 'substr($0, index($0, " ") + 1) == s { print $1; exit }' "$COMMITS")
      for id in $items; do printf '%s\t%s\n' "$id" "${hash:-MISSING}" >> "$MAP"; done
      ;;
  esac
done < "$PLAN"

# h ID [ID...]: the commits of the tasks naming any of these IDs, comma-separated.
h() { awk -F'\t' -v ids=" $* " 'index(ids, " " $1 " ") && !seen[$2]++ { out = out (out == "" ? "" : ", ") $2 } END { print out }' "$MAP"; }

# 2. XP-48 must have a commit; stop before writing anything otherwise.
got=$(h XP-48)
case "$got" in ""|*MISSING*) echo "no commit for: XP-48 (got '$got')" >&2; exit 1 ;; esac

# 3. The two rows.
ACCEPT="spec section 10.2 ($SPEC): interlaced decode in bands, largest decoder buffer under 60 percent of the image, PngDecoderTests and PngWicParityTests green"
bash "$REG" set "$CLOSEOUT" 7 done --assigned "$PLAN" --acceptance "$ACCEPT" --note "closeout plan 7 ($PLAN), closed $D: XP-48 fixed ($got). PngDecoder.DecodeInterlaced scatters Adam7 passes 1 to 6 into a buffer of the even rows alone (half the image), then streams pass 7, every odd row, in 256-row bands, each band interleaving its even rows from that buffer and written through one WriteRows; an image one row tall has no pass 7 and the same loop flushes the even rows. The IRasterSink contract, the WIC and BMP decoders and the IDAT plausibility check are unchanged. PngDecoderTests.Decode_ATallInterlacedImage_ArrivesInBands_AndNoDecoderBufferHoldsMoreThanSixtyPercentOfIt decodes 40 by 1,201 16-bit RGBA through MemoryRasterSink: no write over 256 rows, and the largest buffer, read through the thread-static PngDecoder.BufferAcquiredForTests seam, under 60 percent of the image (an allocation counter reports a total, not a peak). Part G has no close item"
bash "$REG" set "$XPREG" 48 done --assigned "$PLAN" --acceptance "$ACCEPT" --note "fixed by closeout plan 7 ($PLAN) on $D ($got): interlaced decode keeps only the even rows (passes 1 to 6, about 96 MB at 6000x4000 16-bit instead of 192 MB) and streams pass 7 in 256-row bands through WriteRows; IRasterSink, the WIC and BMP decoders and the IDAT plausibility check (f4016297) unchanged; a test bounds the largest decoder buffer under 60 percent of the image"
echo "plan 7 close-out written"
SCRIPT
bash -n .superpowers/tmp/plan7-close.sh && echo SYNTAX-OK
```

Expected: `SYNTAX-OK`.

- [ ] **Step 2: Run it**

```bash
bash .superpowers/tmp/plan7-close.sh
```

Expected: the last line is `plan 7 close-out written`. If it stops with `no commit for: XP-48`, read `.superpowers/tmp/plan7-items.tsv` and `git log --format='%h %s' master..HEAD`: either Task 1's commit has a different subject than its `git commit -m` line (report the real commit and stop), or no commit exists (report BLOCKED). If it stops after it began writing (any other error), run `git checkout -- docs/superpowers/registers/2026-10-18-framework-closeout.md docs/superpowers/registers/2026-10-09-cross-platform.md` before running it again.

- [ ] **Step 3: Verify**

```bash
REG=C:/Users/Darkraise/.claude-alt2/plugins/cache/darkraise/dr-superpowers/1.34.1/scripts/register
rg -n 'MISSING' docs/superpowers/registers/2026-10-18-framework-closeout.md docs/superpowers/registers/2026-10-09-cross-platform.md
bash "$REG" check docs/superpowers/registers/2026-10-09-cross-platform.md
bash "$REG" check docs/superpowers/registers/2026-10-18-framework-closeout.md
rg -n '^\| 7 \|' docs/superpowers/registers/2026-10-18-framework-closeout.md
rg -n '^\| 48 \|' docs/superpowers/registers/2026-10-09-cross-platform.md
```

Expected:
- the `MISSING` search prints nothing;
- the cross-platform check prints `register: 0 errors`; the closeout check prints either `register: 0 errors` or only `ERROR 1: Covers path does not exist: ...` (the known Covers-cell limitation recorded as closeout row 21) and `register: 1 errors`;
- closeout row 7 reads `done`, Assigned is this plan's path, and its note names XP-48 with Task 1's short hash;
- cross-platform row 48 reads `done`, Assigned is this plan's path, and its note names Task 1's short hash.

- [ ] **Step 4: Commit**

```bash
git add -f docs/superpowers/registers/2026-10-18-framework-closeout.md docs/superpowers/registers/2026-10-09-cross-platform.md
git commit -m "docs(registers): close closeout plan 7 rows"
```
