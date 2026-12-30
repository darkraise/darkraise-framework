using System.Buffers.Binary;
using System.Text;
using Darkraise.Imaging;

namespace Darkraise.Media.Matroska;

/// <summary>Goes through the elements in a part of a Matroska file that is in memory (RFC 8794).</summary>
internal ref struct Ebml(ReadOnlySpan<byte> content)
{
    /// <summary>The most bytes that stand before the content of an element.</summary>
    internal const int MostHead = 12;

    private ReadOnlySpan<byte> _rest = content;

    /// <summary>The start of an element.</summary>
    /// <param name="Id">What it is.</param>
    /// <param name="Length">How many bytes the start has.</param>
    /// <param name="Size">How many bytes follow; -1 when the file does not say.</param>
    internal readonly record struct Head(uint Id, int Length, long Size);

    internal bool TryRead(out uint id, out ReadOnlySpan<byte> data)
    {
        id = 0;
        data = [];
        if (ReadHead(_rest) is not { } head)
            return false;
        if (head.Size < 0 || head.Size > _rest.Length - head.Length)
            throw new MalformedFileException("The media file is damaged: an element of the Matroska file is not whole.");
        id = head.Id;
        data = _rest.Slice(head.Length, (int)head.Size);
        _rest = _rest[(head.Length + (int)head.Size)..];
        return true;
    }

    /// <summary>Reads the start of an element; null when there is none.</summary>
    internal static Head? ReadHead(ReadOnlySpan<byte> data)
    {
        const int MostId = 4;
        if (data.IsEmpty || data[0] == 0)
            return null;
        int idLength = System.Numerics.BitOperations.LeadingZeroCount((uint)data[0]) - 23;
        if (idLength > MostId || data.Length <= idLength)
            return null;
        uint id = 0;
        foreach (byte part in data[..idLength])
            id = id << 8 | part;
        return ReadNumber(data[idLength..], out int length) is { } size ? new Head(id, idLength + length, size) : null;
    }

    /// <summary>Reads a number that tells its own length; -1 when all its bits are ones, null when it is not whole.</summary>
    internal static long? ReadNumber(ReadOnlySpan<byte> data, out int length)
    {
        length = 0;
        if (data.IsEmpty || data[0] == 0)
            return null;
        length = System.Numerics.BitOperations.LeadingZeroCount((uint)data[0]) - 23;
        if (data.Length < length)
            return null;
        long value = data[0] & (0xFF >> length);
        foreach (byte part in data[1..length])
            value = value << 8 | part;
        return value == (1L << 7 * length) - 1 ? -1 : value;
    }

    internal static long ToNumber(ReadOnlySpan<byte> data)
    {
        const int Most = 8;
        if (data.Length > Most || (data.Length == Most && data[0] >= 0x80))
            throw new MalformedFileException("The media file is damaged: the Matroska file has too large a number.");
        long value = 0;
        foreach (byte part in data)
            value = value << 8 | part;
        return value;
    }

    internal static double ToDouble(ReadOnlySpan<byte> data) =>
        data.Length switch
        {
            4 => BinaryPrimitives.ReadSingleBigEndian(data),
            8 => BinaryPrimitives.ReadDoubleBigEndian(data),
            _ => 0,
        };

    internal static string ToText(ReadOnlySpan<byte> data)
    {
        int end = data.IndexOf((byte)0);
        return Encoding.UTF8.GetString(end < 0 ? data : data[..end]);
    }
}

/// <summary>The elements of Matroska that are read or written (RFC 9559).</summary>
internal static class MatroskaIds
{
    internal const uint Header = 0x1A45DFA3;
    internal const uint DocType = 0x4282;
    internal const uint Segment = 0x18538067;
    internal const uint SeekHead = 0x114D9B74;
    internal const uint Seek = 0x4DBB;
    internal const uint SeekId = 0x53AB;
    internal const uint SeekPosition = 0x53AC;
    internal const uint Info = 0x1549A966;
    internal const uint TimestampScale = 0x2AD7B1;
    internal const uint Duration = 0x4489;
    internal const uint MuxingApp = 0x4D80;
    internal const uint WritingApp = 0x5741;
    internal const uint Tracks = 0x1654AE6B;
    internal const uint TrackEntry = 0xAE;
    internal const uint TrackNumber = 0xD7;
    internal const uint TrackUid = 0x73C5;
    internal const uint TrackType = 0x83;
    internal const uint FlagDefault = 0x88;
    internal const uint FlagLacing = 0x9C;
    internal const uint DefaultDuration = 0x23E383;
    internal const uint Name = 0x536E;
    internal const uint Language = 0x22B59C;
    internal const uint LanguageTag = 0x22B59D;
    internal const uint CodecId = 0x86;
    internal const uint CodecPrivate = 0x63A2;
    internal const uint CodecDelay = 0x56AA;
    internal const uint SeekPreRoll = 0x56BB;
    internal const uint Video = 0xE0;
    internal const uint PixelWidth = 0xB0;
    internal const uint PixelHeight = 0xBA;
    internal const uint Color = 0x55B0;
    internal const uint ColorMatrix = 0x55B1;
    internal const uint ColorRange = 0x55B9;
    internal const uint ColorTransfer = 0x55BA;
    internal const uint ColorPrimaries = 0x55BB;
    internal const uint Projection = 0x7670;
    internal const uint ProjectionType = 0x7671;
    internal const uint ProjectionRoll = 0x7675;
    internal const uint Audio = 0xE1;
    internal const uint SamplingFrequency = 0xB5;
    internal const uint OutputSamplingFrequency = 0x78B5;
    internal const uint Channels = 0x9F;
    internal const uint BitDepth = 0x6264;
    internal const uint ContentEncodings = 0x6D80;
    internal const uint ContentEncoding = 0x6240;
    internal const uint ContentEncodingOrder = 0x5031;
    internal const uint ContentEncodingScope = 0x5032;
    internal const uint ContentEncodingType = 0x5033;
    internal const uint ContentCompression = 0x5034;
    internal const uint ContentAlgorithm = 0x4254;
    internal const uint ContentSettings = 0x4255;
    internal const uint Cluster = 0x1F43B675;
    internal const uint Timestamp = 0xE7;
    internal const uint SimpleBlock = 0xA3;
    internal const uint BlockGroup = 0xA0;
    internal const uint Block = 0xA1;
    internal const uint BlockDuration = 0x9B;
    internal const uint DiscardPadding = 0x75A2;
    internal const uint ReferenceBlock = 0xFB;
    internal const uint Cues = 0x1C53BB6B;
    internal const uint CuePoint = 0xBB;
    internal const uint CueTime = 0xB3;
    internal const uint CueTrackPositions = 0xB7;
    internal const uint CueTrack = 0xF7;
    internal const uint CueClusterPosition = 0xF1;
    internal const uint Tags = 0x1254C367;
    internal const uint Chapters = 0x1043A770;
    internal const uint Attachments = 0x1941A469;

    /// <summary>Whether an element stands beside clusters, so that it ends one whose size is not known.</summary>
    internal static bool IsAtTop(uint id) =>
        id is Cluster or Cues or SeekHead or Info or Tracks or Tags or Chapters or Attachments or Segment or Header;
}
