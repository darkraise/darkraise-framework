namespace Darkraise.Archives.SevenZip;

/// <summary>A decoder of a folder: its method, its properties and how many streams go in and out.</summary>
internal sealed record SevenZipCoder(ulong Method, byte[] Properties, int Inputs, int Outputs, int FirstInput, int FirstOutput);

/// <summary>What 7z packs together: decoders bound to each other, and the entries their output holds.</summary>
internal sealed class SevenZipFolder
{
    internal const ulong AesMethod = 0x06F10701;

    internal required SevenZipCoder[] Coders { get; init; }

    /// <summary>For each input, the output that feeds it, or -1.</summary>
    internal required int[] Bound { get; init; }

    /// <summary>The inputs that come from the file, in the order of the packed streams.</summary>
    internal required int[] Packed { get; init; }

    internal required int MainOutput { get; init; }

    internal required int Outputs { get; init; }

    internal int FirstPacked { get; set; }

    internal long[] Sizes { get; set; } = [];

    internal uint? Crc { get; set; }

    /// <summary>The sizes and checksums of the entries.</summary>
    internal long[] PartSizes { get; set; } = [];

    internal uint?[] PartCrcs { get; set; } = [];

    internal long Size => Sizes[MainOutput];

    internal bool IsEncrypted => Coders.Any(coder => coder.Method == AesMethod);
}
