// Origin: https://github.com/webmproject/libwebp/blob/v1.6.0/src/enc/webp_enc.c
// Version: libwebp 1.6.0, ported to C#.
// Licence: BSD 3-Clause with the WebM Project's additional IP rights grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

namespace Darkraise.Imaging.Codecs.WebP;

internal enum Vp8RdLevel
{
    None = 0,
    Basic = 1,
    Trellis = 2,
    TrellisAll = 3,
}

// VP8Matrix.
internal sealed class Vp8Matrix
{
    public readonly ushort[] Q = new ushort[16];
    public readonly ushort[] IQ = new ushort[16];
    public readonly uint[] Bias = new uint[16];
    public readonly uint[] ZThresh = new uint[16];
    public readonly ushort[] Sharpen = new ushort[16];

    public void CopyFrom(Vp8Matrix other)
    {
        other.Q.CopyTo(Q, 0);
        other.IQ.CopyTo(IQ, 0);
        other.Bias.CopyTo(Bias, 0);
        other.ZThresh.CopyTo(ZThresh, 0);
        other.Sharpen.CopyTo(Sharpen, 0);
    }
}

// VP8SegmentInfo. libwebp's lambda_trellis is never assigned (always 0) and is left out.
internal sealed class Vp8SegmentInfo
{
    public readonly Vp8Matrix Y1 = new();
    public readonly Vp8Matrix Y2 = new();
    public readonly Vp8Matrix Uv = new();
    public int Alpha;
    public int Beta;
    public int Quant;
    public int FStrength;
    public int MaxEdge;
    public int MinDisto;
    public int LambdaI16;
    public int LambdaI4;
    public int LambdaUv;
    public int LambdaMode;
    public int TLambda;
    public int LambdaTrellisI16;
    public int LambdaTrellisI4;
    public int LambdaTrellisUv;
    public long I4Penalty;

    public void CopyFrom(Vp8SegmentInfo other)
    {
        Y1.CopyFrom(other.Y1);
        Y2.CopyFrom(other.Y2);
        Uv.CopyFrom(other.Uv);
        Alpha = other.Alpha;
        Beta = other.Beta;
        Quant = other.Quant;
        FStrength = other.FStrength;
        MaxEdge = other.MaxEdge;
        MinDisto = other.MinDisto;
        LambdaI16 = other.LambdaI16;
        LambdaI4 = other.LambdaI4;
        LambdaUv = other.LambdaUv;
        LambdaMode = other.LambdaMode;
        TLambda = other.TLambda;
        LambdaTrellisI16 = other.LambdaTrellisI16;
        LambdaTrellisI4 = other.LambdaTrellisI4;
        LambdaTrellisUv = other.LambdaTrellisUv;
        I4Penalty = other.I4Penalty;
    }
}

// VP8EncProba. Coeffs and Stats are [type][band][ctx][proba] (4 x 8 x 3 x 11), LevelCost is
// [type][band][ctx][level 0..67]; RemappedCosts[type][position 0..15][ctx] holds the offset into LevelCost of the
// table for that position's band, as libwebp's pointer map does.
internal sealed class Vp8EncProba
{
    public const int NumTypes = 4;
    public const int NumBands = 8;
    public const int NumCtx = 3;
    public const int NumProbas = 11;
    public const int MaxVariableLevel = 67;
    public const int LevelCostSize = MaxVariableLevel + 1;

    public readonly byte[] Segments = new byte[3];
    public byte SkipProba;
    public readonly byte[] Coeffs = new byte[NumTypes * NumBands * NumCtx * NumProbas];
    public readonly uint[] Stats = new uint[NumTypes * NumBands * NumCtx * NumProbas];
    public readonly ushort[] LevelCost = new ushort[NumTypes * NumBands * NumCtx * LevelCostSize];
    public readonly int[] RemappedCosts = new int[NumTypes * 16 * NumCtx];
    public bool Dirty;
    public bool UseSkipProba;
    public int NbSkip;

    public static int ProbaIndex(int type, int band, int ctx) => ((type * NumBands + band) * NumCtx + ctx) * NumProbas;

    public static int LevelCostIndex(int type, int band, int ctx) => ((type * NumBands + band) * NumCtx + ctx) * LevelCostSize;

    public static int RemappedIndex(int type, int position, int ctx) => (type * 16 + position) * NumCtx + ctx;
}

internal sealed class Vp8EncSegmentHeader
{
    public int NumSegments;
    public bool UpdateMap;
    public int Size;
}

internal sealed class Vp8EncFilterHeader
{
    public bool Simple;
    public int Level;
    public int Sharpness;
    public int I4x4LfDelta;
}

// VP8MBInfo: Type 0 is intra 4x4, 1 intra 16x16.
internal struct Vp8MbInfo
{
    public byte Type;
    public byte UvMode;
    public bool Skip;
    public byte Segment;
    public byte Alpha;
}

// The VP8Encoder of enc/vp8i_enc.h as InitVP8Encoder builds it for a WebPConfigInit configuration with the given
// quality and method. The WebPConfig fields it reads are kept as fields of their own.
internal sealed class Vp8EncContext
{
    public const int NumMbSegments = 4;
    public const int ErrorDiffusionQuality = 98;
    public const byte BDcPred = 0;

    public readonly WebPPicture Picture;

    public readonly float ConfigQuality;
    public readonly int SnsStrength;
    public readonly int FilterStrength;
    public readonly int FilterSharpness;
    public readonly int FilterType;
    public readonly int ConfigSegments;
    public readonly int Pass;
    public readonly int Partitions;
    public readonly int PartitionLimit;
    public readonly int Preprocessing;
    public readonly int Autofilter;
    public readonly bool EmulateJpegSize;
    public readonly bool LowMemory;
    public readonly int TargetSize;
    public readonly float TargetPsnr;

    public readonly Vp8EncFilterHeader FilterHdr = new();
    public readonly Vp8EncSegmentHeader SegmentHdr = new();
    public readonly int Profile;

    public readonly int MbW;
    public readonly int MbH;
    public readonly int PredsW;
    public int NumParts;
    public readonly bool HasAlpha;

    public readonly Vp8SegmentInfo[] Dqm = [new(), new(), new(), new()];
    public int BaseQuant;
    public int Alpha;
    public int UvAlpha;
    public int DqY1Dc;
    public int DqY2Dc;
    public int DqY2Ac;
    public int DqUvDc;
    public int DqUvAc;

    public readonly Vp8EncProba Proba = new();

    // enc->parts, made by the coding loop, and the token buffer of VP8EncTokenLoop.
    public Vp8EncPartition[] Parts = [];
    public readonly Vp8TokenBuffer Tokens = new();

    public int Method;
    public Vp8RdLevel RdOptLevel;
    public int MaxI4HeaderBits;
    public long MbHeaderLimit;
    public bool DoSearch;
    public bool UseTokens;

    public readonly Vp8MbInfo[] MbInfo;

    // (4 * MbW + 1) x (4 * MbH + 1) intra modes; PredsOffset is libwebp's enc->preds, one row and one column inside the
    // border of B_DC_PRED.
    public readonly byte[] Preds;
    public readonly int PredsOffset;

    // MbW + 1 non-zero contexts; NzOffset is libwebp's enc->nz, so Nz[NzOffset - 1] is the constant left context.
    public readonly uint[] Nz;
    public const int NzOffset = 1;

    public readonly byte[] YTop;
    public readonly byte[] UvTop;

    // DError per macroblock column: [x][u/v][top or left], null when error diffusion is off.
    public readonly sbyte[]? TopDerr;

    // WebPConfigInit's filter_strength.
    public const int DefaultFilterStrength = 60;

    public Vp8EncContext(WebPPicture picture, int quality, int method)
        : this(picture, quality, method, DefaultFilterStrength) { }

    public Vp8EncContext(WebPPicture picture, int quality, int method, int filterStrength)
    {
        ArgumentNullException.ThrowIfNull(picture);
        ArgumentOutOfRangeException.ThrowIfLessThan(quality, 0);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(quality, 100);
        ArgumentOutOfRangeException.ThrowIfLessThan(method, 0);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(method, 6);
        ArgumentOutOfRangeException.ThrowIfLessThan(filterStrength, 0);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(filterStrength, 100);
        Picture = picture;
        ConfigQuality = quality;
        Method = method;
        SnsStrength = 50;
        FilterStrength = filterStrength;
        FilterSharpness = 0;
        FilterType = 1;
        ConfigSegments = 4;
        Pass = 1;
        Partitions = 0;
        PartitionLimit = 0;
        Preprocessing = 0;
        Autofilter = 0;
        EmulateJpegSize = false;
        LowMemory = false;
        TargetSize = 0;
        TargetPsnr = 0;

        bool useFilter = FilterStrength > 0 || Autofilter > 0;
        MbW = (picture.Width + 15) >> 4;
        MbH = (picture.Height + 15) >> 4;
        PredsW = 4 * MbW + 1;
        int predsH = 4 * MbH + 1;
        int topStride = MbW * 16;
        bool useTopDerr = ConfigQuality <= ErrorDiffusionQuality || Pass > 1;

        NumParts = 1 << Partitions;
        MbInfo = new Vp8MbInfo[MbW * MbH];
        Preds = new byte[PredsW * predsH];
        PredsOffset = 1 + PredsW;
        Nz = new uint[MbW + 1];
        YTop = new byte[topStride];
        UvTop = new byte[topStride];
        TopDerr = useTopDerr ? new sbyte[MbW * 4] : null;

        Profile = useFilter ? (FilterType == 1 ? 0 : 1) : 2;

        MapConfigToTools();
        DefaultProbas();
        ResetSegmentHeader();
        ResetFilterHeader();
        ResetBoundaryPredictions();
        HasAlpha = picture.HasTransparency();
    }

    private void ResetSegmentHeader()
    {
        SegmentHdr.NumSegments = ConfigSegments;
        SegmentHdr.UpdateMap = SegmentHdr.NumSegments > 1;
        SegmentHdr.Size = 0;
    }

    private void ResetFilterHeader()
    {
        FilterHdr.Simple = true;
        FilterHdr.Level = 0;
        FilterHdr.Sharpness = 0;
        FilterHdr.I4x4LfDelta = 0;
    }

    private void ResetBoundaryPredictions()
    {
        int top = PredsOffset - PredsW;
        int left = PredsOffset - 1;
        for (int i = -1; i < 4 * MbW; ++i)
        {
            Preds[top + i] = BDcPred;
        }
        for (int i = 0; i < 4 * MbH; ++i)
        {
            Preds[left + i * PredsW] = BDcPred;
        }
        Nz[NzOffset - 1] = 0;
    }

    private void MapConfigToTools()
    {
        int limit = 100 - PartitionLimit;
        RdOptLevel =
            Method >= 6 ? Vp8RdLevel.TrellisAll
            : Method >= 5 ? Vp8RdLevel.Trellis
            : Method >= 3 ? Vp8RdLevel.Basic
            : Vp8RdLevel.None;
        MaxI4HeaderBits = 256 * 16 * 16 * (limit * limit) / (100 * 100);

        MbHeaderLimit = 256L * 510 * 8 * 1024 / (MbW * MbH);

        DoSearch = TargetSize > 0 || TargetPsnr > 0;
        if (!LowMemory)
        {
            UseTokens = RdOptLevel >= Vp8RdLevel.Basic;
            if (UseTokens)
            {
                NumParts = 1;
            }
        }
    }

    // VP8DefaultProbas of enc/tree_enc.c.
    private void DefaultProbas()
    {
        Proba.UseSkipProba = false;
        Proba.Segments.AsSpan().Fill(255);
        Vp8Tables.CoefficientProbabilities.CopyTo(Proba.Coeffs);
        Proba.Dirty = true;
    }
}
