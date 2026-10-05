using System.Collections.Generic;
using System.IO;

namespace Darkraise.Imaging.Tests.Formats;

/// <summary>
/// The one real camera profile this repository tracks
/// (`assets/verification/corpus/dcp/sony-ilce6400-adobe-standard.dcp`, 120,692 bytes, Adobe's
/// dual-illuminant Adobe Standard profile for the same body as the corpus raw frame). Located by
/// walking up from the test binary, matching <see cref="RawTestCorpus"/>.
/// </summary>
internal static class DcpTestCorpus
{
    internal static byte[] SonyAdobeStandard() => File.ReadAllBytes(SonyAdobeStandardPath());

    internal static string SonyAdobeStandardPath()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "assets")))
        {
            dir = dir.Parent;
        }
        return Path.Combine(
            dir!.FullName,
            "assets/verification/corpus/dcp/sony-ilce6400-adobe-standard.dcp"
        );
    }

    /// <summary>
    /// The shipped Adobe Standard profile with its five table tags removed and committed as its own
    /// file, so the byte-identity gate in <c>CompiledDevelopPlanTests</c> does not depend on
    /// <see cref="StripTableTags"/> staying correct -- it reads bytes that were generated once and
    /// then frozen. Located the same walk-up-to-<c>assets</c> way <see cref="SonyAdobeStandardPath"/>
    /// does.
    /// </summary>
    internal static byte[] NoTablesProfileBytes() => File.ReadAllBytes(NoTablesProfilePath());

    internal static string NoTablesProfilePath()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "assets")))
        {
            dir = dir.Parent;
        }
        return Path.Combine(
            dir!.FullName,
            "assets/verification/corpus/dcp/sony-ilce6400-adobe-standard-no-tables.dcp"
        );
    }

    /// <summary>
    /// The shipped Adobe Standard profile with its five table tags (HueSatMap1/2, LookTable's three
    /// tags -- 0xC6F9, 0xC6FA, 0xC6FB, 0xC725, 0xC726) removed and nothing else changed. Rendering
    /// through this must reproduce the profiled render exactly but for the tables: same matrices, same
    /// illuminants, same absent tone curve.
    ///
    /// <para>⚠ DELIBERATELY LEAVES A MALFORMED TIFF. Shrinking the entry count in place leaves the
    /// removed entries' raw bytes sitting where they were, past the new (shorter) directory, and the
    /// original next-IFD offset -- read from the bytes immediately after the old, longer entry list --
    /// now lands in the middle of that leftover data rather than just past the last kept entry. A
    /// strict TIFF reader that walks the next-IFD chain will choke on this file. That is accepted:
    /// this fixture exists only to feed <c>DcpReader</c>, which iterates exactly <c>entries</c> records
    /// and never follows the next-IFD pointer, so it reads the shrunk directory correctly regardless.
    /// Relocating every value block so the file stays well-formed for a general TIFF tool would be
    /// real work for no reader this repository owns. The value blocks the KEPT entries point at do not
    /// move -- only the directory shrinks -- so every offset already written in a kept entry stays
    /// valid, which is what makes this shortcut safe for <c>DcpReader</c> specifically.</para>
    /// </summary>
    internal static byte[] StripTableTags(byte[] source)
    {
        ushort[] drop = [0xC6F9, 0xC6FA, 0xC6FB, 0xC725, 0xC726];
        int ifd = BitConverter.ToInt32(source, 4);
        ushort entries = BitConverter.ToUInt16(source, ifd);

        var kept = new List<byte[]>();
        for (int i = 0; i < entries; i++)
        {
            int at = ifd + 2 + (i * 12);
            ushort tag = BitConverter.ToUInt16(source, at);
            if (Array.IndexOf(drop, tag) >= 0)
                continue;
            kept.Add(source[at..(at + 12)]);
        }

        // The value blocks the kept entries point at stay where they are; only the directory shrinks,
        // so every offset already written in an entry remains valid.
        var result = source.ToArray();
        BitConverter.TryWriteBytes(result.AsSpan(ifd), (ushort)kept.Count);
        for (int i = 0; i < kept.Count; i++)
            kept[i].CopyTo(result.AsSpan(ifd + 2 + (i * 12)));
        return result;
    }

    /// <summary>
    /// Where a tag's value lives and how many components it has, read straight out of the IFD.
    /// Exists so a test can decode a table INDEPENDENTLY of DcpReader -- comparing the reader against
    /// itself proves only that it is self-consistent.
    /// </summary>
    internal static (int ValueAt, uint Count) TagValueOffset(byte[] bytes, ushort tag)
    {
        int ifd = BitConverter.ToInt32(bytes, 4);
        ushort entries = BitConverter.ToUInt16(bytes, ifd);
        for (int i = 0; i < entries; i++)
        {
            int at = ifd + 2 + (i * 12);
            if (BitConverter.ToUInt16(bytes, at) != tag)
                continue;
            ushort type = BitConverter.ToUInt16(bytes, at + 2);
            uint count = BitConverter.ToUInt32(bytes, at + 4);
            int unit = type switch
            {
                1 or 2 or 6 or 7 => 1,
                3 or 8 => 2,
                4 or 9 or 11 => 4,
                5 or 10 or 12 => 8,
                _ => throw new InvalidOperationException($"Unknown TIFF type {type}."),
            };
            long size = (long)unit * count;
            return (size <= 4 ? at + 8 : BitConverter.ToInt32(bytes, at + 8), count);
        }
        throw new InvalidOperationException($"Tag 0x{tag:X4} is not present.");
    }
}
