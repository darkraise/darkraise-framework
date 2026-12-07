// Origin: https://github.com/webmproject/libwebp/blob/v1.6.0/src/enc/picture_csp_enc.c
// Version: libwebp 1.6.0, ported to C#.
// Licence: BSD 3-Clause with the WebM Project's additional IP rights grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

namespace Darkraise.Imaging.Codecs.WebP;

// The YUVA picture WebPEncode codes in a lossy encode: WebPPictureARGBToYUVADithered with no dithering (the fast,
// gamma-compressed conversion, never the sharp one), then, unless exact, WebPCleanupTransparentArea of
// enc/picture_tools_enc.c. Also ports VP8RGBToY/U/V of dsp/yuv.h, WebPConvertRGBA32ToUV_C of dsp/yuv.c and
// ExtractAlpha_C of dsp/alpha_processing.c.
internal sealed class WebPPicture
{
    private const int YuvFix = 16;
    private const int YuvHalf = 1 << (YuvFix - 1);
    private const int GammaFix = 12;
    private const int GammaTabFix = 7;
    private const int GammaTabSize = 1 << (GammaFix - GammaTabFix);
    private const double KGamma = 0.80;
    private const int KGammaScale = (1 << GammaFix) - 1;
    private const int KGammaTabScale = 1 << GammaTabFix;
    private const int KGammaTabRounder = (1 << GammaTabFix) >> 1;
    private const int KAlphaFix = 19;
    private const int CleanupSize = 8;
    private const int CleanupSize2 = CleanupSize / 2;

    private static readonly ushort[] GammaToLinearTab = BuildGammaToLinearTab();
    private static readonly int[] LinearToGammaTab = BuildLinearToGammaTab();

    private static ushort[] BuildGammaToLinearTab()
    {
        const double norm = 1.0 / 255.0;
        ushort[] table = new ushort[256];
        for (int v = 0; v <= 255; ++v)
        {
            table[v] = (ushort)(WebPMath.Pow(norm * v, KGamma) * KGammaScale + .5);
        }
        return table;
    }

    private static int[] BuildLinearToGammaTab()
    {
        double scale = (double)(1 << GammaTabFix) / KGammaScale;
        int[] table = new int[GammaTabSize + 1];
        for (int v = 0; v <= GammaTabSize; ++v)
        {
            table[v] = (int)(255.0 * WebPMath.Pow(scale * v, 1.0 / KGamma) + .5);
        }
        return table;
    }

    public int Width { get; }
    public int Height { get; }
    public byte[] Y { get; }
    public byte[] U { get; }
    public byte[] V { get; }

    // Null when every alpha value is 255, as libwebp then allocates no alpha plane.
    public byte[]? A { get; }

    public int YStride => Width;
    public int UvStride => (Width + 1) / 2;
    public int AStride => Width;

    private WebPPicture(int width, int height, bool hasAlpha)
    {
        Width = width;
        Height = height;
        int uvWidth = (width + 1) >> 1;
        int uvHeight = (height + 1) >> 1;
        Y = new byte[width * height];
        U = new byte[uvWidth * uvHeight];
        V = new byte[uvWidth * uvHeight];
        A = hasAlpha ? new byte[width * height] : null;
    }

    // argb holds 0xAARRGGBB words, width per row.
    public static WebPPicture FromArgb(ReadOnlySpan<uint> argb, int width, int height, bool exact)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(width, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(height, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(argb.Length, width * height);
        bool hasAlpha = CheckNonOpaque(argb[..(width * height)]);
        WebPPicture picture = new(width, height, hasAlpha);
        picture.ImportYuvaFromRgba(argb, hasAlpha);
        if (!exact)
        {
            picture.CleanupTransparentArea();
        }
        return picture;
    }

    // WebPPictureHasTransparency of the converted picture.
    public bool HasTransparency()
    {
        if (A == null)
        {
            return false;
        }
        for (int y = 0; y < Height; ++y)
        {
            ReadOnlySpan<byte> row = A.AsSpan(y * AStride, Width);
            foreach (byte a in row)
            {
                if (a != 0xff)
                {
                    return true;
                }
            }
        }
        return false;
    }

    private static bool CheckNonOpaque(ReadOnlySpan<uint> argb)
    {
        foreach (uint p in argb)
        {
            if ((p >> 24) != 0xff)
            {
                return true;
            }
        }
        return false;
    }

    private static uint GammaToLinear(int v) => GammaToLinearTab[v];

    private static int Interpolate(int v)
    {
        int tabPos = v >> (GammaTabFix + 2);
        int x = v & ((KGammaTabScale << 2) - 1);
        int v0 = LinearToGammaTab[tabPos];
        int v1 = LinearToGammaTab[tabPos + 1];
        return v1 * x + v0 * ((KGammaTabScale << 2) - x);
    }

    private static int LinearToGamma(uint baseValue, int shift)
    {
        int y = Interpolate((int)(baseValue << shift));
        return (y + KGammaTabRounder) >> GammaTabFix;
    }

    private static int RgbToY(int r, int g, int b, int rounding)
    {
        int luma = 16839 * r + 33059 * g + 6420 * b;
        return (luma + rounding + (16 << YuvFix)) >> YuvFix;
    }

    private static int ClipUv(int uv, int rounding)
    {
        uv = (uv + rounding + (128 << (YuvFix + 2))) >> (YuvFix + 2);
        return (uv & ~0xff) == 0 ? uv
            : uv < 0 ? 0
            : 255;
    }

    private static int RgbToU(int r, int g, int b, int rounding) => ClipUv(-9719 * r - 19081 * g + 28800 * b, rounding);

    private static int RgbToV(int r, int g, int b, int rounding) => ClipUv(+28800 * r - 24116 * g - 4684 * b, rounding);

    private static int Ch(uint p, int shift) => (int)((p >> shift) & 0xff);

    // The four samples of a 2x2 block: p01 is the right neighbour (the pixel itself when step is 0), p10 the one below
    // (the pixel itself on a lone last row).
    private static int Sum4(uint p00, uint p01, uint p10, uint p11, int shift) =>
        LinearToGamma(
            GammaToLinear(Ch(p00, shift))
                + GammaToLinear(Ch(p01, shift))
                + GammaToLinear(Ch(p10, shift))
                + GammaToLinear(Ch(p11, shift)),
            0
        );

    private static int Sum2(uint p00, uint p10, int shift) =>
        LinearToGamma(GammaToLinear(Ch(p00, shift)) + GammaToLinear(Ch(p10, shift)), 1);

    private static int LinearToGammaWeighted(uint p00, uint p01, uint p10, uint p11, uint totalA, int shift)
    {
        uint sum =
            (uint)Ch(p00, 24) * GammaToLinear(Ch(p00, shift))
            + (uint)Ch(p01, 24) * GammaToLinear(Ch(p01, shift))
            + (uint)Ch(p10, 24) * GammaToLinear(Ch(p10, shift))
            + (uint)Ch(p11, 24) * GammaToLinear(Ch(p11, shift));
        return LinearToGamma((sum * InvAlphaTable[(int)totalA]) >> (KAlphaFix - 2), 0);
    }

    private static void AccumulateRgba(ReadOnlySpan<uint> argb, int rowStart, int rgbStride, Span<ushort> dst, int width)
    {
        int i,
            j,
            d = 0;
        for (i = 0, j = rowStart; i < (width >> 1); i += 1, j += 2, d += 4)
        {
            uint p00 = argb[j],
                p01 = argb[j + 1],
                p10 = argb[j + rgbStride],
                p11 = argb[j + rgbStride + 1];
            uint a = (uint)(Ch(p00, 24) + Ch(p10, 24) + (Ch(p01, 24) + Ch(p11, 24)));
            int r,
                g,
                b;
            if (a == 4 * 0xff || a == 0)
            {
                r = Sum4(p00, p01, p10, p11, 16);
                g = Sum4(p00, p01, p10, p11, 8);
                b = Sum4(p00, p01, p10, p11, 0);
            }
            else
            {
                r = LinearToGammaWeighted(p00, p01, p10, p11, a, 16);
                g = LinearToGammaWeighted(p00, p01, p10, p11, a, 8);
                b = LinearToGammaWeighted(p00, p01, p10, p11, a, 0);
            }
            dst[d + 0] = (ushort)r;
            dst[d + 1] = (ushort)g;
            dst[d + 2] = (ushort)b;
            dst[d + 3] = (ushort)a;
        }
        if ((width & 1) != 0)
        {
            uint p00 = argb[j],
                p10 = argb[j + rgbStride];
            uint a = 2u * (uint)(Ch(p00, 24) + Ch(p10, 24));
            int r,
                g,
                b;
            if (a == 4 * 0xff || a == 0)
            {
                r = Sum2(p00, p10, 16);
                g = Sum2(p00, p10, 8);
                b = Sum2(p00, p10, 0);
            }
            else
            {
                r = LinearToGammaWeighted(p00, p00, p10, p10, a, 16);
                g = LinearToGammaWeighted(p00, p00, p10, p10, a, 8);
                b = LinearToGammaWeighted(p00, p00, p10, p10, a, 0);
            }
            dst[d + 0] = (ushort)r;
            dst[d + 1] = (ushort)g;
            dst[d + 2] = (ushort)b;
            dst[d + 3] = (ushort)a;
        }
    }

    private static void AccumulateRgb(ReadOnlySpan<uint> argb, int rowStart, int rgbStride, Span<ushort> dst, int width)
    {
        int i,
            j,
            d = 0;
        for (i = 0, j = rowStart; i < (width >> 1); i += 1, j += 2, d += 4)
        {
            uint p00 = argb[j],
                p01 = argb[j + 1],
                p10 = argb[j + rgbStride],
                p11 = argb[j + rgbStride + 1];
            dst[d + 0] = (ushort)Sum4(p00, p01, p10, p11, 16);
            dst[d + 1] = (ushort)Sum4(p00, p01, p10, p11, 8);
            dst[d + 2] = (ushort)Sum4(p00, p01, p10, p11, 0);
        }
        if ((width & 1) != 0)
        {
            uint p00 = argb[j],
                p10 = argb[j + rgbStride];
            dst[d + 0] = (ushort)Sum2(p00, p10, 16);
            dst[d + 1] = (ushort)Sum2(p00, p10, 8);
            dst[d + 2] = (ushort)Sum2(p00, p10, 0);
        }
    }

    private static void ConvertRowToY(ReadOnlySpan<uint> argb, int rowStart, Span<byte> dstY, int width)
    {
        for (int i = 0; i < width; ++i)
        {
            uint p = argb[rowStart + i];
            dstY[i] = (byte)RgbToY(Ch(p, 16), Ch(p, 8), Ch(p, 0), YuvHalf);
        }
    }

    private static void ConvertRgba32ToUv(ReadOnlySpan<ushort> rgb, Span<byte> u, Span<byte> v, int width)
    {
        for (int i = 0; i < width; ++i)
        {
            int r = rgb[4 * i + 0],
                g = rgb[4 * i + 1],
                b = rgb[4 * i + 2];
            u[i] = (byte)RgbToU(r, g, b, YuvHalf << 2);
            v[i] = (byte)RgbToV(r, g, b, YuvHalf << 2);
        }
    }

    // Returns true when every extracted value is 255.
    private static bool ExtractAlpha(
        ReadOnlySpan<uint> argb,
        int rowStart,
        int argbStride,
        int width,
        int height,
        Span<byte> alpha,
        int alphaStride
    )
    {
        uint alphaMask = 0xff;
        for (int j = 0; j < height; ++j)
        {
            for (int i = 0; i < width; ++i)
            {
                uint alphaValue = argb[rowStart + j * argbStride + i] >> 24;
                alpha[j * alphaStride + i] = (byte)alphaValue;
                alphaMask &= alphaValue;
            }
        }
        return alphaMask == 0xff;
    }

    private void ImportYuvaFromRgba(ReadOnlySpan<uint> argb, bool hasAlpha)
    {
        int width = Width;
        int height = Height;
        int rgbStride = width;
        int uvWidth = (width + 1) >> 1;
        ushort[] tmpRgb = new ushort[4 * uvWidth];
        int dstY = 0,
            dstUv = 0,
            dstA = 0,
            row = 0;

        for (int y = 0; y < (height >> 1); ++y)
        {
            bool rowsHaveAlpha = hasAlpha;
            ConvertRowToY(argb, row, Y.AsSpan(dstY), width);
            ConvertRowToY(argb, row + rgbStride, Y.AsSpan(dstY + YStride), width);
            dstY += 2 * YStride;
            if (hasAlpha)
            {
                rowsHaveAlpha &= !ExtractAlpha(argb, row, rgbStride, width, 2, A.AsSpan(dstA), AStride);
                dstA += 2 * AStride;
            }
            if (!rowsHaveAlpha)
            {
                AccumulateRgb(argb, row, rgbStride, tmpRgb, width);
            }
            else
            {
                AccumulateRgba(argb, row, rgbStride, tmpRgb, width);
            }
            ConvertRgba32ToUv(tmpRgb, U.AsSpan(dstUv), V.AsSpan(dstUv), uvWidth);
            dstUv += UvStride;
            row += 2 * rgbStride;
        }
        if ((height & 1) != 0)
        {
            bool rowHasAlpha = hasAlpha;
            ConvertRowToY(argb, row, Y.AsSpan(dstY), width);
            if (rowHasAlpha)
            {
                rowHasAlpha &= !ExtractAlpha(argb, row, 0, width, 1, A.AsSpan(dstA), 0);
            }
            if (!rowHasAlpha)
            {
                AccumulateRgb(argb, row, 0, tmpRgb, width);
            }
            else
            {
                AccumulateRgba(argb, row, 0, tmpRgb, width);
            }
            ConvertRgba32ToUv(tmpRgb, U.AsSpan(dstUv), V.AsSpan(dstUv), uvWidth);
        }
    }

    private static void Flatten(Span<byte> plane, int offset, int v, int stride, int size)
    {
        for (int y = 0; y < size; ++y)
        {
            plane.Slice(offset + y * stride, size).Fill((byte)v);
        }
    }

    // Smoothens the luma of transparent pixels; returns true if the whole block is transparent.
    private static bool SmoothenBlock(
        byte[] a,
        int aOff,
        int aStride,
        byte[] yPlane,
        int yOff,
        int yStride,
        int width,
        int height
    )
    {
        int sum = 0,
            count = 0;
        for (int y = 0; y < height; ++y)
        {
            for (int x = 0; x < width; ++x)
            {
                if (a[aOff + y * aStride + x] != 0)
                {
                    ++count;
                    sum += yPlane[yOff + y * yStride + x];
                }
            }
        }
        if (count > 0 && count < width * height)
        {
            byte avg = (byte)(sum / count);
            for (int y = 0; y < height; ++y)
            {
                for (int x = 0; x < width; ++x)
                {
                    if (a[aOff + y * aStride + x] == 0)
                    {
                        yPlane[yOff + y * yStride + x] = avg;
                    }
                }
            }
        }
        return count == 0;
    }

    // WebPCleanupTransparentArea of enc/picture_tools_enc.c, YUV branch.
    private void CleanupTransparentArea()
    {
        if (A == null)
        {
            return;
        }
        int width = Width;
        int height = Height;
        int yStride = YStride;
        int uvStride = UvStride;
        int aStride = AStride;
        int yPtr = 0,
            uvPtr = 0,
            aPtr = 0;
        int values0 = 0,
            values1 = 0,
            values2 = 0;
        int x,
            y;
        for (y = 0; y + CleanupSize <= height; y += CleanupSize)
        {
            bool needReset = true;
            for (x = 0; x + CleanupSize <= width; x += CleanupSize)
            {
                if (SmoothenBlock(A, aPtr + x, aStride, Y, yPtr + x, yStride, CleanupSize, CleanupSize))
                {
                    if (needReset)
                    {
                        values0 = Y[yPtr + x];
                        values1 = U[uvPtr + (x >> 1)];
                        values2 = V[uvPtr + (x >> 1)];
                        needReset = false;
                    }
                    Flatten(Y, yPtr + x, values0, yStride, CleanupSize);
                    Flatten(U, uvPtr + (x >> 1), values1, uvStride, CleanupSize2);
                    Flatten(V, uvPtr + (x >> 1), values2, uvStride, CleanupSize2);
                }
                else
                {
                    needReset = true;
                }
            }
            if (x < width)
            {
                SmoothenBlock(A, aPtr + x, aStride, Y, yPtr + x, yStride, width - x, CleanupSize);
            }
            aPtr += CleanupSize * aStride;
            yPtr += CleanupSize * yStride;
            uvPtr += CleanupSize2 * uvStride;
        }
        if (y < height)
        {
            int subHeight = height - y;
            for (x = 0; x + CleanupSize <= width; x += CleanupSize)
            {
                SmoothenBlock(A, aPtr + x, aStride, Y, yPtr + x, yStride, CleanupSize, subHeight);
            }
            if (x < width)
            {
                SmoothenBlock(A, aPtr + x, aStride, Y, yPtr + x, yStride, width - x, subHeight);
            }
        }
    }

    // kInvAlpha: (1 << kAlphaFix) / a.
    // csharpier-ignore
    private static ReadOnlySpan<uint> InvAlphaTable =>
    [
        0, 524288, 262144, 174762, 131072, 104857, 87381, 74898, 65536, 58254, 52428, 47662, 43690, 40329, 37449, 34952,
        32768, 30840, 29127, 27594, 26214, 24966, 23831, 22795, 21845, 20971, 20164, 19418, 18724, 18078, 17476, 16912,
        16384, 15887, 15420, 14979, 14563, 14169, 13797, 13443, 13107, 12787, 12483, 12192, 11915, 11650, 11397, 11155,
        10922, 10699, 10485, 10280, 10082, 9892, 9709, 9532, 9362, 9198, 9039, 8886, 8738, 8594, 8456, 8322,
        8192, 8065, 7943, 7825, 7710, 7598, 7489, 7384, 7281, 7182, 7084, 6990, 6898, 6808, 6721, 6636,
        6553, 6472, 6393, 6316, 6241, 6168, 6096, 6026, 5957, 5890, 5825, 5761, 5698, 5637, 5577, 5518,
        5461, 5405, 5349, 5295, 5242, 5190, 5140, 5090, 5041, 4993, 4946, 4899, 4854, 4809, 4766, 4723,
        4681, 4639, 4599, 4559, 4519, 4481, 4443, 4405, 4369, 4332, 4297, 4262, 4228, 4194, 4161, 4128,
        4096, 4064, 4032, 4002, 3971, 3942, 3912, 3883, 3855, 3826, 3799, 3771, 3744, 3718, 3692, 3666,
        3640, 3615, 3591, 3566, 3542, 3518, 3495, 3472, 3449, 3426, 3404, 3382, 3360, 3339, 3318, 3297,
        3276, 3256, 3236, 3216, 3196, 3177, 3158, 3139, 3120, 3102, 3084, 3066, 3048, 3030, 3013, 2995,
        2978, 2962, 2945, 2928, 2912, 2896, 2880, 2864, 2849, 2833, 2818, 2803, 2788, 2774, 2759, 2744,
        2730, 2716, 2702, 2688, 2674, 2661, 2647, 2634, 2621, 2608, 2595, 2582, 2570, 2557, 2545, 2532,
        2520, 2508, 2496, 2484, 2473, 2461, 2449, 2438, 2427, 2416, 2404, 2394, 2383, 2372, 2361, 2351,
        2340, 2330, 2319, 2309, 2299, 2289, 2279, 2269, 2259, 2250, 2240, 2231, 2221, 2212, 2202, 2193,
        2184, 2175, 2166, 2157, 2148, 2139, 2131, 2122, 2114, 2105, 2097, 2088, 2080, 2072, 2064, 2056,
        2048, 2040, 2032, 2024, 2016, 2008, 2001, 1993, 1985, 1978, 1971, 1963, 1956, 1949, 1941, 1934,
        1927, 1920, 1913, 1906, 1899, 1892, 1885, 1879, 1872, 1865, 1859, 1852, 1846, 1839, 1833, 1826,
        1820, 1814, 1807, 1801, 1795, 1789, 1783, 1777, 1771, 1765, 1759, 1753, 1747, 1741, 1736, 1730,
        1724, 1718, 1713, 1707, 1702, 1696, 1691, 1685, 1680, 1675, 1669, 1664, 1659, 1653, 1648, 1643,
        1638, 1633, 1628, 1623, 1618, 1613, 1608, 1603, 1598, 1593, 1588, 1583, 1579, 1574, 1569, 1565,
        1560, 1555, 1551, 1546, 1542, 1537, 1533, 1528, 1524, 1519, 1515, 1510, 1506, 1502, 1497, 1493,
        1489, 1485, 1481, 1476, 1472, 1468, 1464, 1460, 1456, 1452, 1448, 1444, 1440, 1436, 1432, 1428,
        1424, 1420, 1416, 1413, 1409, 1405, 1401, 1398, 1394, 1390, 1387, 1383, 1379, 1376, 1372, 1368,
        1365, 1361, 1358, 1354, 1351, 1347, 1344, 1340, 1337, 1334, 1330, 1327, 1323, 1320, 1317, 1314,
        1310, 1307, 1304, 1300, 1297, 1294, 1291, 1288, 1285, 1281, 1278, 1275, 1272, 1269, 1266, 1263,
        1260, 1257, 1254, 1251, 1248, 1245, 1242, 1239, 1236, 1233, 1230, 1227, 1224, 1222, 1219, 1216,
        1213, 1210, 1208, 1205, 1202, 1199, 1197, 1194, 1191, 1188, 1186, 1183, 1180, 1178, 1175, 1172,
        1170, 1167, 1165, 1162, 1159, 1157, 1154, 1152, 1149, 1147, 1144, 1142, 1139, 1137, 1134, 1132,
        1129, 1127, 1125, 1122, 1120, 1117, 1115, 1113, 1110, 1108, 1106, 1103, 1101, 1099, 1096, 1094,
        1092, 1089, 1087, 1085, 1083, 1081, 1078, 1076, 1074, 1072, 1069, 1067, 1065, 1063, 1061, 1059,
        1057, 1054, 1052, 1050, 1048, 1046, 1044, 1042, 1040, 1038, 1036, 1034, 1032, 1030, 1028, 1026,
        1024, 1022, 1020, 1018, 1016, 1014, 1012, 1010, 1008, 1006, 1004, 1002, 1000, 998, 996, 994,
        992, 991, 989, 987, 985, 983, 981, 979, 978, 976, 974, 972, 970, 969, 967, 965,
        963, 961, 960, 958, 956, 954, 953, 951, 949, 948, 946, 944, 942, 941, 939, 937,
        936, 934, 932, 931, 929, 927, 926, 924, 923, 921, 919, 918, 916, 914, 913, 911,
        910, 908, 907, 905, 903, 902, 900, 899, 897, 896, 894, 893, 891, 890, 888, 887,
        885, 884, 882, 881, 879, 878, 876, 875, 873, 872, 870, 869, 868, 866, 865, 863,
        862, 860, 859, 858, 856, 855, 853, 852, 851, 849, 848, 846, 845, 844, 842, 841,
        840, 838, 837, 836, 834, 833, 832, 830, 829, 828, 826, 825, 824, 823, 821, 820,
        819, 817, 816, 815, 814, 812, 811, 810, 809, 807, 806, 805, 804, 802, 801, 800,
        799, 798, 796, 795, 794, 793, 791, 790, 789, 788, 787, 786, 784, 783, 782, 781,
        780, 779, 777, 776, 775, 774, 773, 772, 771, 769, 768, 767, 766, 765, 764, 763,
        762, 760, 759, 758, 757, 756, 755, 754, 753, 752, 751, 750, 748, 747, 746, 745,
        744, 743, 742, 741, 740, 739, 738, 737, 736, 735, 734, 733, 732, 731, 730, 729,
        728, 727, 726, 725, 724, 723, 722, 721, 720, 719, 718, 717, 716, 715, 714, 713,
        712, 711, 710, 709, 708, 707, 706, 705, 704, 703, 702, 701, 700, 699, 699, 698,
        697, 696, 695, 694, 693, 692, 691, 690, 689, 688, 688, 687, 686, 685, 684, 683,
        682, 681, 680, 680, 679, 678, 677, 676, 675, 674, 673, 673, 672, 671, 670, 669,
        668, 667, 667, 666, 665, 664, 663, 662, 661, 661, 660, 659, 658, 657, 657, 656,
        655, 654, 653, 652, 652, 651, 650, 649, 648, 648, 647, 646, 645, 644, 644, 643,
        642, 641, 640, 640, 639, 638, 637, 637, 636, 635, 634, 633, 633, 632, 631, 630,
        630, 629, 628, 627, 627, 626, 625, 624, 624, 623, 622, 621, 621, 620, 619, 618,
        618, 617, 616, 616, 615, 614, 613, 613, 612, 611, 611, 610, 609, 608, 608, 607,
        606, 606, 605, 604, 604, 603, 602, 601, 601, 600, 599, 599, 598, 597, 597, 596,
        595, 595, 594, 593, 593, 592, 591, 591, 590, 589, 589, 588, 587, 587, 586, 585,
        585, 584, 583, 583, 582, 581, 581, 580, 579, 579, 578, 578, 577, 576, 576, 575,
        574, 574, 573, 572, 572, 571, 571, 570, 569, 569, 568, 568, 567, 566, 566, 565,
        564, 564, 563, 563, 562, 561, 561, 560, 560, 559, 558, 558, 557, 557, 556, 555,
        555, 554, 554, 553, 553, 552, 551, 551, 550, 550, 549, 548, 548, 547, 547, 546,
        546, 545, 544, 544, 543, 543, 542, 542, 541, 541, 540, 539, 539, 538, 538, 537,
        537, 536, 536, 535, 534, 534, 533, 533, 532, 532, 531, 531, 530, 530, 529, 529,
        528, 527, 527, 526, 526, 525, 525, 524, 524, 523, 523, 522, 522, 521, 521, 520,
        520, 519, 519, 518, 518, 517, 517, 516, 516, 515, 515, 514, 514
    ];
}
