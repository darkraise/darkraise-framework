// Origin: https://github.com/uclouvain/openjpeg/blob/v2.5.4/src/lib/openjp2/tcd.c, src/lib/openjp2/t1.c
// Version: OpenJPEG 2.5.4, ported to C#.
// Licence: BSD 2-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Runtime.InteropServices;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Codecs.Jpeg2000;

// One code-block as BlockEncoder left it. passes, in the methods: how many of its first passes, 0 to Passes.Length.
internal readonly record struct CodedBlock(byte[] Data, EncodedPass[] Passes, int BitPlanes)
{
    internal int BytesOf(int passes) => passes == 0 ? 0 : Passes[passes - 1].Rate;

    internal double DistortionOf(int passes) => passes == 0 ? 0 : Passes[passes - 1].Distortion;
}

// A tile's coded blocks, in the order TileLayout numbers them, and the layers they are shared out to.
internal sealed class CodedTile
{
    private readonly byte[][] _layerEnds;

    internal CodedTile(TileLayout layout, int layers)
    {
        Layout = layout;
        Blocks = new CodedBlock[layout.BlockCount];
        _layerEnds = new byte[layers][];
        for (int i = 0; i < layers; i++)
            _layerEnds[i] = new byte[layout.BlockCount];
    }

    internal TileLayout Layout { get; }

    internal CodedBlock[] Blocks { get; }

    // The error all passes of all blocks take away (distotile).
    internal double Distortion { get; set; }

    // For each block, how many of its passes the layers up to and with layer hold.
    internal Span<byte> PassesThrough(int layer) => _layerEnds[layer];

    internal int PassesBefore(int layer, int block) => layer == 0 ? 0 : _layerEnds[layer - 1][block];
}

// Samples to coded blocks. One encode owns an instance; it holds the planes of the components it transforms together,
// three at most, and only until their blocks are coded.
internal sealed class TileEncoder(IReadOnlyList<CodestreamComponent> components, TileCoding coding, ComponentReader reader)
{
    private readonly BlockEncoder _blockEncoder = new();

    internal CodedTile Encode(TileLayout layout, CancellationToken cancellationToken)
    {
        var tile = new CodedTile(layout, coding.Layers);
        int next = 0;
        if (coding.MultiComponentTransform)
        {
            Encode(tile, 0, 3, cancellationToken);
            next = 3;
        }

        for (; next < components.Count; next++)
            Encode(tile, next, 1, cancellationToken);
        return tile;
    }

    // Codes count components from first on, transformed together when they are three.
    private void Encode(CodedTile tile, int first, int count, CancellationToken cancellationToken)
    {
        var planes = new byte[]?[count];
        try
        {
            for (int i = 0; i < count; i++)
            {
                RectI area = tile.Layout.Components[first + i].Plane;
                planes[i] = CodecBuffers.Rent(area.Width * area.Height * sizeof(int));
                Read(first + i, area, Samples(i));
            }

            bool isReversible = coding.Components[first].Reversible;
            if (count == 3 && isReversible)
                ComponentTransform.ForwardReversible(Samples(0), Samples(1), Samples(2));
            else if (count == 3)
                ComponentTransform.ForwardIrreversible(
                    MemoryMarshal.Cast<int, float>(Samples(0)),
                    MemoryMarshal.Cast<int, float>(Samples(1)),
                    MemoryMarshal.Cast<int, float>(Samples(2))
                );

            for (int i = 0; i < count; i++)
            {
                Span<int> plane = Samples(i);
                TileComponentLayout layout = tile.Layout.Components[first + i];
                if (layout.Coding.Reversible)
                    Wavelet.Forward53(plane, layout, cancellationToken);
                else
                    Wavelet.Forward97(MemoryMarshal.Cast<int, float>(plane), layout, cancellationToken);
                double norm = count == 3 ? ComponentTransform.Norm(isReversible, i) : 1;
                EncodeBlocks(tile, layout, plane, norm, cancellationToken);
                CodecBuffers.Return(planes[i]!);
                planes[i] = null;
            }
        }
        finally
        {
            foreach (byte[]? plane in planes)
                if (plane is not null)
                    CodecBuffers.Return(plane);
        }

        Span<int> Samples(int index)
        {
            RectI area = tile.Layout.Components[first + index].Plane;
            return MemoryMarshal.Cast<byte, int>(planes[index].AsSpan())[..(area.Width * area.Height)];
        }
    }

    // The component's samples, level shifted; for an irreversible one the bits of floats.
    private void Read(int component, RectI area, Span<int> samples)
    {
        reader(component, area, samples);
        ComponentTransform.ShiftFromSamples(samples, components[component]);
        if (coding.Components[component].Reversible)
            return;
        Span<float> coefficients = MemoryMarshal.Cast<int, float>(samples);
        for (int i = 0; i < samples.Length; i++)
            coefficients[i] = samples[i];
    }

    private void EncodeBlocks(
        CodedTile tile,
        TileComponentLayout component,
        ReadOnlySpan<int> plane,
        double norm,
        CancellationToken cancellationToken
    )
    {
        int stride = component.Plane.Width;
        for (int r = 0; r < component.Resolutions.Count; r++)
            foreach (BandLayout band in component.Resolutions[r].Bands)
            {
                var weight = new BlockWeight(
                    band.Orientation,
                    component.Coding.Levels - r,
                    component.Coding.Reversible,
                    band.StepSize,
                    norm
                );
                foreach (PrecinctLayout precinct in band.Precincts)
                    for (int i = 0; i < precinct.BlocksWide * precinct.BlocksHigh; i++)
                    {
                        int block = precinct.FirstBlock + i;
                        Jpeg2000Checkpoints.Check(Jpeg2000Checkpoint.Block, block, cancellationToken);
                        RectI area = band.BlockArea(precinct, i);
                        int start = (band.PlaneY + area.Y - band.Area.Y) * stride + band.PlaneX + area.X - band.Area.X;
                        tile.Distortion += _blockEncoder.Encode(
                            plane[start..],
                            stride,
                            area.Width,
                            area.Height,
                            weight,
                            component.Coding.Style
                        );
                        tile.Blocks[block] = new CodedBlock(
                            _blockEncoder.Data.ToArray(),
                            _blockEncoder.Passes.ToArray(),
                            _blockEncoder.BitPlanes
                        );
                    }
            }
    }
}
