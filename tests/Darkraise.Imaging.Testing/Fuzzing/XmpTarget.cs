using Darkraise.Imaging.Metadata;
using Darkraise.Imaging.Metadata.Xmp;

namespace Darkraise.Imaging.Testing.Fuzzing;

/// <summary>
/// The <c>xmp</c> target: the whole input is an XMP packet. It parses it, serialises the model and parses that again,
/// which must give the same model.
/// </summary>
public static class XmpTarget
{
    public static FuzzTarget Target { get; } =
        new(
            "xmp",
            ["Darkraise.Imaging.Metadata"],
            MetadataReadTarget.Sources("XmpTarget.cs"),
            MetadataReadTarget.Budgets,
            "xmp.dict",
            false,
            Run
        );

    private static void Run(ReadOnlyMemory<byte> input, FuzzContext context)
    {
        if (input.Length > MetadataReadTarget.MaxFileBytes)
            return;
        var strict = new MetadataReadOptions { Strict = true };
        XmpPacket? packet = XmpReader.Read(input.Span, strict, [], context.CancellationToken);
        if (packet is null)
            return;
        byte[] written = XmpWriter.Write(packet, padding: 0);
        XmpPacket again =
            XmpReader.Read(written, strict, [], context.CancellationToken)
            ?? throw new InvalidOperationException("The serialised packet does not parse.");
        if (!XmpWriter.Write(again, padding: 0).AsSpan().SequenceEqual(written))
            throw new InvalidOperationException("Parsing the serialised packet gives another model.");
    }
}
