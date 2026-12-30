using System.Collections.Immutable;
using Darkraise.Imaging;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;
using Darkraise.IO;

namespace Darkraise.Imaging.Formats;

// Load result ownership (doc 10 §Place), identical in contract to ClipboardDecodeResult: the surface is
// brand new and every one of its tiles still carries its initial writer/rent reference (refcount 1);
// nothing has claimed it yet. A caller that adopts it into a layer tree AddRefs that tree (as every
// DocumentRevision constructor does) and must then Dispose() this result once to drop the transient
// reference. Because the surface is entirely fresh — no tile is shared with any other surface —
// ReleaseAll's blanket walk is exactly equivalent to the TileDeltaSet.ReleaseAfters() handoff OpenAsync
// performs for the same reason, so no delta needs to travel with the result.
/// <summary>
/// A picture that was read to be placed. The caller disposes it once it holds the surface itself, or does not want it.
/// </summary>
/// <param name="Surface">The pixels.</param>
/// <param name="Warnings">What the file holds and the pixels do not.</param>
public sealed record PlacedSourceResult(TileSurface Surface, ImmutableArray<ImportWarning> Warnings) : IDisposable
{
    private int _disposed;

    /// <summary>
    /// Drops the transient writer reference described above — the single release the ownership contract
    /// requires. Idempotent: a caller that adopts the surface into a layer tree AddRefs it first, so this
    /// leaves the adopted tree holding the only reference.
    /// </summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 0)
            Surface.ReleaseAll();
    }
}

// Place (FR-FILE-13, doc 10 §Place): decode any openable image file into an immutable source surface for a
// placed layer, leaving the file on disk untouched. The decode runs through DocumentManager's one hardened
// path — probe by signature, camera-raw divert, declared-dimension guard, then the codec — rather than a
// second implementation of it, which is what keeps NFR-10 applying to Place as well as to Open.
/// <summary>Reads a file as the picture of one placed layer.</summary>
public sealed class PlacedSourceLoader
{
    private readonly DocumentManager _documents;

    internal PlacedSourceLoader(DocumentManager documents)
    {
        ArgumentNullException.ThrowIfNull(documents);
        _documents = documents;
    }

    // FR-ENG-07 (>50 ms operations expose progress): Place shares OpenAsync's hardened decode, so it
    // shares the same two reports that decode emits — ProbeForDecode's "Probing" and
    // DecodeToSurfaceAsync's indeterminate "Decoding" (doc 10 §Open flow reports the whole decode as one
    // step, Fraction null, because WIC/libwebp give no mid-decode callback). Both are forwarded verbatim;
    // neither is collapsed into a concrete fraction here.
    /// <summary>Reads the picture of a file.</summary>
    /// <exception cref="UnsupportedPlaceSourceException">The file holds more than one picture's worth, such as a document.</exception>
    /// <exception cref="NeedsDevelopException">The file is a camera raw file.</exception>
    public async Task<PlacedSourceResult> LoadAsync(
        string path,
        IProgress<OperationProgress>? progress,
        CancellationToken ct = default
    )
    {
        ArgumentNullException.ThrowIfNull(path);

        using var source = ByteSource.FromFile(path);
        var kind = DocumentManager.ProbeForDecode(path, source, progress);
        if (kind == DocumentKind.Dfp)
            throw new UnsupportedPlaceSourceException(path, "a layered .dfp document must be opened, not placed");

        // Place wants the pixels only; the metadata blocks are an open-path concern (FR-FILE-12).
        var (image, delta, info, converted) = await _documents
            .DecodeToSurfaceAsync(path, kind, source, progress, ct)
            .ConfigureAwait(false);
        ImmutableArray<ImportWarning> warnings;
        try
        {
            warnings = DocumentManager.BuildWarnings(path, info, converted);
        }
        catch
        {
            // Decode succeeded but assembly failed: free the freshly-decoded tiles before the exception
            // escapes, exactly as OpenAsync does when revision assembly throws.
            delta.ReleaseAfters();
            delta.Dispose();
            throw;
        }

        // The Before pre-images are uniform here (no-op); the Afters keep their fresh reference, which is
        // the one PlacedSourceResult.Dispose later drops. Mirrors ClipboardCodec.DecodePng. This sits
        // OUTSIDE the guarded window on purpose, as it does in OpenAsync: once the Afters are handed off,
        // a throw that re-entered the catch would ReleaseAfters over tiles the result now owns.
        delta.Dispose();
        return new PlacedSourceResult(image.Surface, warnings);
    }

    /// <summary>
    /// The initial placement for a newly placed source: fit it inside the canvas, then centre it. The
    /// scale is clamped at 1 so a source smaller than the canvas is centred at its own size — upscaling on
    /// Place would invent detail the file does not have.
    /// </summary>
    public static Matrix3x2D CenterAndFit(SizeI source, SizeI canvas)
    {
        if (source.Width <= 0 || source.Height <= 0)
            throw new ArgumentOutOfRangeException(nameof(source), "A placed source has no area to fit.");

        double scale = Math.Min(1.0, Math.Min((double)canvas.Width / source.Width, (double)canvas.Height / source.Height));
        double tx = (canvas.Width - (source.Width * scale)) / 2.0;
        double ty = (canvas.Height - (source.Height * scale)) / 2.0;
        return Matrix3x2D.Translation(tx, ty) * Matrix3x2D.Scale(scale, scale);
    }
}
