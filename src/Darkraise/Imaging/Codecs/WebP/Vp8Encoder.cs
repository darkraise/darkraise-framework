// Origin: https://github.com/webmproject/libwebp/blob/v1.6.0/src/enc/syntax_enc.c
// Version: libwebp 1.6.0, ported to C#.
// Licence: BSD 3-Clause with the WebM Project's additional IP rights grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Buffers;
using Darkraise.IO.Compression;

namespace Darkraise.Imaging.Codecs.WebP;

// The lossy half of webp_enc.c's WebPEncode, and syntax_enc.c's VP8EncWrite up to the VP8 chunk's payload: the frame
// header, partition 0 and the token partitions. The RIFF, VP8X, ALPH and VP8 chunk headers are WebPSimpleWriter's.
internal static class Vp8Encoder
{
    // VP8_MAX_PARTITION0_SIZE and VP8_MAX_PARTITION_SIZE of format_constants.h.
    private const int MaxPartition0Size = 1 << 19;
    private const int MaxPartitionSize = 1 << 24;
    private const int FrameHeaderSize = 10;
    private const int Vp8Signature = 0x9d012a;

    // Hears, before each macroblock is coded, its token partition, its index in raster order and the bytes that
    // partition holds; the mismatch report names the macroblock that covers a byte with it.
    [ThreadStatic]
    internal static Action<int, int, long>? MacroblockHook;

    // The VP8 chunk's payload for the picture (its YUVA planes made with the options' Exact), coded at the options'
    // Quality and Effort.
    internal static byte[] Encode(WebPPicture picture, WebPEncoderOptions options, CancellationToken ct) =>
        Encode(picture, options, Vp8EncContext.DefaultFilterStrength, ct);

    // The same at a config's filter_strength: anim_encode.c's EncodeCandidate sets 0 for a blended lossy candidate.
    internal static byte[] Encode(WebPPicture picture, WebPEncoderOptions options, int filterStrength, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(options);
        return Write(Code(picture, options.Quality, options.Effort, filterStrength, ct));
    }

    // InitVP8Encoder, VP8EncAnalyze and the coding loop: everything VP8EncWrite reads.
    internal static Vp8EncContext Code(WebPPicture picture, int quality, int method, CancellationToken ct) =>
        Code(picture, quality, method, Vp8EncContext.DefaultFilterStrength, ct);

    internal static Vp8EncContext Code(WebPPicture picture, int quality, int method, int filterStrength, CancellationToken ct)
    {
        var enc = new Vp8EncContext(picture, quality, method, filterStrength);
        Vp8EncAnalysis.Analyze(enc, ct);
        if (!enc.UseTokens)
        {
            Vp8EncFrame.EncLoop(enc, MacroblockHook, ct);
        }
        else
        {
            Vp8EncFrame.TokenLoop(enc, MacroblockHook, ct);
        }
        return enc;
    }

    // VP8EncWrite's payload: the frame header, partition 0, the partition sizes and the token partitions, unpadded.
    internal static byte[] Write(Vp8EncContext enc)
    {
        ArgumentNullException.ThrowIfNull(enc);
        byte[] part0 = GeneratePartition0(enc);
        int size0 = part0.Length;
        if (size0 >= MaxPartition0Size)
        {
            throw new ArgumentException(
                $"The {enc.Picture.Width}x{enc.Picture.Height} lossy picture needs a {size0}-byte first partition; "
                    + $"VP8 holds at most {MaxPartition0Size - 1} (libwebp's VP8_ENC_ERROR_PARTITION0_OVERFLOW).",
                nameof(enc)
            );
        }
        long vp8Size = FrameHeaderSize + size0 + 3L * (enc.NumParts - 1);
        for (int p = 0; p < enc.NumParts; ++p)
        {
            int partSize = enc.Parts[p].Output.WrittenCount;
            if (p < enc.NumParts - 1 && partSize >= MaxPartitionSize)
            {
                throw new ArgumentException(
                    $"Token partition {p} of the lossy picture is {partSize} bytes; VP8 holds at most "
                        + $"{MaxPartitionSize - 1} (libwebp's VP8_ENC_ERROR_PARTITION_OVERFLOW).",
                    nameof(enc)
                );
            }
            vp8Size += partSize;
        }
        if (vp8Size > Array.MaxLength)
        {
            throw new ArgumentException($"A {vp8Size}-byte VP8 payload does not fit a WebP file.", nameof(enc));
        }

        var payload = new byte[vp8Size];
        PutVp8FrameHeader(payload, enc, size0);
        int at = FrameHeaderSize;
        part0.CopyTo(payload, at);
        at += size0;
        // EmitPartitionsSize
        for (int p = 0; p < enc.NumParts - 1; ++p)
        {
            int partSize = enc.Parts[p].Output.WrittenCount;
            payload[at++] = (byte)(partSize >> 0);
            payload[at++] = (byte)(partSize >> 8);
            payload[at++] = (byte)(partSize >> 16);
        }
        for (int p = 0; p < enc.NumParts; ++p)
        {
            ReadOnlySpan<byte> part = enc.Parts[p].Output.WrittenSpan;
            part.CopyTo(payload.AsSpan(at));
            at += part.Length;
        }
        return payload;
    }

    // PutVP8FrameHeader (paragraph 9.1).
    private static void PutVp8FrameHeader(Span<byte> header, Vp8EncContext enc, int size0)
    {
        uint bits =
            0 // keyframe (1b)
            | ((uint)enc.Profile << 1) // profile (3b)
            | (1u << 4) // visible (1b)
            | ((uint)size0 << 5); // partition length (19b)
        header[0] = (byte)(bits >> 0);
        header[1] = (byte)(bits >> 8);
        header[2] = (byte)(bits >> 16);
        header[3] = (Vp8Signature >> 16) & 0xff;
        header[4] = (Vp8Signature >> 8) & 0xff;
        header[5] = (Vp8Signature >> 0) & 0xff;
        int width = enc.Picture.Width,
            height = enc.Picture.Height;
        header[6] = (byte)(width & 0xff);
        header[7] = (byte)(width >> 8);
        header[8] = (byte)(height & 0xff);
        header[9] = (byte)(height >> 8);
    }

    // PutSegmentHeader: the quantizer and filter strength of every segment, as absolute values.
    private static void PutSegmentHeader(BoolEncoder bw, Vp8EncContext enc)
    {
        Vp8EncSegmentHeader hdr = enc.SegmentHdr;
        Vp8EncProba proba = enc.Proba;
        if (PutBitUniform(bw, hdr.NumSegments > 1))
        {
            // We always 'update' the quant and filter strength values
            const bool UpdateData = true;
            PutBitUniform(bw, hdr.UpdateMap);
            if (PutBitUniform(bw, UpdateData))
            {
                // we always use absolute values, not relative ones
                PutBitUniform(bw, true); // (segment_feature_mode = 1. Paragraph 9.3.)
                for (int s = 0; s < Vp8EncContext.NumMbSegments; ++s)
                {
                    bw.WriteSignedLibWebP(enc.Dqm[s].Quant, 7);
                }
                for (int s = 0; s < Vp8EncContext.NumMbSegments; ++s)
                {
                    bw.WriteSignedLibWebP(enc.Dqm[s].FStrength, 6);
                }
            }
            if (hdr.UpdateMap)
            {
                for (int s = 0; s < 3; ++s)
                {
                    if (PutBitUniform(bw, proba.Segments[s] != 255))
                    {
                        bw.WriteLiteral(proba.Segments[s], 8);
                    }
                }
            }
        }
    }

    // PutFilterHeader.
    private static void PutFilterHeader(BoolEncoder bw, Vp8EncFilterHeader hdr)
    {
        bool useLfDelta = hdr.I4x4LfDelta != 0;
        PutBitUniform(bw, hdr.Simple);
        bw.WriteLiteral((uint)hdr.Level, 6);
        bw.WriteLiteral((uint)hdr.Sharpness, 3);
        if (PutBitUniform(bw, useLfDelta))
        {
            // '0' is the default value for i4x4_lf_delta at frame #0.
            bool needUpdate = hdr.I4x4LfDelta != 0;
            if (PutBitUniform(bw, needUpdate))
            {
                // we don't use ref_lf_delta => emit four 0 bits
                bw.WriteLiteral(0, 4);
                // we use mode_lf_delta for i4x4
                bw.WriteSignedLibWebP(hdr.I4x4LfDelta, 6);
                bw.WriteLiteral(0, 3); // all others unused
            }
        }
    }

    // PutQuant: the nominal quantization parameters.
    private static void PutQuant(BoolEncoder bw, Vp8EncContext enc)
    {
        bw.WriteLiteral((uint)enc.BaseQuant, 7);
        bw.WriteSignedLibWebP(enc.DqY1Dc, 4);
        bw.WriteSignedLibWebP(enc.DqY2Dc, 4);
        bw.WriteSignedLibWebP(enc.DqY2Ac, 4);
        bw.WriteSignedLibWebP(enc.DqUvDc, 4);
        bw.WriteSignedLibWebP(enc.DqUvAc, 4);
    }

    // GeneratePartition0.
    private static byte[] GeneratePartition0(Vp8EncContext enc)
    {
        int mbSize = enc.MbW * enc.MbH;
        var output = new ArrayBufferWriter<byte>(Math.Max(mbSize * 7 / 8, 1)); // ~7 bits per macroblock
        var bw = new BoolEncoder(output);
        PutBitUniform(bw, false); // colorspace
        PutBitUniform(bw, false); // clamp type

        PutSegmentHeader(bw, enc);
        PutFilterHeader(bw, enc.FilterHdr);
        bw.WriteLiteral(
            enc.NumParts == 8 ? 3u
                : enc.NumParts == 4 ? 2u
                : enc.NumParts == 2 ? 1u
                : 0u,
            2
        );
        PutQuant(bw, enc);
        PutBitUniform(bw, false); // no proba update
        Vp8EncTokens.WriteProbas(bw, enc.Proba);
        Vp8EncTokens.CodeIntraModes(enc, bw);
        bw.FinishLibWebP();
        return output.WrittenSpan.ToArray();
    }

    // VP8PutBitUniform: a bit at probability one half.
    private static bool PutBitUniform(BoolEncoder bw, bool bit)
    {
        bw.WriteBool(bit, 128);
        return bit;
    }
}
