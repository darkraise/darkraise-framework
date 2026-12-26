// Origin: https://github.com/libjxl/libjxl/blob/v0.11.2/lib/jxl/modular/modular_image.h
// Version: libjxl 0.11.2, ported to C#.
// Licence: BSD 3-Clause, with Google's patent grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Codecs.JpegXl.Frames;

namespace Darkraise.Imaging.Codecs.JpegXl.Modular;

// One channel of a modular image: Width x Height samples, its size about the image's shifted right by HShift and VShift
// (-1 for a palette). Its samples are allocated once the transforms have settled its size, as libjxl's shrink()
// reallocates them.
internal sealed class JxlChannel
{
    private int[]? _pixels;

    private JxlChannel(int width, int height, int hshift, int vshift)
    {
        Width = width;
        Height = height;
        HShift = hshift;
        VShift = vshift;
    }

    public int Width { get; private set; }

    public int Height { get; private set; }

    public int HShift { get; set; }

    public int VShift { get; set; }

    // Row-major, Width per row.
    public int[] Pixels => _pixels ?? throw new InvalidOperationException("The modular channel's samples are not allocated.");

    public static JxlChannel Create(int width, int height, int hshift, int vshift, JxlDecodeBudget budget)
    {
        var channel = Placeholder(width, height, hshift, vshift);
        channel.Allocate(budget);
        return channel;
    }

    public static JxlChannel Placeholder(int width, int height, int hshift, int vshift) => new(width, height, hshift, vshift);

    public void Allocate(JxlDecodeBudget budget) => _pixels ??= budget.Allocate<int>((long)Width * Height, "modular channel");

    // shrink(): a new size, its samples given back until they are allocated again.
    public void Resize(int width, int height, JxlDecodeBudget budget)
    {
        Release(budget);
        Width = width;
        Height = height;
    }

    public void Release(JxlDecodeBudget budget)
    {
        if (_pixels is not null)
        {
            budget.Release(_pixels);
            _pixels = null;
        }
    }

    public Span<int> Row(int y) => Pixels.AsSpan(y * Width, Width);
}

// A modular image: its channels, the first MetaChannels of which (palettes) are not image-sized, and the transforms
// its channels went through, undone last to first.
internal sealed class JxlModularImage(int width, int height, int bitDepth)
{
    public int Width { get; } = width;

    public int Height { get; } = height;

    public int BitDepth { get; } = bitDepth;

    public int MetaChannels { get; set; }

    public List<JxlChannel> Channels { get; } = [];

    public List<JxlTransform> Transforms { get; } = [];

    // undo_transforms.
    public void UndoTransforms(JxlWpHeader wpHeader, JxlDecodeBudget budget, CancellationToken cancellationToken)
    {
        while (Transforms.Count > 0)
        {
            JxlCheckpoints.Check(JxlCheckpoint.Transform, Transforms.Count, cancellationToken);
            Transforms[^1].Inverse(this, wpHeader, budget, cancellationToken);
            Transforms.RemoveAt(Transforms.Count - 1);
        }
    }

    // Removes a channel and gives its samples back.
    public void RemoveChannels(int index, int count, JxlDecodeBudget budget)
    {
        for (int i = index; i < index + count; i++)
        {
            Channels[i].Release(budget);
        }

        Channels.RemoveRange(index, count);
    }
}
