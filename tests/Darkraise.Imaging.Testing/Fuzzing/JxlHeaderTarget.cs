using Darkraise.Imaging.Codecs.JpegXl.Bitstream;
using Darkraise.Imaging.Metadata;
using Darkraise.Imaging.Metadata.Jxl;

namespace Darkraise.Imaging.Testing.Fuzzing;

/// <summary>
/// The <c>jxl-header</c> target: the whole input is a JPEG XL codestream. It decodes the header and the ICC stream,
/// encodes the decoded profile into the codestream again and decodes it, which must give the same profile.
/// </summary>
public static class JxlHeaderTarget
{
    public static FuzzTarget Target { get; } =
        new(
            "jxl-header",
            ["Darkraise.Imaging.Metadata", "Darkraise.Imaging.Codecs.JpegXl"],
            MetadataReadTarget.Sources("JxlHeaderTarget.cs"),
            MetadataReadTarget.Budgets,
            "jxl-header.dict",
            false,
            Run
        );

    private static void Run(ReadOnlyMemory<byte> input, FuzzContext context)
    {
        if (input.Length > MetadataReadTarget.MaxFileBytes)
            return;
        context.CancellationToken.ThrowIfCancellationRequested();
        JxlHeaderInfo info = JxlHeader.Read(input, MetadataLimits.Default.ToJxl());
        if (info.Icc is not { } icc)
            return;
        byte[] rewritten = JxlHeaderWriter.Replace(input.Span, info, icc);
        byte[]? again = JxlHeader.Read(rewritten, MetadataLimits.Default.ToJxl()).Icc;
        if (again is null || !again.AsSpan().SequenceEqual(icc))
            throw new InvalidOperationException("The encoded ICC stream decodes to another profile.");
    }
}
