namespace Darkraise.Imaging.Codecs.Heic.Hevc.Bitstream;

// Reads NAL units in decoding order: keeps the parameter sets, reads each SEI and slice segment header against them,
// and holds the current picture's slice segment order (7.4.7.1). A PPS is read when it arrives if the SPS it names is
// there, so its faults are the PPS's; one sent before its SPS, which 7.4.2.4.2 allows, is read when a slice segment
// first activates it. Units with a nuh_layer_id above 0 are ignored, as a
// single-layer decoder must.
internal sealed class HevcHeaderReader(HevcSyntaxTrace? trace = null)
{
    private readonly HevcVps?[] _vps = new HevcVps?[16];
    private readonly HevcSps?[] _sps = new HevcSps?[16];
    private readonly HevcPps?[] _pps = new HevcPps?[64];
    private readonly HevcNalUnit?[] _pendingPps = new HevcNalUnit?[64];
    private HevcSliceSegment? _last;
    private long _units;

    // The current picture's decoded picture hash, from a suffix SEI after its slice segments.
    internal HevcPictureHash? PictureHash { get; private set; }

    internal HevcDepthRepresentation? DepthRepresentation { get; private set; }

    internal HevcSps? Sps(int id) => _sps[id];

    internal HevcPps? Pps(int id) => _pps[id];

    // The slice segment a VCL unit carries, or null for any other unit.
    internal HevcSliceSegment? Accept(HevcNalUnit unit, CancellationToken cancellationToken)
    {
        HeicCheckpoints.Check(HeicCheckpoint.Nal, _units++, cancellationToken);
        if (unit.LayerId != 0)
            return null;
        switch (unit.Type)
        {
            case HevcNalTypes.Vps:
                trace?.Begin("vps");
                HevcVps vps = HevcVps.Read(unit, trace);
                _vps[vps.Id] = vps;
                return null;
            case HevcNalTypes.Sps:
                trace?.Begin("sps");
                HevcSps sps = HevcSps.Read(unit, trace);
                _sps[sps.Id] = sps;
                return null;
            case HevcNalTypes.Pps:
                trace?.Begin("pps");
                ReadPps(unit, trace);
                return null;
            case HevcNalTypes.PrefixSei or HevcNalTypes.SuffixSei:
                trace?.Begin("sei");
                (HevcPictureHash? hash, HevcDepthRepresentation? depth) = HevcSei.Read(unit, _last?.Pps.Sps, trace);
                PictureHash = hash ?? PictureHash;
                DepthRepresentation = depth ?? DepthRepresentation;
                return null;
            case int type when HevcNalTypes.IsSlice(type):
                trace?.Begin("slice");
                HevcSliceSegment segment = HevcSliceSegment.Read(unit, ActivePps, _last, trace);
                if (segment.FirstInPicture)
                    PictureHash = null;
                _last = segment;
                return segment;
            default:
                return null;
        }
    }

    // The PPS ids and SPS ids lead every PPS (7.3.2.3), so a PPS whose SPS is missing is kept unread until then.
    private void ReadPps(HevcNalUnit unit, HevcSyntaxTrace? syntaxTrace)
    {
        var reader = new HevcBitReader(unit.Rbsp, null);
        uint id = reader.Ue("pps_pic_parameter_set_id");
        uint spsId = reader.Ue("pps_seq_parameter_set_id");
        if (id <= 63 && spsId <= 15 && _sps[spsId] is null)
        {
            _pps[id] = null;
            _pendingPps[id] = unit;
            return;
        }

        HevcPps pps = HevcPps.Read(unit, _sps, syntaxTrace);
        _pps[pps.Id] = pps;
        _pendingPps[pps.Id] = null;
    }

    private HevcPps? ActivePps(int id)
    {
        if (_pps[id] is null && _pendingPps[id] is { } pending)
        {
            _pps[id] = HevcPps.Read(pending, _sps, null);
            _pendingPps[id] = null;
        }

        return _pps[id];
    }
}
