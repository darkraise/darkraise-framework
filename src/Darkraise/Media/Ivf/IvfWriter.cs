using System.Buffers.Binary;

namespace Darkraise.Media.Ivf;

/// <summary>Writes IVF files.</summary>
internal sealed class IvfWriter(Stream output) : MediaWriter(MediaFormat.Ivf, output)
{
    private const int CountAt = 24;

    private readonly long _start = output.CanSeek ? output.Position : 0;
    private int _count;

    internal static bool CanHold(MediaTrack track) => track.Codec is MediaCodecs.Vp8 or MediaCodecs.Vp9 or MediaCodecs.Av1;

    private protected override void OnTrackAdded(MediaTrack track)
    {
        const int HeadLength = 32;
        byte[] head = new byte[HeadLength];
        "DKIF"u8.CopyTo(head);
        BinaryPrimitives.WriteInt16LittleEndian(head.AsSpan(6), HeadLength);
        (
            track.Codec switch
            {
                MediaCodecs.Vp8 => "VP80"u8,
                MediaCodecs.Vp9 => "VP90"u8,
                _ => "AV01"u8,
            }
        ).CopyTo(head.AsSpan(8));
        BinaryPrimitives.WriteUInt16LittleEndian(head.AsSpan(12), (ushort)Math.Min(track.Width, ushort.MaxValue));
        BinaryPrimitives.WriteUInt16LittleEndian(head.AsSpan(14), (ushort)Math.Min(track.Height, ushort.MaxValue));
        BinaryPrimitives.WriteInt32LittleEndian(head.AsSpan(16), track.TimeBase.Denominator);
        BinaryPrimitives.WriteInt32LittleEndian(head.AsSpan(20), track.TimeBase.Numerator);
        Output.Write(head);
    }

    private protected override bool CanAdd(MediaTrack track) => Tracks.Count == 0;

    private protected override void WriteNext(in MediaPacket packet)
    {
        const int HeadLength = 12;
        ReadOnlySpan<byte> before = Tracks[0].Codec == MediaCodecs.Av1 ? [0x12, 0] : [];
        Span<byte> head = stackalloc byte[HeadLength];
        BinaryPrimitives.WriteInt32LittleEndian(head, checked(packet.Data.Length + before.Length));
        BinaryPrimitives.WriteInt64LittleEndian(head[4..], packet.Time);
        Output.Write(head);
        Output.Write(before);
        Output.Write(packet.Data.Span);
        _count++;
    }

    private protected override void FinishAll()
    {
        if (!Output.CanSeek)
            return;
        long end = Output.Position;
        Span<byte> count = stackalloc byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(count, _count);
        Output.Position = _start + CountAt;
        Output.Write(count);
        Output.Position = end;
    }
}
