using Darkraise.IO;

namespace Darkraise.Imaging.Codecs.Heic.Hevc.Bitstream;

// nal_unit_type values, H.265 Table 7-1.
internal static class HevcNalTypes
{
    internal const int RaslR = 9;
    internal const int BlaWLp = 16;
    internal const int IdrWRadl = 19;
    internal const int IdrNLp = 20;
    internal const int CraNut = 21;
    internal const int ReservedIrap23 = 23;
    internal const int Vps = 32;
    internal const int Sps = 33;
    internal const int Pps = 34;
    internal const int PrefixSei = 39;
    internal const int SuffixSei = 40;

    // The slice segment types this decoder reads: the non-IRAP pictures 0-9 and the IRAP pictures 16-21. The reserved
    // VCL types are ignored, as 7.4.2.2 asks.
    internal static bool IsSlice(int type) => type <= RaslR || type is >= BlaWLp and <= CraNut;
}

// One NAL unit, 7.3.1: its header and its RBSP, emulation prevention bytes removed.
internal sealed class HevcNalUnit
{
    private readonly byte[] _rbsp;
    private readonly int _length;

    // The RBSP offsets at which an emulation_prevention_three_byte was removed, in order.
    private readonly List<int>? _removed;

    private HevcNalUnit(int type, int layerId, int temporalId, byte[] rbsp, int length, List<int>? removed)
    {
        Type = type;
        LayerId = layerId;
        TemporalId = temporalId;
        _rbsp = rbsp;
        _length = length;
        _removed = removed;
    }

    internal int Type { get; }

    internal int LayerId { get; }

    internal int TemporalId { get; }

    internal ReadOnlySpan<byte> Rbsp => _rbsp.AsSpan(0, _length);

    // The RBSP's buffer, valid up to RbspLength: the CABAC engine reads slice data from it by offset.
    internal byte[] RbspBuffer => _rbsp;

    internal int RbspLength => _length;

    // The NAL unit bytes from an RBSP offset to its end, emulation prevention bytes counted: the unit entry point
    // offsets measure slice segment data in (7.4.7.1).
    internal long EscapedLength(int rbspOffset)
    {
        long length = _length - rbspOffset;
        if (_removed is not null)
            length += _removed.Count(offset => offset >= rbspOffset);
        return length;
    }

    internal static HevcNalUnit Parse(ReadOnlySpan<byte> nal)
    {
        if (nal.Length < 2)
            throw new MalformedFileException("An HEVC NAL unit is shorter than its header.");
        if ((nal[0] & 0x80) != 0)
            throw new MalformedFileException("An HEVC NAL unit's forbidden_zero_bit is set.");
        int type = (nal[0] >> 1) & 63;
        int layerId = ((nal[0] & 1) << 5) | (nal[1] >> 3);
        int temporalIdPlus1 = nal[1] & 7;
        if (temporalIdPlus1 == 0)
            throw new MalformedFileException("An HEVC NAL unit's nuh_temporal_id_plus1 is 0.");

        ReadOnlySpan<byte> payload = nal[2..];
        byte[] rbsp = AllocationHook.Allocate<byte>(payload.Length);
        List<int>? removed = null;
        int length = 0;
        int zeros = 0;
        foreach (byte b in payload)
        {
            if (zeros >= 2 && b == 3)
            {
                (removed ??= []).Add(length);
                zeros = 0;
                continue;
            }

            zeros = b == 0 ? zeros + 1 : 0;
            rbsp[length++] = b;
        }

        return new HevcNalUnit(type, layerId, temporalIdPlus1 - 1, rbsp, length, removed);
    }
}
