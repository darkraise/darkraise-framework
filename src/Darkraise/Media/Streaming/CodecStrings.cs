using System.Globalization;
using System.Text;
using Darkraise.Media.Codecs;

namespace Darkraise.Media.Streaming;

/// <summary>
/// The names that players know codecs by (RFC 6381), such as <c>avc1.64001F</c>: in playlists, and for a browser's
/// <c>MediaSource.isTypeSupported</c>.
/// </summary>
public static class CodecStrings
{
    /// <summary>The name of the codec of a track in an MP4 file, with its profile and level.</summary>
    /// <param name="track">The track.</param>
    /// <returns>Null when no name is known, or when the track lacks the <see cref="MediaTrack.CodecData"/> that tells it.</returns>
    public static string? Of(MediaTrack track)
    {
        ArgumentNullException.ThrowIfNull(track);
        ReadOnlySpan<byte> data = track.CodecData.Span;
        return track.Codec switch
        {
            MediaCodecs.H264 when data.Length >= 4 => "avc1." + Convert.ToHexString(data[1..4]),
            MediaCodecs.Hevc when data.Length >= 13 => OfHevc(data),
            MediaCodecs.Av1 when data.Length >= 4 => OfAv1(data),
            MediaCodecs.Vp8 => "vp8",
            MediaCodecs.Vp9 when data.Length >= 6 => OfVp9(data),
            MediaCodecs.Aac when !data.IsEmpty => string.Create(
                CultureInfo.InvariantCulture,
                $"mp4a.40.{AacConfig.ObjectTypeOf(data)}"
            ),
            // The half sample rates came with MPEG-2.
            MediaCodecs.Mp3 => track.SampleRate is > 0 and < 32000 ? "mp4a.69" : "mp4a.6B",
            MediaCodecs.Opus => "opus",
            MediaCodecs.Flac => "flac",
            MediaCodecs.Alac => "alac",
            MediaCodecs.Ac3 => "ac-3",
            MediaCodecs.Eac3 => "ec-3",
            MediaCodecs.Vorbis => "mp4a.DD",
            MediaCodecs.WebVtt => "wvtt",
            MediaCodecs.TimedText => "tx3g",
            _ => null,
        };
    }

    // ISO/IEC 14496-15, E.3: the bits that tell with what it is compatible go from right to left.
    private static string OfHevc(ReadOnlySpan<byte> data)
    {
        uint flags = 0;
        for (int i = 0; i < 32; i++)
            flags |= (uint)(data[2 + i / 8] >> 7 - i % 8 & 1) << i;
        int space = data[1] >> 6;
        var name = new StringBuilder("hvc1.");
        if (space > 0)
            name.Append((char)('A' + space - 1));
        name.Append(CultureInfo.InvariantCulture, $"{data[1] & 31}.{flags:X}.{((data[1] & 32) != 0 ? 'H' : 'L')}{data[12]}");
        ReadOnlySpan<byte> limits = data[6..12].TrimEnd((byte)0);
        foreach (byte part in limits)
            name.Append(CultureInfo.InvariantCulture, $".{part:X}");
        return name.ToString();
    }

    // VP Codec ISO Media File Format Binding: what follows the depth is left out where all of it is as usual.
    private static string OfVp9(ReadOnlySpan<byte> data)
    {
        const int Usual = 1;
        int chroma = data[2] >> 1 & 7,
            range = data[2] & 1;
        string name = string.Create(CultureInfo.InvariantCulture, $"vp09.{data[0]:00}.{data[1]:00}.{data[2] >> 4:00}");
        (int primaries, int transfer, int matrix) = (Told(data[3]), Told(data[4]), Told(data[5]));
        return chroma <= Usual && range == 0 && (primaries, transfer, matrix) == (Usual, Usual, Usual)
            ? name
            : string.Create(
                CultureInfo.InvariantCulture,
                $"{name}.{chroma:00}.{primaries:00}.{transfer:00}.{matrix:00}.{range:00}"
            );
    }

    // AV1 Codec ISO Media File Format Binding, 5: as with VP9.
    private static string OfAv1(ReadOnlySpan<byte> data)
    {
        const int Head = 4,
            Usual = 1;
        int depth =
            (data[2] & 0x20) != 0 ? 12
            : (data[2] & 0x40) != 0 ? 10
            : 8;
        string name = string.Create(
            CultureInfo.InvariantCulture,
            $"av01.{data[1] >> 5}.{data[1] & 31:00}{((data[2] & 0x80) != 0 ? 'H' : 'M')}.{depth:00}"
        );
        int grey = data[2] >> 4 & 1,
            across = data[2] >> 3 & 1,
            down = data[2] >> 2 & 1,
            position = across + down == 2 ? data[2] & 3 : 0;
        Av1Config.CodedColor color = Av1Config.Describe(data[Head..])?.Color ?? new(Usual, Usual, Usual, false);
        (int primaries, int transfer, int matrix) = (
            Told((int)color.Primaries),
            Told((int)color.Transfer),
            Told((int)color.Matrix)
        );
        return
            grey == 0
            && across + down == 2
            && position == 0
            && !color.IsFull
            && (primaries, transfer, matrix) == (Usual, Usual, Usual)
            ? name
            : string.Create(
                CultureInfo.InvariantCulture,
                $"{name}.{grey}.{across}{down}{position}.{primaries:00}.{transfer:00}.{matrix:00}.{(color.IsFull ? 1 : 0)}"
            );
    }

    // Of colours that the video does not tell, BT.709 is thought.
    private static int Told(int color) => color == 2 ? 1 : color;
}
