// Origin: https://dechifro.org/dcraw/dcraw.c (parse_ciff)
// Version: 9.28, ported to C#.
// Licence: Copyright 1997-2018 Dave Coffin, free for all uses (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Text;
using Darkraise.Imaging.Formats.Raw.Cameras;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;

namespace Darkraise.Imaging.Formats.Raw.Canon;

/// <summary>Canon's CRW, the raw files of its cameras of 1999 to 2004.</summary>
internal sealed class CanonCrwReader : IRawFormatReader
{
    private const ushort RawData = 0x2005;
    private const ushort JpegData = 0x2007;
    private const ushort OldBalance = 0x0032;
    private const ushort MakeModel = 0x080A;
    private const ushort ShotInfo = 0x102A;
    private const ushort PowerShotBalance = 0x102C;
    private const ushort SensorInfo = 0x1031;
    private const ushort EosBalance = 0x10A9;
    private const ushort ImageInfo = 0x1810;
    private const ushort DecoderTable = 0x1835;
    private const ushort ModelId = 0x5834;

    /// <inheritdoc/>
    public IReadOnlyList<RawFileKind> Kinds { get; } = [RawFileKind.CanonCrw];

    /// <inheritdoc/>
    public RawCameraColor ReadColor(IByteSource source, RawDecodeContext context) =>
        ReadCamera(CiffFile.Open(source, context)).Color;

    /// <inheritdoc/>
    public SizeI ReadSize(IByteSource source, RawDecodeContext context) =>
        OpenPicture(CiffFile.Open(source, context), false, context).Size;

    /// <inheritdoc/>
    public RawFrame ReadFrame(IByteSource source, RawDecodeContext context)
    {
        CiffFile file = CiffFile.Open(source, context);
        (long offset, long length) = file.Locate(RawData);
        if (length == 0)
            throw new MalformedFileException("The CRW has no record of samples.");

        bool hasLowBits = CanonCrwDecoder.HasLowBits(source, offset, length);
        CanonPicture picture = OpenPicture(file, hasLowBits, context);
        CanonCrwDecoder.CheckLength(length, hasLowBits, picture.Width * (long)picture.Height);
        uint table = file.Number(DecoderTable, 0);
        return picture.Read(frame => CanonCrwDecoder.Decode(source, offset, length, table, hasLowBits, frame, context), context);
    }

    /// <inheritdoc/>
    public IReadOnlyList<RawPreview> ReadPreviews(IByteSource source, RawDecodeContext context)
    {
        CiffFile file = CiffFile.Open(source, context);
        (long offset, long length) = file.Locate(JpegData);
        return JpegFrame.Read(source, offset, length) is { IsLossless: false } frame
            ? [new RawPreview(RawPreviewKind.Jpeg, offset, length, frame.Width, frame.Height, ReadOrientation(file))]
            : [];
    }

    private static CanonPicture OpenPicture(CiffFile file, bool hasLowBits, RawDecodeContext context)
    {
        CanonCamera camera = ReadCamera(file);
        if (file.Shorts(SensorInfo) is not [_, > 0 and var width, > 0 and var height, ..])
            throw new MalformedFileException("The CRW states no size of its picture.");
        return new CanonPicture(camera, (int)width, (int)height, hasLowBits ? 12 : 10, 0, ReadOrientation(file), context);
    }

    // In degrees clockwise.
    private static int ReadOrientation(CiffFile file) =>
        (((int)file.Number(ImageInfo, 3) % 360 + 360) % 360) switch
        {
            90 => 6,
            180 => 3,
            270 => 8,
            _ => 1,
        };

    private static CanonCamera ReadCamera(CiffFile file)
    {
        byte[] names = file.Bytes(MakeModel);
        string[] parts = Encoding.ASCII.GetString(names, 0, Math.Min(names.Length, 128)).Split('\0');
        string stated = VendorTiff.Name(parts[0], parts.Length > 1 ? parts[1] : "").Model;
        uint id = file.Number(ModelId, 0);
        string model = CanonModels.Name(id, stated);
        CanonModels.RequireThreeColors(model);
        return new CanonCamera
        {
            Id = id,
            Model = model,
            Gains = ReadGains(file, model),
            Black = ReadBlack(file),
            Sensor = CanonSensor.Read(file.Shorts(SensorInfo), []),
        };
    }

    // The last four numbers of the table of gains, after its length and a row for each balance.
    private static int[] ReadBlack(CiffFile file)
    {
        long[] table = file.Shorts(EosBalance);
        return table.Length >= 5 && (table.Length - 1) % 4 == 0 ? Array.ConvertAll(table[^4..], value => (int)value) : [];
    }

    // The gains of the white balance the photographer set, from a table that each generation has elsewhere. dcraw has the
    // automatic one of the D30 and the PowerShots measured on the picture, since their files do not state it.
    private static double[] ReadGains(CiffFile file, string model)
    {
        const int Encoded = 0x410;
        const int D30Length = 384;
        long[] shot = file.Shorts(ShotInfo);
        int balance = shot is { Length: > 7 } && shot[7] < 18 ? (int)shot[7] : 0;
        long[] table = file.Shorts(EosBalance);
        if (table.Length != 0)
        {
            int row = table.Length > 33 && balance < 10 ? "0134567028"[balance] - '0' : balance;
            return Pick(table, 1 + row * 4, 0, 1, 3);
        }

        table = file.Shorts(OldBalance);
        if (table.Length == D30Length)
        {
            return balance != 0 && Pick(table, 36, 0, 1, 3) is [> 0 and var red, > 0 and var green, > 0 and var blue]
                ? [1024 / red, 1024 / green, 1024 / blue]
                : [];
        }

        long[] powerShot = file.Shorts(PowerShotBalance);
        if (powerShot.Length != 0)
            return Pick(powerShot, 50, 1, 0, 2);
        if (table.Length == 0 || balance == 0)
            return [];

        if (table[0] != Encoded)
            return Pick(table, 40 + ("023457000000006000"[balance] - '0') * 4, 1, 0, 2);

        string rows = model.Contains("Pro1", StringComparison.Ordinal) ? "012346000000000000" : "01345:000000006008";
        long[] decoded = [.. table.Select((value, i) => value ^ ((i & 1) == 0 ? Encoded : 0x45F3))];
        return Pick(decoded, 40 + (rows[balance] - '0' + 2) * 4, 1, 0, 2);
    }

    // Red, green and blue of four numbers in a table.
    private static double[] Pick(long[] table, int at, int red, int green, int blue) =>
        at + 4 <= table.Length ? [table[at + red], table[at + green], table[at + blue]] : [];
}
