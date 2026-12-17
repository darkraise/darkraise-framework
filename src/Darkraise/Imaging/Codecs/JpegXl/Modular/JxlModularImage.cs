// Origin: https://github.com/libjxl/libjxl/blob/v0.11.2/lib/jxl/modular/modular_image.h
// Version: libjxl 0.11.2, ported to C#.
// Licence: BSD 3-Clause, with Google's patent grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Codecs.JpegXl.Frames;

namespace Darkraise.Imaging.Codecs.JpegXl.Modular;

// One channel of a modular image: Width x Height samples, its size about the image's shifted right by HShift and VShift.
internal sealed class JxlChannel
{
    private JxlChannel(int width, int height, int hshift, int vshift, int[] pixels)
    {
        Width = width;
        Height = height;
        HShift = hshift;
        VShift = vshift;
        Pixels = pixels;
    }

    public int Width { get; }

    public int Height { get; }

    public int HShift { get; }

    public int VShift { get; }

    // Row-major, Width per row.
    public int[] Pixels { get; }

    public static JxlChannel Create(int width, int height, int hshift, int vshift, JxlDecodeBudget budget) =>
        new(width, height, hshift, vshift, budget.Allocate<int>((long)width * height, "modular channel"));

    public Span<int> Row(int y) => Pixels.AsSpan(y * Width, Width);
}

// A modular image: its channels, the first MetaChannels of which (palettes) are not image-sized.
internal sealed class JxlModularImage(int width, int height, int bitDepth)
{
    public int Width { get; } = width;

    public int Height { get; } = height;

    public int BitDepth { get; } = bitDepth;

    public int MetaChannels { get; set; }

    public List<JxlChannel> Channels { get; } = [];
}
