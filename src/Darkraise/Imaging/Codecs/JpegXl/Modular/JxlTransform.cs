// Origin: https://github.com/libjxl/libjxl/blob/v0.11.2/lib/jxl/modular/transform/transform.cc
// Version: libjxl 0.11.2, ported to C#.
// Licence: BSD 3-Clause, with Google's patent grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Codecs.JpegXl.Bitstream;
using Darkraise.Imaging.Codecs.JpegXl.Frames;

namespace Darkraise.Imaging.Codecs.JpegXl.Modular;

internal enum JxlTransformId
{
    Rct = 0,
    Palette = 1,
    Squeeze = 2,
}

// SqueezeParams: one squeeze step over channels BeginC to BeginC + NumC - 1.
internal sealed record JxlSqueezeParams(bool Horizontal, bool InPlace, int BeginC, int NumC)
{
    public static JxlSqueezeParams Read(JxlFields fields)
    {
        bool horizontal = fields.Bool(false);
        bool inPlace = fields.Bool(false);
        uint beginC = fields.U32(
            JxlU32.BitsOffset(3, 0),
            JxlU32.BitsOffset(6, 8),
            JxlU32.BitsOffset(10, 72),
            JxlU32.BitsOffset(13, 1096),
            0
        );
        uint numC = fields.U32(JxlU32.Val(1), JxlU32.Val(2), JxlU32.Val(3), JxlU32.BitsOffset(4, 4), 2);
        return new JxlSqueezeParams(horizontal, inPlace, (int)beginC, (int)numC);
    }
}

// Transform: a reversible change of a modular image's channels. MetaApply gives the channel list the stream codes;
// Inverse turns the decoded channels back.
internal sealed class JxlTransform
{
    private const int MaxRctType = 42;

    private JxlTransform(JxlTransformId id) => Id = id;

    public JxlTransformId Id { get; }

    public int BeginC { get; private init; }

    public int RctType { get; private init; }

    public int NumC { get; private init; }

    public int NbColors { get; private init; }

    public int NbDeltas { get; private init; }

    public JxlPredictor Predictor { get; private init; }

    // Filled with the default steps by MetaApply when the stream lists none.
    public List<JxlSqueezeParams> Squeezes { get; } = [];

    public static JxlTransform Read(JxlBitReader reader)
    {
        var fields = JxlFields.Reading(reader);
        uint id = fields.U32(JxlU32.Val(0), JxlU32.Val(1), JxlU32.Val(2), JxlU32.Val(3), 0);
        if (id > (uint)JxlTransformId.Squeeze)
        {
            throw new MalformedFileException("A JPEG XL modular transform has an invalid id.");
        }

        var kind = (JxlTransformId)id;
        uint beginC = 0;
        if (kind is JxlTransformId.Rct or JxlTransformId.Palette)
        {
            beginC = fields.U32(
                JxlU32.BitsOffset(3, 0),
                JxlU32.BitsOffset(6, 8),
                JxlU32.BitsOffset(10, 72),
                JxlU32.BitsOffset(13, 1096),
                0
            );
        }

        uint rctType = 6;
        if (kind == JxlTransformId.Rct)
        {
            rctType = fields.U32(JxlU32.Val(6), JxlU32.BitsOffset(2, 0), JxlU32.BitsOffset(4, 2), JxlU32.BitsOffset(6, 10), 6);
            if (rctType >= MaxRctType)
            {
                throw new MalformedFileException("A JPEG XL RCT transform has an invalid type.");
            }
        }

        uint numC = 3,
            nbColors = 256,
            nbDeltas = 0,
            predictor = 0;
        if (kind == JxlTransformId.Palette)
        {
            numC = fields.U32(JxlU32.Val(1), JxlU32.Val(3), JxlU32.Val(4), JxlU32.BitsOffset(13, 1), 3);
            nbColors = fields.U32(
                JxlU32.BitsOffset(8, 0),
                JxlU32.BitsOffset(10, 256),
                JxlU32.BitsOffset(12, 1280),
                JxlU32.BitsOffset(16, 5376),
                256
            );
            nbDeltas = fields.U32(
                JxlU32.Val(0),
                JxlU32.BitsOffset(8, 1),
                JxlU32.BitsOffset(10, 257),
                JxlU32.BitsOffset(16, 1281),
                0
            );
            predictor = fields.Bits(4, 0);
            if (predictor > (uint)JxlPredictor.Average4)
            {
                throw new MalformedFileException("A JPEG XL palette transform has an invalid predictor.");
            }
        }

        var transform = new JxlTransform(kind)
        {
            BeginC = (int)beginC,
            RctType = (int)rctType,
            NumC = (int)numC,
            NbColors = (int)nbColors,
            NbDeltas = (int)nbDeltas,
            Predictor = (JxlPredictor)predictor,
        };
        if (kind == JxlTransformId.Squeeze)
        {
            uint count = fields.U32(JxlU32.Val(0), JxlU32.BitsOffset(4, 1), JxlU32.BitsOffset(6, 9), JxlU32.BitsOffset(8, 41), 0);
            for (uint i = 0; i < count; i++)
            {
                transform.Squeezes.Add(JxlSqueezeParams.Read(fields));
            }
        }

        return transform;
    }

    // A delta palette whose predictor keeps state for every sample, the one transform far dearer than the others.
    public bool PredictsWeighted => Id == JxlTransformId.Palette && NbDeltas > 0 && Predictor == JxlPredictor.Weighted;

    // Returns the samples undoing the transform writes.
    public long MetaApply(JxlModularImage image, JxlDecodeBudget budget)
    {
        switch (Id)
        {
            case JxlTransformId.Rct:
                CheckEqualChannels(image, BeginC, BeginC + 2);
                return 3 * Samples(image.Channels[BeginC]);
            case JxlTransformId.Squeeze:
                return JxlSqueeze.MetaSqueeze(image, Squeezes, budget);
            default:
                CheckEqualChannels(image, BeginC, BeginC + NumC - 1);
                long samples = NumC * Samples(image.Channels[BeginC]);
                JxlPalette.MetaPalette(image, BeginC, BeginC + NumC - 1, NbColors, NbDeltas, budget);
                return samples;
        }

        static long Samples(JxlChannel channel) => (long)channel.Width * channel.Height;
    }

    public void Inverse(JxlModularImage image, JxlWpHeader wpHeader, JxlDecodeBudget budget, CancellationToken cancellationToken)
    {
        switch (Id)
        {
            case JxlTransformId.Rct:
                JxlRct.Inverse(image, BeginC, RctType, cancellationToken);
                break;
            case JxlTransformId.Squeeze:
                JxlSqueeze.InvSqueeze(image, Squeezes, budget, cancellationToken);
                break;
            default:
                JxlPalette.InvPalette(image, BeginC, NbDeltas, Predictor, wpHeader, budget, cancellationToken);
                break;
        }
    }

    // CheckEqualChannels: channels c1 to c2 exist, are all meta or all not, and share size and shifts.
    public static void CheckEqualChannels(JxlModularImage image, long c1, long c2)
    {
        var channels = image.Channels;
        if (c1 > channels.Count || c2 >= channels.Count || c2 < c1)
        {
            throw new MalformedFileException($"A JPEG XL modular transform names channels {c1} to {c2} of {channels.Count}.");
        }

        if (c1 < image.MetaChannels && c2 >= image.MetaChannels)
        {
            throw new MalformedFileException("A JPEG XL modular transform mixes meta and image channels.");
        }

        var first = channels[(int)c1];
        for (int c = (int)c1 + 1; c <= c2; c++)
        {
            var other = channels[c];
            if (
                first.Width != other.Width
                || first.Height != other.Height
                || first.HShift != other.HShift
                || first.VShift != other.VShift
            )
            {
                throw new MalformedFileException("A JPEG XL modular transform covers channels of different sizes.");
            }
        }
    }
}
