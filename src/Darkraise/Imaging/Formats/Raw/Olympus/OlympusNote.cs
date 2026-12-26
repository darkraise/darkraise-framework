// Origin: https://dechifro.org/dcraw/dcraw.c (parse_makernote, parse_thumb_note)
// Version: 9.28, ported to C#.
// Licence: Copyright 1997-2018 Dave Coffin, free for all uses (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Buffers.Binary;
using Darkraise.Imaging.Formats.Raw.Cameras;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Formats.Raw.Olympus;

/// <summary>What an Olympus maker note says of the picture. The newer cameras keep it in a directory of its own.</summary>
/// <param name="note">The maker note, or null.</param>
internal sealed class OlympusNote(MakerNote? note)
{
    /// <summary>The directory of the image processing, or null.</summary>
    public MakerNote? ImageProcessing { get; } = note?.Directory(0x2040);

    /// <summary>The bits of a stored sample, or 0 when the note does not say.</summary>
    public int ValidBits =>
        (int)Math.Clamp(First(ImageProcessing, 0x611) is not 0 and var newer ? newer : First(note, 0x102C), 0, 16);

    /// <summary>The as-shot gains of red, green and blue, or empty.</summary>
    public double[] Gains()
    {
        const double Unit = 256;
        if (ImageProcessing?.Integers(0x100) is [var red, var blue, ..])
            return [red / Unit, 1, blue / Unit];
        if (note is null)
            return [];

        // Older cameras hold them in a table of their settings, big-endian whatever the file is.
        if (note.Bytes(0xF00) is { Length: 614 or 734 or 1502 } table)
            return BigEndian(table.AsSpan(table.Length == 614 ? 176 : 148));
        if (note.Bytes(0x2011) is { Length: 4 } pair)
            return BigEndian(pair);
        if (note.Bytes(0xE80) is { Length: 256 } settings)
        {
            return [Read(settings.AsSpan(48)) * 508 * 1.078 / 0x10000, 1, Read(settings.AsSpan(50)) * 382 * 1.173 / 0x10000];
        }

        (long oldRed, long oldBlue) = (First(note, 0x1017), First(note, 0x1018));
        return oldRed == 0 || oldBlue == 0 ? [] : [oldRed / Unit, 1, oldBlue / Unit];

        static double[] BigEndian(ReadOnlySpan<byte> pair) =>
            [
                BinaryPrimitives.ReadUInt16BigEndian(pair) / Unit,
                1,
                BinaryPrimitives.ReadUInt16BigEndian(pair[sizeof(ushort)..]) / Unit,
            ];

        int Read(ReadOnlySpan<byte> bytes) =>
            note.LittleEndian ? BinaryPrimitives.ReadUInt16LittleEndian(bytes) : BinaryPrimitives.ReadUInt16BigEndian(bytes);
    }

    /// <summary>The blacks of red, the green beside it, the green beside blue, and blue; empty when the note states none.</summary>
    public long[] Blacks() =>
        ImageProcessing?.Integers(0x600) is { Length: 4 } newer ? newer
        : note?.Integers(0x1012) is { Length: 4 } older ? older
        : [];

    /// <summary>The picture the camera shows, in frame coordinates, or null.</summary>
    public RectI? Crop() => Crop(ImageProcessing) ?? Crop(note?.Directory(0x3000));

    // The older cameras have the same tags in the directory of the raw development.
    private static RectI? Crop(MakerNote? directory)
    {
        (long width, long height) = (First(directory, 0x614), First(directory, 0x615));
        return width is > 0 and <= ushort.MaxValue && height is > 0 and <= ushort.MaxValue
            ? new RectI(Corner(0x612), Corner(0x613), (int)width, (int)height)
            : null;

        int Corner(ushort tag) => (int)Math.Clamp(First(directory, tag), 0, ushort.MaxValue);
    }

    /// <summary>The places of the JPEG previews in the file, unchecked.</summary>
    public IEnumerable<(long Offset, long Length)> Previews()
    {
        const ushort Thumbnail = 0x100;
        const ushort CameraSettings = 0x2020;
        if (note is null)
            yield break;

        if (note.Locate(Thumbnail) is (_, > 0) and var thumbnail)
            yield return thumbnail;

        MakerNote? settings = note.Directory(CameraSettings);
        (long offset, long length) = (First(settings, 0x101), First(settings, 0x102));
        if (offset > 0 && length > 0)
            yield return (note.Base + offset, length);
    }

    private static long First(MakerNote? directory, ushort tag) => directory?.Integers(tag) is [var value, ..] ? value : 0;
}
