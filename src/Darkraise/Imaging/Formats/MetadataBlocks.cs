namespace Darkraise.Imaging.Formats;

/// <summary>
/// The EXIF and XMP blocks of a frame as BYTES (doc 10's <c>metadata/exif.bin</c> and
/// <c>metadata/xmp.xml</c> container entries).
/// </summary>
/// <remarks>
/// ⚠ These are the raw serialised blocks, not a container carrying them: a <c>.dfp</c> entry has to mean
/// what doc 10 says it means, so another tool can read it. <c>InitializeFromBlockReader</c> — the call the
/// same-container copy path uses — only ever moves a whole store from one frame to another and can never
/// hand back bytes, which is why this goes through the per-block persist seam instead.
/// </remarks>
public readonly record struct MetadataBlocks(byte[]? Exif, byte[]? Xmp)
{
    /// <summary>Whether there is neither EXIF nor XMP.</summary>
    public bool IsEmpty => Exif is null && Xmp is null;
}
