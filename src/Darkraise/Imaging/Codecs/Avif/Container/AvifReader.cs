// Origin: https://github.com/AOMediaCodec/libavif/blob/v1.4.2/src/read.c
// Version: libavif 1.4.2, ported to C#.
// Licence: BSD 2-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Codecs.Heif;
using Darkraise.IO.Containers;

namespace Darkraise.Imaging.Codecs.Avif.Container;

// The four fixed bytes of an AV1CodecConfigurationRecord (avifCodecConfigurationBox); the configOBUs after them are
// not read, as libavif does not read them.
internal readonly record struct Av1Config(
    int Profile,
    int Level,
    int Tier,
    bool HighBitdepth,
    bool TwelveBit,
    bool Monochrome,
    int SubsamplingX,
    int SubsamplingY,
    int ChromaSamplePosition
)
{
    public int Depth =>
        TwelveBit ? 12
        : HighBitdepth ? 10
        : 8;
}

// The AV1 item properties of an AVIF file: av1C (avifParseCodecConfiguration) and a1op (avifParseA1OPProperty), and
// the item checks of avifDecoderItemValidateProperties that concern them.
internal static class AvifReader
{
    // The item property types the AVIF codec understands beyond the layer's own (C13).
    public static readonly IReadOnlySet<string> UnderstoodProperties = new HashSet<string>(StringComparer.Ordinal)
    {
        "av1C",
        "a1op",
        "lsel",
        "a1lx",
    };

    // lsel's layer_id that selects none: the highest layer is shown.
    private const int AllLayers = 0xFFFF;

    // AV1's largest spatial layer.
    private const int MaxLayer = 3;

    // AV1's largest operating point index.
    private const int MaxOperatingPoint = 31;

    public static Av1Config ReadAv1C(ReadOnlySpan<byte> payload)
    {
        if (payload.Length < 4)
        {
            throw new MalformedFileException($"box 'av1C' holds {payload.Length} bytes; its record needs 4.");
        }

        if (payload[0] >> 7 != 1 || (payload[0] & 0x7F) != 1)
        {
            throw new MalformedFileException(
                $"box 'av1C' has marker {payload[0] >> 7} and version {payload[0] & 0x7F}; 1 and 1 are required."
            );
        }

        return new Av1Config(
            payload[1] >> 5,
            payload[1] & 0x1F,
            payload[2] >> 7,
            (payload[2] & 0x40) != 0,
            (payload[2] & 0x20) != 0,
            (payload[2] & 0x10) != 0,
            (payload[2] >> 3) & 1,
            (payload[2] >> 2) & 1,
            payload[2] & 3
        );
    }

    // avifDecoderItemOperatingPoint: a1op's index, else 0.
    public static int OperatingPoint(IReadOnlyList<HeifPropertyAssociation> properties)
    {
        foreach (HeifPropertyAssociation association in properties)
        {
            if (association.Property is HeifOtherProperty { Box.TypeName: "a1op", Payload: { } payload })
            {
                if (payload.Length < 1)
                {
                    throw new MalformedFileException("box 'a1op' holds no operating point.");
                }

                if (payload[0] > MaxOperatingPoint)
                {
                    throw new MalformedFileException($"box 'a1op' selects operating point {payload[0]}; AV1 has at most 32.");
                }

                return payload[0];
            }
        }

        return 0;
    }

    // The spatial layer lsel selects (avifParseLayerSelectorProperty), null for the highest.
    public static int? Layer(IReadOnlyList<HeifPropertyAssociation> properties)
    {
        foreach (HeifPropertyAssociation association in properties)
        {
            if (association.Property is not HeifOtherProperty { Box.TypeName: "lsel", Payload: { } payload })
                continue;
            if (payload.Length < 2)
                throw new MalformedFileException("box 'lsel' holds no layer.");
            int layer = System.Buffers.Binary.BinaryPrimitives.ReadUInt16BigEndian(payload);
            if (layer == AllLayers)
                return null;
            return layer <= MaxLayer
                ? layer
                : throw new MalformedFileException($"box 'lsel' selects layer {layer}; AV1 has at most 4.");
        }

        return null;
    }

    // avifDecoderItemValidateProperties for every coded item of the image: a grid's tiles share their av1C fields
    // (MIAF 7.3.11.4.1), and a pixi depth equals av1C's. A coded item that is not av01 is not this codec's.
    public static void Validate(HeifImageNode node)
    {
        switch (node)
        {
            case HeifCodedNode coded:
                Config(coded);
                break;
            case HeifGridNode grid:
                Av1Config? first = null;
                foreach (HeifImageNode tile in grid.Tiles)
                {
                    Validate(tile);
                    if (tile is not HeifCodedNode coded)
                    {
                        continue;
                    }

                    Av1Config config = Config(coded);
                    first ??= config;
                    if (config != first.Value)
                    {
                        throw new MalformedFileException(
                            $"the av1C fields of tile item {coded.ItemId} differ from those of grid {grid.ItemId}'s first tile."
                        );
                    }
                }

                break;
            case HeifIdentityNode identity:
                Validate(identity.Source);
                break;
        }
    }

    private static Av1Config Config(HeifCodedNode coded)
    {
        if (coded.Item.Type != "av01")
        {
            throw new UnsupportedFormatException(
                $"item {coded.ItemId} is of type '{coded.Item.Type}'; the AVIF codec decodes 'av01' items."
            );
        }

        Av1Config config = ReadAv1C(coded.Configuration);
        foreach (HeifPropertyAssociation association in coded.Properties)
        {
            if (association.Property is HeifPixi pixi && pixi.BitsPerChannel.Any(depth => depth != config.Depth))
            {
                throw new MalformedFileException(
                    $"item {coded.ItemId}'s pixi depths [{string.Join(", ", pixi.BitsPerChannel)}] differ from its av1C depth {config.Depth}."
                );
            }
        }

        return config;
    }
}
