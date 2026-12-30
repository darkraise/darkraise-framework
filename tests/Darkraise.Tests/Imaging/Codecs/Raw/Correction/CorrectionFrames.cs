using System.Buffers.Binary;
using System.Runtime.InteropServices;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Formats.Raw;
using Darkraise.Imaging.Formats.Raw.Correction;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Tests.Imaging.Codecs.Raw.Correction;

// Frames, pictures and opcode lists for the correction tests: from a corpus case's own tags, or by hand.
internal static class CorrectionFrames
{
    public static readonly RawLevels Identity = new() { Black = [0], White = [65535] };

    // The frame a DNG reader makes of an uncompressed case. The list-3 cases have three channels and default levels.
    public static RawFrame FromCase(RawCorpusCase sample)
    {
        int width = (int)sample.Values(256)[0];
        int height = (int)sample.Values(257)[0];
        int channels = (int)sample.Values(277)[0];
        bool isFloat = sample.Values(339) is [3, ..];
        ulong[] area = sample.Values(50829);
        RectI active = area is [var top, var left, var bottom, var right]
            ? new RectI((int)left, (int)top, (int)(right - left), (int)(bottom - top))
            : new RectI(0, 0, width, height);
        ulong[] repeat = sample.Values(50713);
        double[] black = Doubles(sample, 50714);
        ulong[] table = sample.Values(50712);
        var levels = new RawLevels
        {
            Table = table.Length == 0 ? null : [.. table.Select(value => (ushort)value)],
            BlackRows = repeat is [var rows, _] ? (int)rows : 1,
            BlackColumns = repeat is [_, var columns] ? (int)columns : 1,
            Black = black.Length == 0 ? new double[channels] : black,
            BlackDeltaColumns = Doubles(sample, 50715) is { Length: > 0 } across ? across : null,
            BlackDeltaRows = Doubles(sample, 50716) is { Length: > 0 } down ? down : null,
            White = Doubles(sample, 50717) is { Length: > 0 } white
                ? white
                : [.. Enumerable.Repeat(isFloat ? 1.0 : 65535.0, channels)],
        };
        RawFrameFacts facts = Facts(active, levels) with
        {
            Mosaic = channels == 1 ? new RawMosaic(2, 2, sample.Bytes(33422)) : null,
            StoredCorrections = Corrections(sample, 51008, 1, channels),
            LinearCorrections = Corrections(sample, 51009, 2, channels),
            PictureCorrections = Corrections(sample, 51022, 3, 3),
        };
        return isFloat
            ? Frame(width, height, channels, facts, sample.StoredFloats())
            : Frame(width, height, channels, facts, sample.StoredSamples());
    }

    public static RawFrameFacts Facts(RectI active, RawLevels levels) =>
        new()
        {
            ActiveArea = active,
            Crop = new RectI(0, 0, active.Width, active.Height),
            Levels = levels,
            Color = default,
        };

    public static RawFrame Frame(int width, int height, int channels, RawFrameFacts facts, ushort[] samples)
    {
        RawFrame frame = RawFrame.Create(width, height, channels, false, facts, DecodeLimits.Default);
        for (int y = 0; y < height; y++)
            samples.AsSpan(y * width * channels, width * channels).CopyTo(frame.Row(y));
        return frame;
    }

    public static RawFrame Frame(int width, int height, int channels, RawFrameFacts facts, float[] samples)
    {
        RawFrame frame = RawFrame.Create(width, height, channels, true, facts, DecodeLimits.Default);
        for (int y = 0; y < height; y++)
            samples.AsSpan(y * width * channels, width * channels).CopyTo(frame.FloatRow(y));
        return frame;
    }

    public static RawPicture Picture(int width, int height, int channels, ReadOnlySpan<ushort> samples, RawMosaic? mosaic = null)
    {
        byte[] buffer = CodecBuffers.Rent(samples.Length * sizeof(ushort));
        MemoryMarshal.AsBytes(samples).CopyTo(buffer);
        return new RawPicture(buffer, 0, width * channels * sizeof(ushort), width, height, channels, mosaic);
    }

    public static ushort[] Samples(RawPicture picture)
    {
        var samples = new ushort[picture.Width * picture.Height * picture.Channels];
        for (int y = 0; y < picture.Height; y++)
            picture.Row(y).CopyTo(samples.AsSpan(y * picture.Width * picture.Channels));
        return samples;
    }

    // Runs one list on a picture and gives back its samples.
    public static ushort[] Run(RawPicture picture, int list, byte[] data, int workers = 1)
    {
        using RawPicture result = Apply(
            picture,
            DngOpcodeList.Parse(data, list, picture.Channels),
            RawCorpusCase.Context(workers)
        );
        return Samples(result);
    }

    // Runs corrections on a picture that has its whole buffer, with nothing held beside it.
    public static RawPicture Apply(RawPicture picture, IReadOnlyList<RawCorrection> corrections, RawDecodeContext context) =>
        RawLinearizer.Apply(
            picture,
            corrections,
            context,
            (long)picture.Width * picture.Height * picture.Channels * sizeof(ushort)
        );

    public static byte[] List(params (uint Id, uint Flags, byte[] Parameters)[] opcodes) =>
        [
            .. Numbers((uint)opcodes.Length),
            .. opcodes.SelectMany(opcode =>
                (byte[])
                    [
                        .. Numbers(opcode.Id, opcode.Id == 14 ? 0x01060000u : 0x01030000u, opcode.Flags),
                        .. Numbers((uint)opcode.Parameters.Length),
                        .. opcode.Parameters,
                    ]
            ),
        ];

    // Big-endian: uint as LONG, ushort as SHORT, float and double as they are.
    public static byte[] Numbers(params object[] values)
    {
        var bytes = new List<byte>();
        Span<byte> one = stackalloc byte[8];
        foreach (object value in values)
        {
            int size;
            switch (value)
            {
                case uint number:
                    BinaryPrimitives.WriteUInt32BigEndian(one, number);
                    size = 4;
                    break;
                case ushort number:
                    BinaryPrimitives.WriteUInt16BigEndian(one, number);
                    size = 2;
                    break;
                case float number:
                    BinaryPrimitives.WriteSingleBigEndian(one, number);
                    size = 4;
                    break;
                case double number:
                    BinaryPrimitives.WriteDoubleBigEndian(one, number);
                    size = 8;
                    break;
                default:
                    throw new ArgumentException($"{value.GetType()} is no type of an opcode list");
            }

            bytes.AddRange(one[..size]);
        }

        return [.. bytes];
    }

    public static byte[] Area(
        uint top,
        uint left,
        uint bottom,
        uint right,
        uint plane = 0,
        uint planes = 1,
        uint rowPitch = 1,
        uint columnPitch = 1
    ) => Numbers(top, left, bottom, right, plane, planes, rowPitch, columnPitch);

    private static double[] Doubles(RawCorpusCase sample, ushort tag)
    {
        (var reader, var ifd) = sample.OpenDirectory();
        return ifd.Find(tag) is { } entry ? reader.ReadDoubles(entry) : [];
    }

    private static IReadOnlyList<RawCorrection> Corrections(RawCorpusCase sample, ushort tag, int list, int channels) =>
        sample.Bytes(tag) is { Length: > 0 } data ? DngOpcodeList.Parse(data, list, channels) : [];
}
