// Origin: https://github.com/libjxl/libjxl/blob/v0.11.2/lib/jxl/enc_modular.cc
// Version: libjxl 0.11.2, ported to C#.
// Licence: BSD 3-Clause, with Google's patent grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Codecs.JpegXl.Encoding.Modular;

namespace Darkraise.Imaging.Codecs.JpegXl.Encoding.VarDct;

// The two modular streams of a DC group, AddVarDCTDC's and AddACMetadata's images.
internal static class JxlDcStreams
{
    // Channels Y, X and B of the quantised DC, each at its own size.
    public static JxlModularStream Dc(JxlVarDctState state, int dcGroup, CancellationToken cancellationToken)
    {
        JxlBlockRect blocks = state.DcGroupBlocks(dcGroup);
        var subsampling = state.Header.ChromaSubsampling;
        var image = new JxlEncodeImage(blocks.Width, blocks.Height, bitDepth: 8);
        foreach (int c in (ReadOnlySpan<int>)[1, 0, 2])
        {
            int hshift = subsampling.HShift(c);
            int vshift = subsampling.VShift(c);
            var rect = new JxlBlockRect(blocks.X >> hshift, blocks.Y >> vshift, blocks.Width >> hshift, blocks.Height >> vshift);
            image.Channels.Add(Copy<int>(state.Dc[c], state.XBlocks >> hshift, rect, shift: 0, cancellationToken));
        }

        return new JxlModularStream(JxlStreamLayout.VarDctDc(dcGroup), JxlModularStreamKind.VarDctDc, image);
    }

    // The colour correlation tiles of X and B; a column per transform, its strategy above its quant field less one; the
    // sharpness of every block.
    public static JxlModularStream AcMetadata(
        JxlVarDctState state,
        JxlStreamLayout layout,
        int dcGroup,
        CancellationToken cancellationToken
    )
    {
        JxlBlockRect blocks = state.DcGroupBlocks(dcGroup);
        var tiles = new JxlBlockRect(blocks.X >> 3, blocks.Y >> 3, (blocks.Width + 7) >> 3, (blocks.Height + 7) >> 3);
        int transforms = CountTransforms(state, dcGroup);
        int[] metadata = new int[2 * transforms];
        int next = 0;
        for (int y = 0; y < blocks.Height; y++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            int row = ((blocks.Y + y) * state.XBlocks) + blocks.X;
            for (int at = row; at < row + blocks.Width; at++)
            {
                if ((state.Strategy[at] & 1) != 0)
                {
                    metadata[next] = state.Strategy[at] >> 1;
                    metadata[transforms + next] = state.QuantField[at] - 1;
                    next++;
                }
            }
        }

        var image = new JxlEncodeImage(blocks.Width, blocks.Height, bitDepth: 8);
        image.Channels.Add(Copy<sbyte>(state.YToX, state.TilesX, tiles, shift: 3, cancellationToken));
        image.Channels.Add(Copy<sbyte>(state.YToB, state.TilesX, tiles, shift: 3, cancellationToken));
        image.Channels.Add(new JxlEncodeChannel(transforms, 2, 0, 0, metadata));
        image.Channels.Add(Copy<byte>(state.EpfSharpness, state.XBlocks, blocks, shift: 0, cancellationToken));
        return new JxlModularStream(layout.AcMetadata(dcGroup), JxlModularStreamKind.AcMetadata, image);
    }

    // ac_metadata_size: the transforms whose first block is in the DC group; at least one.
    public static int CountTransforms(JxlVarDctState state, int dcGroup)
    {
        JxlBlockRect blocks = state.DcGroupBlocks(dcGroup);
        int count = 0;
        for (int y = blocks.Y; y < blocks.Y + blocks.Height; y++)
        {
            foreach (byte strategy in state.Strategy.AsSpan((y * state.XBlocks) + blocks.X, blocks.Width))
            {
                count += strategy & 1;
            }
        }

        return count;
    }

    private static JxlEncodeChannel Copy<T>(
        ReadOnlySpan<T> plane,
        int stride,
        JxlBlockRect rect,
        int shift,
        CancellationToken cancellationToken
    )
        where T : unmanaged, System.Numerics.IBinaryInteger<T>
    {
        var channel = new JxlEncodeChannel(rect.Width, rect.Height, shift, shift, new int[rect.Width * rect.Height]);
        for (int y = 0; y < rect.Height; y++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ReadOnlySpan<T> source = plane.Slice(((rect.Y + y) * stride) + rect.X, rect.Width);
            Span<int> target = channel.Row(y);
            for (int x = 0; x < source.Length; x++)
            {
                target[x] = int.CreateTruncating(source[x]);
            }
        }

        return channel;
    }
}
