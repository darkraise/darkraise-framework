using System.Buffers.Binary;
using System.Security.Cryptography;
using Darkraise.IO.Containers;

namespace Darkraise.Imaging.Testing.Fuzzing;

/// <summary>The seed files of the container fuzz targets, built in code so a campaign needs no LFS fetch.</summary>
public static class ContainerSeeds
{
    public static IReadOnlyList<(string Name, byte[] Bytes)> For(string targetId)
    {
        ArgumentNullException.ThrowIfNull(targetId);
        return targetId switch
        {
            "tiff-ifd" =>
            [
                ("classic-le", Classic(littleEndian: true)),
                ("classic-be", Classic(littleEndian: false)),
                ("bigtiff", BigTiff()),
                ("dcp", Dcp()),
            ],
            _ => throw new ArgumentException($"There are no container seeds for target '{targetId}'.", nameof(targetId)),
        };
    }

    /// <summary>Writes every target's seeds into its store's corpus, named as libFuzzer names them. No test runs it.</summary>
    public static void RegenerateManual()
    {
        foreach (string id in new[] { "tiff-ifd" })
        {
            string corpus = VerificationAssets.Path($"fuzz/{id}/corpus");
            Directory.CreateDirectory(corpus);
            foreach ((_, byte[] bytes) in For(id))
                File.WriteAllBytes(Path.Combine(corpus, Convert.ToHexStringLower(SHA1.HashData(bytes))), bytes);
        }
    }

    // IFD0 with integer, ASCII, rational and pinned maker-note values, EXIF and GPS sub-IFDs and a second IFD.
    private static byte[] Classic(bool littleEndian)
    {
        var writer = new TiffIfdWriter(littleEndian);
        TiffIfdBuilder ifd0 = writer.AddIfd();
        ifd0.Add(0x0100, 4, [640]);
        ifd0.Add(0x0101, 3, [480]);
        ifd0.Add(0x0102, 3, [8, 8, 8]);
        ifd0.AddAscii(0x010F, "Darkraise");
        ifd0.AddRationals(0x011A, 5, [(72, 1)]);
        ifd0.AddBytes(0x927C, 7, [.. Enumerable.Range(0, 40).Select(i => (byte)(i * 3))]);
        ifd0.Pin(0x927C, 400);
        TiffIfdBuilder exif = ifd0.AddSubIfd(34665);
        exif.AddBytes(0x9000, 7, "0232"u8);
        exif.AddRationals(0x9204, 10, [(-1, 3)]);
        TiffIfdBuilder gps = ifd0.AddSubIfd(34853);
        gps.Add(0x0000, 1, [2, 3, 0, 0]);
        TiffIfdBuilder ifd1 = writer.AddIfd();
        ifd1.Add(0x0103, 3, [6]);
        return Write(writer);
    }

    // A DCP profile's shape: a classic little-endian IFD whose header magic is 0x4352 ("IIRC").
    private static byte[] Dcp()
    {
        var writer = new TiffIfdWriter(littleEndian: true);
        TiffIfdBuilder ifd0 = writer.AddIfd();
        ifd0.AddAscii(50708, "Darkraise Camera");
        ifd0.AddRationals(50721, 10, [(1, 1), (0, 1), (0, 1), (0, 1), (1, 1), (0, 1), (0, 1), (0, 1), (1, 1)]);
        ifd0.Add(50778, 3, [21]);
        byte[] file = Write(writer);
        BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(2), 0x4352);
        return file;
    }

    // The writer writes classic TIFF only, so the BigTIFF header case is built by hand: one IFD of one SHORT.
    private static byte[] BigTiff()
    {
        var file = new byte[16 + 8 + 20 + 8];
        "II"u8.CopyTo(file);
        BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(2), 43);
        BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(4), 8);
        BinaryPrimitives.WriteUInt64LittleEndian(file.AsSpan(8), 16);
        BinaryPrimitives.WriteUInt64LittleEndian(file.AsSpan(16), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(24), 0x0100);
        BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(26), 3);
        BinaryPrimitives.WriteUInt64LittleEndian(file.AsSpan(28), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(36), 640);
        return file;
    }

    private static byte[] Write(TiffIfdWriter writer)
    {
        TiffLayout layout = writer.Layout(8);
        var bytes = new byte[layout.TotalSize];
        writer.WriteTo(bytes, withHeader: true);
        return bytes;
    }
}
