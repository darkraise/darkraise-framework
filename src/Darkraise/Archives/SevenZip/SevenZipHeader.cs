using System.Text;
using Darkraise.Archives.Reading;
using Darkraise.Imaging;
using Darkraise.IO;

namespace Darkraise.Archives.SevenZip;

/// <summary>What a 7z file says of its streams and entries, after <c>7zFormat.txt</c> of the LZMA SDK.</summary>
internal sealed class SevenZipHeader
{
    private const int MaxCoders = 32;
    private const int MaxStreams = 32;

    internal long PackedAt { get; private set; }

    internal long[] PackedSizes { get; private set; } = [];

    internal SevenZipFolder[] Folders { get; private set; } = [];

    internal List<SevenZipFile> Files { get; } = [];

    private enum Id
    {
        End,
        Header,
        ArchiveProperties,
        AdditionalStreams,
        MainStreams,
        Files,
        PackInfo,
        UnpackInfo,
        SubStreams,
        Size,
        Crc,
        Folder,
        UnpackSizes,
        UnpackStreams,
        EmptyStream,
        EmptyFile,
        Anti,
        Names,
        Created,
        Accessed,
        Modified,
        Attributes,
    }

    internal void ReadStreams(ref HeaderReader reader, int maxEntries)
    {
        ulong id = reader.SevenZipNumber();
        if (id == (ulong)Id.PackInfo)
        {
            ReadPackInfo(ref reader, maxEntries);
            id = reader.SevenZipNumber();
        }

        if (id == (ulong)Id.UnpackInfo)
        {
            ReadFolders(ref reader, maxEntries);
            id = reader.SevenZipNumber();
        }

        foreach (SevenZipFolder folder in Folders)
        {
            folder.PartSizes = [folder.Size];
            folder.PartCrcs = [folder.Crc];
        }

        if (id == (ulong)Id.SubStreams)
        {
            ReadParts(ref reader, maxEntries);
            id = reader.SevenZipNumber();
        }

        Expect(id, Id.End);
    }

    internal void ReadHeader(ref HeaderReader reader, int maxEntries)
    {
        ulong id = reader.SevenZipNumber();
        if (id == (ulong)Id.ArchiveProperties)
        {
            while (reader.SevenZipNumber() != 0)
                reader.Take(Count(ref reader, int.MaxValue));
            id = reader.SevenZipNumber();
        }

        if (id == (ulong)Id.AdditionalStreams)
            throw new UnsupportedFormatException("The 7z archive keeps parts of its list in streams of their own.");
        if (id == (ulong)Id.MainStreams)
        {
            ReadStreams(ref reader, maxEntries);
            id = reader.SevenZipNumber();
        }

        if (id == (ulong)Id.End)
            return;
        Expect(id, Id.Files);
        ReadFiles(ref reader, maxEntries);
    }

    private static void Expect(ulong id, Id expected)
    {
        if (id != (ulong)expected)
            throw Damaged();
    }

    private static MalformedFileException Damaged() => new("The list of the 7z archive is damaged.");

    private static int Count(ref HeaderReader reader, int max)
    {
        ulong value = reader.SevenZipNumber();
        return value <= (ulong)max ? (int)value : throw Damaged();
    }

    private static long Size(ref HeaderReader reader)
    {
        ulong value = reader.SevenZipNumber();
        return value <= long.MaxValue ? (long)value : throw Damaged();
    }

    private void ReadPackInfo(ref HeaderReader reader, int maxEntries)
    {
        PackedAt = Size(ref reader);
        int count = Count(ref reader, reader.Left);
        // The most that one folder of 7-Zip has is four.
        if (count > maxEntries * 4L)
            throw TooMany(maxEntries);
        ulong id = reader.SevenZipNumber();
        if (id == (ulong)Id.Size)
        {
            PackedSizes = new long[count];
            for (int i = 0; i < count; i++)
                PackedSizes[i] = Size(ref reader);
            id = reader.SevenZipNumber();
        }

        if (id == (ulong)Id.Crc)
        {
            ReadCrcs(ref reader, count);
            id = reader.SevenZipNumber();
        }

        Expect(id, Id.End);
    }

    private void ReadFolders(ref HeaderReader reader, int maxEntries)
    {
        Expect(reader.SevenZipNumber(), Id.Folder);
        int count = Count(ref reader, reader.Left);
        if (count > maxEntries)
            throw TooMany(maxEntries);
        Folders = new SevenZipFolder[count];
        if (reader.Byte() != 0)
            throw new UnsupportedFormatException("The 7z archive keeps parts of its list in streams of their own.");
        int packed = 0;
        for (int i = 0; i < Folders.Length; i++)
        {
            Folders[i] = ReadFolder(ref reader);
            Folders[i].FirstPacked = packed;
            packed += Folders[i].Packed.Length;
        }

        if (packed > PackedSizes.Length)
            throw Damaged();
        Expect(reader.SevenZipNumber(), Id.UnpackSizes);
        foreach (SevenZipFolder folder in Folders)
        {
            folder.Sizes = new long[folder.Outputs];
            for (int i = 0; i < folder.Outputs; i++)
                folder.Sizes[i] = Size(ref reader);
        }

        ulong id = reader.SevenZipNumber();
        if (id == (ulong)Id.Crc)
        {
            uint?[] crcs = ReadCrcs(ref reader, Folders.Length);
            for (int i = 0; i < Folders.Length; i++)
                Folders[i].Crc = crcs[i];
            id = reader.SevenZipNumber();
        }

        Expect(id, Id.End);
    }

    private static SevenZipFolder ReadFolder(ref HeaderReader reader)
    {
        int count = Count(ref reader, MaxCoders);
        if (count == 0)
            throw Damaged();
        var coders = new SevenZipCoder[count];
        int inputs = 0,
            outputs = 0;
        for (int i = 0; i < count; i++)
        {
            int flags = reader.Byte(),
                length = flags & 0xF;
            if (length > 8 || (flags & 0xC0) != 0)
                throw Damaged();
            ulong method = 0;
            foreach (byte part in reader.Take(length))
                method = (method << 8) | part;
            bool isComplex = (flags & 0x10) != 0;
            int ins = isComplex ? Count(ref reader, MaxStreams) : 1,
                outs = isComplex ? Count(ref reader, MaxStreams) : 1;
            byte[] properties = (flags & 0x20) != 0 ? reader.Take(Count(ref reader, reader.Left)).ToArray() : [];
            coders[i] = new SevenZipCoder(method, properties, ins, outs, inputs, outputs);
            inputs += ins;
            outputs += outs;
        }

        int[] bound = new int[inputs];
        Array.Fill(bound, -1);
        bool[] isUsed = new bool[outputs];
        if (outputs == 0 || inputs < outputs - 1)
            throw Damaged();
        for (int i = 0; i < outputs - 1; i++)
        {
            int input = Count(ref reader, inputs - 1),
                output = Count(ref reader, outputs - 1);
            if (bound[input] >= 0 || isUsed[output])
                throw Damaged();
            bound[input] = output;
            isUsed[output] = true;
        }

        int[] packed = new int[inputs - outputs + 1];
        if (packed.Length == 1)
        {
            packed[0] = Array.IndexOf(bound, -1);
        }
        else
        {
            for (int i = 0; i < packed.Length; i++)
            {
                packed[i] = Count(ref reader, inputs - 1);
                if (bound[packed[i]] >= 0 || packed.AsSpan(0, i).Contains(packed[i]))
                    throw Damaged();
            }
        }

        return new SevenZipFolder
        {
            Coders = coders,
            Bound = bound,
            Packed = packed,
            MainOutput = Array.IndexOf(isUsed, false),
            Outputs = outputs,
        };
    }

    private void ReadParts(ref HeaderReader reader, int maxEntries)
    {
        ulong id = reader.SevenZipNumber();
        int[] counts = new int[Folders.Length];
        Array.Fill(counts, 1);
        if (id == (ulong)Id.UnpackStreams)
        {
            long total = 0;
            for (int i = 0; i < counts.Length; i++)
                total += counts[i] = Count(ref reader, maxEntries);
            if (total > maxEntries)
                throw TooMany(maxEntries);
            id = reader.SevenZipNumber();
        }

        for (int i = 0; i < Folders.Length; i++)
        {
            SevenZipFolder folder = Folders[i];
            uint? crc = counts[i] == 1 ? folder.Crc : null;
            folder.PartSizes = new long[counts[i]];
            folder.PartCrcs = new uint?[counts[i]];
            if (counts[i] == 0)
                continue;
            long left = folder.Size;
            if (counts[i] > 1 && id != (ulong)Id.Size)
                throw Damaged();
            for (int part = 0; part < counts[i] - 1; part++)
            {
                folder.PartSizes[part] = Size(ref reader);
                left -= folder.PartSizes[part];
                if (left < 0)
                    throw Damaged();
            }

            folder.PartSizes[^1] = left;
            folder.PartCrcs[0] = crc;
        }

        if (id == (ulong)Id.Size)
            id = reader.SevenZipNumber();
        if (id == (ulong)Id.Crc)
        {
            SevenZipFolder[] open = [.. Folders.Where(folder => folder.PartSizes.Length != 1 || folder.Crc is null)];
            uint?[] crcs = ReadCrcs(ref reader, open.Sum(folder => folder.PartSizes.Length));
            int at = 0;
            foreach (SevenZipFolder folder in open)
            {
                crcs.AsSpan(at, folder.PartCrcs.Length).CopyTo(folder.PartCrcs);
                at += folder.PartCrcs.Length;
            }

            id = reader.SevenZipNumber();
        }

        Expect(id, Id.End);
    }

    private static LimitExceededException TooMany(int max) => new($"The archive has more than {max} entries.");

    private static uint?[] ReadCrcs(ref HeaderReader reader, int count)
    {
        bool[] isKnown = ReadKnown(ref reader, count);
        var crcs = new uint?[count];
        for (int i = 0; i < count; i++)
        {
            if (isKnown[i])
                crcs[i] = reader.UInt32();
        }

        return crcs;
    }

    private static bool[] ReadKnown(ref HeaderReader reader, int count)
    {
        if (reader.Byte() == 0)
            return ReadBits(ref reader, count);
        bool[] all = new bool[count];
        Array.Fill(all, true);
        return all;
    }

    private static bool[] ReadBits(ref HeaderReader reader, int count)
    {
        ReadOnlySpan<byte> bits = reader.Take((count + 7L) / 8);
        bool[] values = new bool[count];
        for (int i = 0; i < count; i++)
            values[i] = (bits[i / 8] & (0x80 >> (i % 8))) != 0;
        return values;
    }

    private void ReadFiles(ref HeaderReader reader, int maxEntries)
    {
        ulong declared = reader.SevenZipNumber();
        if (declared > (ulong)maxEntries)
            throw TooMany(maxEntries);
        int count = (int)declared;
        var seen = new HashSet<ulong>();
        int empties = 0;
        bool[] isEmpty = new bool[count],
            isEmptyFile = [],
            isAnti = [];
        string[] names = [];
        DateTimeOffset?[] times = new DateTimeOffset?[count];
        uint?[] attributes = new uint?[count];
        while (true)
        {
            ulong id = reader.SevenZipNumber();
            if (id == (ulong)Id.End)
                break;
            // Zeros may fill any number of gaps; all else is told once.
            if (id != 0x19 && !seen.Add(id))
                throw Damaged();
            var part = new HeaderReader(reader.Take(Count(ref reader, reader.Left)));
            switch ((Id)Math.Min(id, 0xFF))
            {
                case Id.EmptyStream:
                    isEmpty = ReadBits(ref part, count);
                    empties = isEmpty.Count(empty => empty);
                    break;
                case Id.EmptyFile:
                    isEmptyFile = ReadBits(ref part, empties);
                    break;
                case Id.Anti:
                    isAnti = ReadBits(ref part, empties);
                    break;
                case Id.Names:
                    CheckInline(ref part);
                    names = ReadNames(part.Take(part.Left), count);
                    break;
                case Id.Modified:
                {
                    bool[] isKnown = ReadKnown(ref part, count);
                    CheckInline(ref part);
                    for (int i = 0; i < count; i++)
                    {
                        if (isKnown[i])
                            times[i] = ArchiveTime.FromFileTime(part.UInt64());
                    }

                    break;
                }

                case Id.Attributes:
                {
                    bool[] isKnown = ReadKnown(ref part, count);
                    CheckInline(ref part);
                    for (int i = 0; i < count; i++)
                    {
                        if (isKnown[i])
                            attributes[i] = part.UInt32();
                    }

                    break;
                }
            }
        }

        AddFiles(count, isEmpty, isEmptyFile, isAnti, names, times, attributes);
    }

    private void AddFiles(
        int count,
        bool[] isEmpty,
        bool[] isEmptyFile,
        bool[] isAnti,
        string[] names,
        DateTimeOffset?[] times,
        uint?[] attributes
    )
    {
        int folder = 0,
            part = 0,
            empty = 0;
        for (int i = 0; i < count; i++)
        {
            string name = i < names.Length ? names[i] : "";
            if (isEmpty[i])
            {
                bool isFile = empty < isEmptyFile.Length && isEmptyFile[empty],
                    isGone = empty < isAnti.Length && isAnti[empty];
                empty++;
                if (!isGone)
                    Files.Add(new SevenZipFile(name, -1, 0, !isFile, times[i], attributes[i]));
                continue;
            }

            while (folder < Folders.Length && part >= Folders[folder].PartSizes.Length)
            {
                folder++;
                part = 0;
            }

            if (folder == Folders.Length)
                throw Damaged();
            Files.Add(new SevenZipFile(name, folder, part++, false, times[i], attributes[i]));
        }
    }

    private static void CheckInline(ref HeaderReader reader)
    {
        if (reader.Byte() != 0)
            throw new UnsupportedFormatException("The 7z archive keeps parts of its list in streams of their own.");
    }

    private static string[] ReadNames(ReadOnlySpan<byte> data, int count)
    {
        string[] names = new string[count];
        for (int i = 0; i < count; i++)
        {
            int end = 0;
            while (end + 1 < data.Length && (data[end] | data[end + 1]) != 0)
                end += 2;
            if (end + 1 >= data.Length)
                throw Damaged();
            names[i] = Encoding.Unicode.GetString(data[..end]);
            data = data[(end + 2)..];
        }

        return names;
    }
}

/// <summary>
/// An entry of a 7z archive: its content is a part of the output of a folder, or it has none and the folder is -1.
/// </summary>
internal sealed record SevenZipFile(
    string Name,
    int Folder,
    int Part,
    bool IsDirectory,
    DateTimeOffset? Modified,
    uint? Attributes
);
