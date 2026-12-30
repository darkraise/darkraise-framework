namespace Darkraise.Imaging.Codecs.Heic.Hevc.Bitstream;

internal enum HevcHashType
{
    Md5,
    Crc,
    Checksum,
}

// decoded_picture_hash(), D.2.20: per colour component, 16 MD5 bytes, a 16-bit CRC or a 32-bit checksum, big-endian.
internal sealed record HevcPictureHash(HevcHashType Type, byte[][] Components);

// depth_representation_info(), I.14.2.3 (payloadType 177), as libheif reads it from an auxC (D8).
internal sealed record HevcDepthRepresentation(
    int RepresentationType,
    int? DisparityReferenceViewId,
    double? ZNear,
    double? ZFar,
    double? DMin,
    double? DMax,
    int[] NonlinearModel
);

// sei_rbsp(), 7.3.2.4, and sei_message(), 7.3.5. Messages other than the two above are skipped by their size.
internal static class HevcSei
{
    private const int RecoveryPoint = 6;
    private const int DecodedPictureHash = 132;
    private const int DepthRepresentationInfo = 177;

    // sps: the active SPS, which says how many components a picture hash covers; a hash read without one is skipped.
    internal static (HevcPictureHash? Hash, HevcDepthRepresentation? Depth) Read(
        HevcNalUnit unit,
        HevcSps? sps,
        HevcSyntaxTrace? trace
    )
    {
        ReadOnlySpan<byte> rbsp = unit.Rbsp;
        var reader = new HevcBitReader(rbsp, trace);
        HevcPictureHash? hash = null;
        HevcDepthRepresentation? depth = null;
        do
        {
            long type = ReadVariable(ref reader, "last_payload_type_byte");
            long size = ReadVariable(ref reader, "last_payload_size_byte");
            int start = (int)(reader.Position >> 3);
            if (size > rbsp.Length - start)
                throw new MalformedFileException("An HEVC SEI message's payload_size runs past its NAL unit.");
            ReadOnlySpan<byte> payload = rbsp.Slice(start, (int)size);
            if (type == DecodedPictureHash && unit.Type == HevcNalTypes.SuffixSei && sps is not null)
                hash = ReadHash(payload, sps.ChromaFormatIdc == 0 ? 1 : 3) ?? hash;
            else if (type == DepthRepresentationInfo && unit.Type == HevcNalTypes.PrefixSei)
                depth = ReadDepth(payload);
            reader.SkipBits(size * 8);
        } while (reader.MoreRbspData());

        return (hash, depth);
    }

    // recovery_poc_cnt, D.2.8: how much later in the order of output all is right when decoding begins at this picture; null
    // when nothing is said of it.
    internal static int? ReadRecovery(HevcNalUnit unit)
    {
        var reader = new HevcBitReader(unit.Rbsp, null);
        do
        {
            long type = ReadVariable(ref reader, "last_payload_type_byte");
            long size = ReadVariable(ref reader, "last_payload_size_byte");
            if (type == RecoveryPoint)
                return reader.Se("recovery_poc_cnt");
            reader.SkipBits(size * 8);
        } while (reader.MoreRbspData());

        return null;
    }

    // The ff_byte run and its last byte, (7-41).
    private static long ReadVariable(ref HevcBitReader reader, string name)
    {
        long value = 0;
        uint b;
        while ((b = reader.U(8, name)) == 0xFF)
            value += 255;
        return value + b;
    }

    // Null for a reserved hash_type, which a decoder ignores.
    private static HevcPictureHash? ReadHash(ReadOnlySpan<byte> payload, int components)
    {
        if (payload.Length < 1)
            throw new MalformedFileException("An HEVC decoded picture hash SEI is empty.");
        HevcHashType? type = payload[0] switch
        {
            0 => HevcHashType.Md5,
            1 => HevcHashType.Crc,
            2 => HevcHashType.Checksum,
            _ => null,
        };
        if (type is null)
            return null;
        int bytes = type switch
        {
            HevcHashType.Md5 => 16,
            HevcHashType.Crc => 2,
            _ => 4,
        };
        if (payload.Length < 1 + (components * bytes))
            throw new MalformedFileException("An HEVC decoded picture hash SEI is shorter than its hashes.");
        var values = new byte[components][];
        for (int c = 0; c < components; c++)
            values[c] = payload.Slice(1 + (c * bytes), bytes).ToArray();
        return new HevcPictureHash(type.Value, values);
    }

    private static HevcDepthRepresentation ReadDepth(ReadOnlySpan<byte> payload)
    {
        var reader = new HevcBitReader(payload, null);
        bool zNear = reader.Flag("z_near_flag");
        bool zFar = reader.Flag("z_far_flag");
        bool dMin = reader.Flag("d_min_flag");
        bool dMax = reader.Flag("d_max_flag");
        uint type = reader.Ue("depth_representation_type");
        if (type > 3)
            throw new MalformedFileException("An HEVC depth representation SEI's depth_representation_type is above 3.");
        int? view = null;
        if (dMin || dMax)
            view = (int)Math.Min(reader.Ue("disparity_ref_view_id"), int.MaxValue);
        double? near = zNear ? ReadElement(ref reader) : null;
        double? far = zFar ? ReadElement(ref reader) : null;
        double? min = dMin ? ReadElement(ref reader) : null;
        double? max = dMax ? ReadElement(ref reader) : null;
        int[] model = [];
        if (type == 3)
        {
            uint countMinus1 = reader.Ue("depth_nonlinear_representation_num_minus1");
            // A ue(v) entry can be one bit, so the payload alone would let the array reach 32 times its size. The model
            // maps depth sample values, which have at most 16 bits, so a longer one carries nothing a decoder can use.
            if (countMinus1 > ushort.MaxValue)
                throw new MalformedFileException("An HEVC depth representation SEI's nonlinear model has over 65,536 entries.");
            if (countMinus1 + 1L > reader.BitsLeft)
                throw new MalformedFileException("An HEVC depth representation SEI's nonlinear model runs past its payload.");
            model = new int[countMinus1 + 1];
            for (int i = 0; i < model.Length; i++)
                model[i] = (int)Math.Min(reader.Ue("depth_nonlinear_representation_model[i]"), int.MaxValue);
        }

        return new HevcDepthRepresentation((int)type, view, near, far, min, max, model);
    }

    // depth_rep_info_element(), I.14.3.3, and the value of (I-11): exponent 127 is reserved.
    private static double ReadElement(ref HevcBitReader reader)
    {
        bool negative = reader.Flag("da_sign_flag");
        int exponent = (int)reader.U(7, "da_exponent");
        int length = (int)reader.U(5, "da_mantissa_len_minus1") + 1;
        double mantissa = reader.U(length, "da_mantissa");
        if (exponent == 127)
            throw new MalformedFileException("An HEVC depth representation SEI uses the reserved exponent 127.");
        double value =
            exponent > 0 ? Math.ScaleB(1 + Math.ScaleB(mantissa, -length), exponent - 31) : Math.ScaleB(mantissa, -(30 + length));
        return negative ? -value : value;
    }
}
