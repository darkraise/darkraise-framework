// Origin: https://github.com/libjxl/libjxl/blob/v0.11.2/lib/jxl/jpeg/enc_jpeg_data.cc
// Version: libjxl 0.11.2, ported to C#.
// Licence: BSD 3-Clause, with Google's patent grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Buffers.Binary;
using Darkraise.Imaging.Codecs.JpegXl.Jpeg;

namespace Darkraise.Imaging.Codecs.JpegXl.Encoding.Jpeg;

// The APP segments whose payload the JPEG XL file holds elsewhere: the ICC profile, the first Exif and the first XMP
// segment. A segment is AppData's: marker, two length bytes, payload.
internal static class JxlJpegSegments
{
    private const int IccPayload = 17;
    private const int IccHeader = 128;

    private static ReadOnlySpan<byte> IccTag => "ICC_PROFILE\0"u8;

    private static ReadOnlySpan<byte> ExifTag => "Exif\0\0"u8;

    private static ReadOnlySpan<byte> XmpTag => "http://ns.adobe.com/xap/1.0/\0"u8;

    // DetectIccProfile and DetectBlobs: which segments the jbrd box refers to instead of repeating. ICC segments that do
    // not form a profile, or form one that is not for the components, stay whole in the box. A reason when the profile is
    // damaged.
    public static string? Classify(JxlJpegData jpeg)
    {
        jpeg.AppMarkerTypes = new JxlAppMarkerType[jpeg.AppData.Length];
        byte[]? profile = Join(jpeg);
        if (profile is not null && !IsWellFormed(profile))
        {
            return "its ICC profile is damaged";
        }

        if (profile is not null && IsFor(jpeg.Components.Length, profile))
        {
            for (int i = 0; i < jpeg.AppData.Length; i++)
            {
                if (Holds(jpeg.AppData[i], 0xE2, IccTag))
                {
                    jpeg.AppMarkerTypes[i] = JxlAppMarkerType.Icc;
                }
            }
        }

        Mark(jpeg, ExifIndex(jpeg), JxlAppMarkerType.Exif);
        Mark(jpeg, XmpIndex(jpeg), JxlAppMarkerType.Xmp);
        return null;
    }

    // The profile of the segments Classify marked, or null.
    public static byte[]? Profile(JxlJpegData jpeg) =>
        Array.IndexOf(jpeg.AppMarkerTypes, JxlAppMarkerType.Icc) < 0 ? null : Join(jpeg);

    // What examine_app0 and examine_app14 take for a JFIF and an Adobe segment: their whole headers, whatever follows.
    public static bool IsJfif(byte[] segment) => segment.Length >= 3 + 14 && Holds(segment, 0xE0, "JFIF\0"u8);

    public static bool IsAdobe(byte[] segment) => segment.Length >= 3 + 12 && Holds(segment, 0xEE, "Adobe"u8);

    // ParseChunkedMarker without permutations: the ICC segments numbered 1 to their count in file order, joined; null
    // when there are none, when one is missing or out of order, or when they hold nothing.
    private static byte[]? Join(JxlJpegData jpeg)
    {
        int count = 0;
        int total = 0;
        int size = 0;
        foreach (byte[] segment in jpeg.AppData)
        {
            if (!Holds(segment, 0xE2, IccTag))
            {
                continue;
            }

            if (
                segment.Length < IccPayload
                || segment[IccPayload - 2] != ++count
                || (count > 1 && segment[IccPayload - 1] != total)
            )
            {
                return null;
            }

            total = segment[IccPayload - 1];
            size += segment.Length - IccPayload;
        }

        if (count != total || size == 0)
        {
            return null;
        }

        var profile = new byte[size];
        int position = 0;
        foreach (byte[] segment in jpeg.AppData)
        {
            if (Holds(segment, 0xE2, IccTag))
            {
                segment.AsSpan(IccPayload).CopyTo(profile.AsSpan(position));
                position += segment.Length - IccPayload;
            }
        }

        return profile;
    }

    public static byte[]? Exif(JxlJpegData jpeg) => Payload(jpeg, ExifIndex(jpeg), ExifTag.Length);

    public static byte[]? Xmp(JxlJpegData jpeg) => Payload(jpeg, XmpIndex(jpeg), XmpTag.Length);

    private static int ExifIndex(JxlJpegData jpeg) => First(jpeg, ExifTag);

    private static int XmpIndex(JxlJpegData jpeg) => First(jpeg, XmpTag);

    // The first segment with the tag and something after it: an empty box could not be told from none.
    private static int First(JxlJpegData jpeg, ReadOnlySpan<byte> tag)
    {
        for (int i = 0; i < jpeg.AppData.Length; i++)
        {
            if (jpeg.AppData[i].Length > 3 + tag.Length && Holds(jpeg.AppData[i], 0xE1, tag))
            {
                return i;
            }
        }

        return -1;
    }

    private static bool Holds(ReadOnlySpan<byte> segment, byte marker, ReadOnlySpan<byte> tag) =>
        segment.Length >= 3 && segment[0] == marker && segment[3..].StartsWith(tag);

    private static byte[]? Payload(JxlJpegData jpeg, int index, int tagLength) =>
        index < 0 ? null : jpeg.AppData[index][(3 + tagLength)..];

    private static void Mark(JxlJpegData jpeg, int index, JxlAppMarkerType type)
    {
        if (index >= 0)
        {
            jpeg.AppMarkerTypes[index] = type;
        }
    }

    // A profile of the picture's colours. A gray picture may carry an RGB one.
    private static bool IsFor(int components, ReadOnlySpan<byte> profile)
    {
        var space = profile.Slice(16, 4);
        return space.SequenceEqual("RGB "u8) || (components == 1 && space.SequenceEqual("GRAY"u8));
    }

    // What of ISO 15076-1 a reader needs before it looks at a tag: the size, the signature, and a tag table whose tags lie
    // inside the profile.
    private static bool IsWellFormed(ReadOnlySpan<byte> profile)
    {
        if (profile.Length < IccHeader + 4)
        {
            return false;
        }

        uint size = BinaryPrimitives.ReadUInt32BigEndian(profile);
        if (size < IccHeader + 4 || size > profile.Length || !profile.Slice(36, 4).SequenceEqual("acsp"u8))
        {
            return false;
        }

        uint tags = BinaryPrimitives.ReadUInt32BigEndian(profile[IccHeader..]);
        if (tags == 0 || tags > (size - IccHeader - 4) / 12)
        {
            return false;
        }

        for (int i = 0; i < tags; i++)
        {
            var entry = profile[(IccHeader + 4 + (12 * i))..];
            uint offset = BinaryPrimitives.ReadUInt32BigEndian(entry[4..]);
            uint length = BinaryPrimitives.ReadUInt32BigEndian(entry[8..]);
            if (offset > size || length > size - offset)
            {
                return false;
            }
        }

        return true;
    }
}
