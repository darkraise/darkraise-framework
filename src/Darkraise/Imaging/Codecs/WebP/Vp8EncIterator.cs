// Origin: https://github.com/webmproject/libwebp/blob/v1.6.0/src/enc/iterator_enc.c
// Version: libwebp 1.6.0, ported to C#.
// Licence: BSD 3-Clause with the WebM Project's additional IP rights grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

namespace Darkraise.Imaging.Codecs.WebP;

// VP8EncIterator. libwebp's pointers become an array and an offset: YTop/UvTop point into the encoder's top samples
// or, after an Import with a scratch boundary, into that scratch; the left samples share one buffer at libwebp's
// relative offsets (u_left = y_left + 32, v_left = u_left + 16). The scratch scores and blocks hold what
// quant_enc.c keeps on the stack.
internal sealed class Vp8EncIterator
{
    public const int YLeftOffset = 1;
    public const int ULeftOffset = YLeftOffset + 16 + 16;
    public const int VLeftOffset = ULeftOffset + 16;

    private static ReadOnlySpan<byte> TopLeftI4 => [17, 21, 25, 29, 13, 17, 21, 25, 9, 13, 17, 21, 5, 9, 13, 17];

    private readonly CancellationToken _cancellationToken;

    public readonly Vp8EncContext Enc;
    public int X;
    public int Y;
    public readonly byte[] YuvIn = new byte[Vp8EncDsp.YuvSize];
    public byte[] YuvOut = new byte[Vp8EncDsp.YuvSize];
    public byte[] YuvOut2 = new byte[Vp8EncDsp.YuvSize];
    public readonly byte[] YuvP = new byte[Vp8EncDsp.PredSize];
    public readonly byte[] I4Boundary = new byte[37];
    public int I4Top;
    public int I4;
    public readonly int[] TopNz = new int[9];
    public readonly int[] LeftNz = new int[9];

    // bit_count[segment][i4 / i16 / uv].
    public readonly ulong[] BitCount = new ulong[4 * 3];
    public ulong LumaBits;
    public ulong UvBits;
    public bool DoTrellis;
    public int CountDown;
    public int CountDown0;

    // DError: [u/v][top or left].
    public readonly sbyte[] LeftDerr = new sbyte[4];
    public readonly sbyte[]? TopDerr;

    public readonly byte[] Left = new byte[VLeftOffset + 8];
    public byte[] YTop;
    public int YTopOffset;
    public byte[] UvTop;
    public int UvTopOffset;

    internal readonly Vp8ModeScore ScoreI16 = new();
    internal readonly Vp8ModeScore ScoreI4Best = new();
    internal readonly Vp8ModeScore ScoreI4 = new();
    internal readonly Vp8ModeScore ScoreI4Mode = new();
    internal readonly Vp8ModeScore ScoreUvBest = new();
    internal readonly Vp8ModeScore ScoreUv = new();

    // VP8IteratorInit.
    public Vp8EncIterator(Vp8EncContext enc, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(enc);
        Enc = enc;
        _cancellationToken = cancellationToken;
        TopDerr = enc.TopDerr;
        YTop = enc.YTop;
        UvTop = enc.UvTop;
        Reset();
    }

    public int MbIndex => Y * Enc.MbW + X;

    public ref Vp8MbInfo Mb => ref Enc.MbInfo[MbIndex];

    // Index of this macroblock's top-left mode in Enc.Preds.
    public int PredsOffset => Enc.PredsOffset + Y * 4 * Enc.PredsW + 4 * X;

    // Index of this macroblock's context in Enc.Nz.
    public int NzIndex => Vp8EncContext.NzOffset + X;

    private void InitLeft()
    {
        byte corner = (byte)(Y > 0 ? 129 : 127);
        Left[YLeftOffset - 1] = Left[ULeftOffset - 1] = Left[VLeftOffset - 1] = corner;
        Left.AsSpan(YLeftOffset, 16).Fill(129);
        Left.AsSpan(ULeftOffset, 8).Fill(129);
        Left.AsSpan(VLeftOffset, 8).Fill(129);
        LeftNz[8] = 0;
        if (TopDerr != null)
        {
            LeftDerr.AsSpan().Clear();
        }
    }

    private void InitTop()
    {
        Enc.YTop.AsSpan().Fill(127);
        Enc.UvTop.AsSpan().Fill(127);
        Enc.Nz.AsSpan(Vp8EncContext.NzOffset, Enc.MbW).Clear();
        Enc.TopDerr?.AsSpan().Clear();
    }

    public void SetRow(int y)
    {
        X = 0;
        Y = y;
        YTop = Enc.YTop;
        YTopOffset = 0;
        UvTop = Enc.UvTop;
        UvTopOffset = 0;
        InitLeft();
    }

    private void Reset()
    {
        SetRow(0);
        SetCountDown(Enc.MbW * Enc.MbH);
        InitTop();
        BitCount.AsSpan().Clear();
        DoTrellis = false;
    }

    public void SetCountDown(int countDown) => CountDown = CountDown0 = countDown;

    public bool IsDone => CountDown <= 0;

    private static void ImportBlock(byte[] src, int srcOff, int srcStride, byte[] dst, int dstOff, int w, int h, int size)
    {
        int i;
        for (i = 0; i < h; ++i)
        {
            src.AsSpan(srcOff, w).CopyTo(dst.AsSpan(dstOff));
            if (w < size)
            {
                dst.AsSpan(dstOff + w, size - w).Fill(dst[dstOff + w - 1]);
            }
            dstOff += Vp8EncDsp.Bps;
            srcOff += srcStride;
        }
        for (i = h; i < size; ++i)
        {
            dst.AsSpan(dstOff - Vp8EncDsp.Bps, size).CopyTo(dst.AsSpan(dstOff));
            dstOff += Vp8EncDsp.Bps;
        }
    }

    private static void ImportLine(byte[] src, int srcOff, int srcStride, byte[] dst, int dstOff, int len, int totalLen)
    {
        int i;
        for (i = 0; i < len; ++i, srcOff += srcStride)
        {
            dst[dstOff + i] = src[srcOff];
        }
        for (; i < totalLen; ++i)
        {
            dst[dstOff + i] = dst[dstOff + len - 1];
        }
    }

    // VP8IteratorImport(it, NULL).
    public void Import() => Import(null);

    // VP8IteratorImport; with a 32-byte tmp32 the source samples also become the left and top boundary.
    public void Import(byte[]? tmp32)
    {
        int x = X,
            y = Y;
        if (x == 0)
        {
            WebPCheckpoints.Check(WebPCheckpoint.EncodeRows, y * 16, _cancellationToken);
        }
        WebPPicture pic = Enc.Picture;
        int ysrc = (y * pic.YStride + x) * 16;
        int usrc = (y * pic.UvStride + x) * 8;
        int vsrc = (y * pic.UvStride + x) * 8;
        int w = Math.Min(pic.Width - x * 16, 16);
        int h = Math.Min(pic.Height - y * 16, 16);
        int uvW = (w + 1) >> 1;
        int uvH = (h + 1) >> 1;

        ImportBlock(pic.Y, ysrc, pic.YStride, YuvIn, Vp8EncDsp.YOff, w, h, 16);
        ImportBlock(pic.U, usrc, pic.UvStride, YuvIn, Vp8EncDsp.UOff, uvW, uvH, 8);
        ImportBlock(pic.V, vsrc, pic.UvStride, YuvIn, Vp8EncDsp.VOff, uvW, uvH, 8);

        if (tmp32 == null)
        {
            return;
        }

        if (x == 0)
        {
            InitLeft();
        }
        else
        {
            if (y == 0)
            {
                Left[YLeftOffset - 1] = Left[ULeftOffset - 1] = Left[VLeftOffset - 1] = 127;
            }
            else
            {
                Left[YLeftOffset - 1] = pic.Y[ysrc - 1 - pic.YStride];
                Left[ULeftOffset - 1] = pic.U[usrc - 1 - pic.UvStride];
                Left[VLeftOffset - 1] = pic.V[vsrc - 1 - pic.UvStride];
            }
            ImportLine(pic.Y, ysrc - 1, pic.YStride, Left, YLeftOffset, h, 16);
            ImportLine(pic.U, usrc - 1, pic.UvStride, Left, ULeftOffset, uvH, 8);
            ImportLine(pic.V, vsrc - 1, pic.UvStride, Left, VLeftOffset, uvH, 8);
        }

        YTop = tmp32;
        YTopOffset = 0;
        UvTop = tmp32;
        UvTopOffset = 16;
        if (y == 0)
        {
            tmp32.AsSpan(0, 32).Fill(127);
        }
        else
        {
            ImportLine(pic.Y, ysrc - pic.YStride, 1, tmp32, 0, w, 16);
            ImportLine(pic.U, usrc - pic.UvStride, 1, tmp32, 16, uvW, 8);
            ImportLine(pic.V, vsrc - pic.UvStride, 1, tmp32, 16 + 8, uvW, 8);
        }
    }

    // VP8IteratorExport copies only when config->show_compressed is set, which this encoder never sets.

    private static int Bit(uint nz, int n) => (nz & (1u << n)) != 0 ? 1 : 0;

    public void NzToBytes()
    {
        uint tnz = Enc.Nz[NzIndex],
            lnz = Enc.Nz[NzIndex - 1];
        int[] topNz = TopNz;
        int[] leftNz = LeftNz;

        topNz[0] = Bit(tnz, 12);
        topNz[1] = Bit(tnz, 13);
        topNz[2] = Bit(tnz, 14);
        topNz[3] = Bit(tnz, 15);
        topNz[4] = Bit(tnz, 18);
        topNz[5] = Bit(tnz, 19);
        topNz[6] = Bit(tnz, 22);
        topNz[7] = Bit(tnz, 23);
        topNz[8] = Bit(tnz, 24);

        leftNz[0] = Bit(lnz, 3);
        leftNz[1] = Bit(lnz, 7);
        leftNz[2] = Bit(lnz, 11);
        leftNz[3] = Bit(lnz, 15);
        leftNz[4] = Bit(lnz, 17);
        leftNz[5] = Bit(lnz, 19);
        leftNz[6] = Bit(lnz, 21);
        leftNz[7] = Bit(lnz, 23);
    }

    public void BytesToNz()
    {
        uint nz = 0;
        int[] topNz = TopNz;
        int[] leftNz = LeftNz;
        nz |= (uint)((topNz[0] << 12) | (topNz[1] << 13));
        nz |= (uint)((topNz[2] << 14) | (topNz[3] << 15));
        nz |= (uint)((topNz[4] << 18) | (topNz[5] << 19));
        nz |= (uint)((topNz[6] << 22) | (topNz[7] << 23));
        nz |= (uint)(topNz[8] << 24);
        nz |= (uint)((leftNz[0] << 3) | (leftNz[1] << 7));
        nz |= (uint)(leftNz[2] << 11);
        nz |= (uint)((leftNz[4] << 17) | (leftNz[6] << 21));

        Enc.Nz[NzIndex] = nz;
    }

    public void SaveBoundary()
    {
        Vp8EncContext enc = Enc;
        int x = X,
            y = Y;
        byte[] yuvOut = YuvOut;
        const int ysrc = Vp8EncDsp.YOff;
        const int uvsrc = Vp8EncDsp.UOff;
        if (x < enc.MbW - 1)
        {
            for (int i = 0; i < 16; ++i)
            {
                Left[YLeftOffset + i] = yuvOut[ysrc + 15 + i * Vp8EncDsp.Bps];
            }
            for (int i = 0; i < 8; ++i)
            {
                Left[ULeftOffset + i] = yuvOut[uvsrc + 7 + i * Vp8EncDsp.Bps];
                Left[VLeftOffset + i] = yuvOut[uvsrc + 15 + i * Vp8EncDsp.Bps];
            }
            Left[YLeftOffset - 1] = YTop[YTopOffset + 15];
            Left[ULeftOffset - 1] = UvTop[UvTopOffset + 0 + 7];
            Left[VLeftOffset - 1] = UvTop[UvTopOffset + 8 + 7];
        }
        if (y < enc.MbH - 1)
        {
            yuvOut.AsSpan(ysrc + 15 * Vp8EncDsp.Bps, 16).CopyTo(YTop.AsSpan(YTopOffset));
            yuvOut.AsSpan(uvsrc + 7 * Vp8EncDsp.Bps, 8 + 8).CopyTo(UvTop.AsSpan(UvTopOffset));
        }
    }

    public bool Next()
    {
        if (++X == Enc.MbW)
        {
            SetRow(++Y);
        }
        else
        {
            YTopOffset += 16;
            UvTopOffset += 16;
        }
        return 0 < --CountDown;
    }

    // VP8SetIntra16Mode.
    public void SetIntra16Mode(int mode)
    {
        int preds = PredsOffset;
        for (int y = 0; y < 4; ++y)
        {
            Enc.Preds.AsSpan(preds, 4).Fill((byte)mode);
            preds += Enc.PredsW;
        }
        Mb.Type = 1;
    }

    // VP8SetIntra4Mode.
    public void SetIntra4Mode(ReadOnlySpan<byte> modes)
    {
        int preds = PredsOffset;
        for (int y = 4; y > 0; --y)
        {
            modes[..4].CopyTo(Enc.Preds.AsSpan(preds));
            preds += Enc.PredsW;
            modes = modes[4..];
        }
        Mb.Type = 0;
    }

    public void SetIntraUVMode(int mode) => Mb.UvMode = (byte)(mode & 3);

    public void SetSkip(bool skip) => Mb.Skip = skip;

    public void SetSegment(int segment) => Mb.Segment = (byte)(segment & 3);

    public void StartI4()
    {
        Vp8EncContext enc = Enc;
        I4 = 0;
        I4Top = TopLeftI4[0];

        for (int i = 0; i < 17; ++i)
        {
            I4Boundary[i] = Left[YLeftOffset + 15 - i];
        }
        for (int i = 0; i < 16; ++i)
        {
            I4Boundary[17 + i] = YTop[YTopOffset + i];
        }
        if (X < enc.MbW - 1)
        {
            for (int i = 16; i < 16 + 4; ++i)
            {
                I4Boundary[17 + i] = YTop[YTopOffset + i];
            }
        }
        else
        {
            for (int i = 16; i < 16 + 4; ++i)
            {
                I4Boundary[17 + i] = I4Boundary[17 + 15];
            }
        }
        NzToBytes();
    }

    // yuvOut[yuvOutOff..] is the luma block the reconstructed 4x4 blocks are in.
    public bool RotateI4(byte[] yuvOut, int yuvOutOff)
    {
        int blk = yuvOutOff + Vp8EncQuant.Scan[I4];
        int top = I4Top;

        for (int i = 0; i <= 3; ++i)
        {
            I4Boundary[top - 4 + i] = yuvOut[blk + i + 3 * Vp8EncDsp.Bps];
        }
        if ((I4 & 3) != 3)
        {
            for (int i = 0; i <= 2; ++i)
            {
                I4Boundary[top + i] = yuvOut[blk + 3 + (2 - i) * Vp8EncDsp.Bps];
            }
        }
        else
        {
            for (int i = 0; i <= 3; ++i)
            {
                I4Boundary[top + i] = I4Boundary[top + i + 4];
            }
        }
        ++I4;
        if (I4 == 16)
        {
            return false;
        }

        I4Top = TopLeftI4[I4];
        return true;
    }
}
