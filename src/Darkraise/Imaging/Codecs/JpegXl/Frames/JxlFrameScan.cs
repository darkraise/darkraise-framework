// Origin: https://github.com/libjxl/libjxl/blob/v0.11.2/lib/jxl/decode.cc
// Version: libjxl 0.11.2, ported to C#.
// Licence: BSD 3-Clause, with Google's patent grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Codecs.JpegXl.Bitstream;
using Darkraise.Imaging.Codecs.JpegXl.Container;
using Darkraise.IO;

namespace Darkraise.Imaging.Codecs.JpegXl.Frames;

// One frame's header and table of contents; its sections start at SectionsOffset in the codestream and end at End.
internal sealed record JxlFrame(
    JxlFrameHeader Header,
    JxlFrameDimensions Dimensions,
    JxlToc Toc,
    long Offset,
    long SectionsOffset
)
{
    public long End => SectionsOffset + Toc.Total;

    // With coalescing on, as libjxl decodes by default, a frame is shown when it is the last or lasts a while; the
    // zero-duration frames before it are its layers.
    public bool IsDisplayed => !Header.IsPreview && (Header.IsLast || Header.Duration > 0);
}

// Every frame header and TOC of a codestream, read without any section data (§C, decode.cc's frame loop).
internal sealed record JxlFrameScan(JxlFrame? Preview, IReadOnlyList<JxlFrame> Frames)
{
    public IEnumerable<JxlFrame> Displayed => Frames.Where(frame => frame.IsDisplayed);

    public static JxlFrameScan Read(
        JxlCodestream codestream,
        JxlHeaderInfo header,
        DecodeLimits limits,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(codestream);
        ArgumentNullException.ThrowIfNull(header);
        ArgumentNullException.ThrowIfNull(limits);
        var codec = header.Codec;
        long offset = header.FirstFrameOffset;
        JxlFrame? preview = null;
        if (codec.Image.PreviewSize is not null)
        {
            preview = ReadFrame(codestream, codec, offset, isPreview: true, limits);
            offset = preview.End;
        }

        var frames = new List<JxlFrame>();
        while (true)
        {
            JxlCheckpoints.Check(JxlCheckpoint.FrameHeader, frames.Count, cancellationToken);
            if (frames.Count >= limits.MaxFrames)
            {
                throw new LimitExceededException(
                    $"The JPEG XL codestream has more than {limits.MaxFrames} frames, the MaxFrames limit."
                );
            }

            var frame = ReadFrame(codestream, codec, offset, isPreview: false, limits);
            frames.Add(frame);
            if (frame.Header.IsLast)
            {
                return new JxlFrameScan(preview, frames);
            }

            offset = frame.End;
        }
    }

    // Refuses a size over the limits, a size too large for an int included.
    public static void CheckSize(DecodeLimits limits, long width, long height)
    {
        ArgumentNullException.ThrowIfNull(limits);
        if (width > int.MaxValue || height > int.MaxValue)
        {
            throw new LimitExceededException($"The JPEG XL image declares {width} x {height} pixels.");
        }

        limits.CheckImage((int)width, (int)height);
    }

    private static JxlFrame ReadFrame(
        JxlCodestream codestream,
        JxlCodecMetadata codec,
        long offset,
        bool isPreview,
        DecodeLimits limits
    )
    {
        if (offset >= codestream.Length)
        {
            throw new MalformedFileException($"The JPEG XL codestream ends at byte {offset}, before its last frame.");
        }

        var reader = codestream.ReaderAt(offset);
        var header = JxlFrameHeader.Read(JxlFields.Reading(reader), codec, isPreview);
        var dimensions = header.Dimensions(codec);
        CheckSize(limits, dimensions.XSizeUpsampledPadded, dimensions.YSizeUpsampledPadded);
        var toc = JxlToc.Read(reader, JxlToc.Entries(dimensions, header.Passes.NumPasses), new JxlDecodeBudget(limits));
        if (
            header.Encoding == JxlFrameEncoding.VarDct
            && !header.ChromaSubsampling.Is444
            && (header.Flags & JxlFrameHeader.SkipAdaptiveDcSmoothing) == 0
        )
        {
            throw new MalformedFileException("A JPEG XL VarDCT frame subsamples chroma with adaptive DC smoothing on.");
        }

        long sections = offset + (reader.Position >> 3);
        var frame = new JxlFrame(header, dimensions, toc, offset, sections);
        if (frame.End > codestream.Length)
        {
            throw new MalformedFileException(
                $"A JPEG XL frame's sections end at byte {frame.End}, past the codestream's {codestream.Length} bytes."
            );
        }

        return frame;
    }
}
