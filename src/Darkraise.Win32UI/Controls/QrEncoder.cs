namespace Darkraise.Win32UI.Controls;

using System.Collections.Generic;
using System.Text;

public enum QrEcc
{
    L,
    M,
    Q,
    H,
}

public readonly struct QrMatrix
{
    public int Size { get; }
    public bool[,] Modules { get; } // [y, x]; true = dark

    public QrMatrix(int size, bool[,] modules)
    {
        Size = size;
        Modules = modules;
    }

    public bool this[int x, int y] => Modules[y, x];
}

/// <summary>
/// Minimal QR encoder — byte mode, ECC L/M/Q/H, version auto-selection up to v10, data masking with
/// penalty-score best-mask selection. A bit-exact C# port of the web template's qrEncoder.ts
/// (Project Nayuki-derived). Pure integer arithmetic; AOT-safe.
/// </summary>
public static class QrEncoder
{
    private static int EccFormatBits(QrEcc e) =>
        e switch
        {
            QrEcc.L => 0b01,
            QrEcc.M => 0b00,
            QrEcc.Q => 0b11,
            QrEcc.H => 0b10,
            _ => 0,
        };

    // [eccCwPerBlock, blocks1, data1, blocks2, data2]; index = version - 1; order L, M, Q, H.
    private static readonly int[][][] EccTable =
    [
        // L
        [
            [7, 1, 19, 0, 0],
            [10, 1, 34, 0, 0],
            [15, 1, 55, 0, 0],
            [20, 1, 80, 0, 0],
            [26, 1, 108, 0, 0],
            [18, 2, 68, 0, 0],
            [20, 2, 78, 0, 0],
            [24, 2, 97, 0, 0],
            [30, 2, 116, 0, 0],
            [18, 2, 68, 2, 69],
        ],
        // M
        [
            [10, 1, 16, 0, 0],
            [16, 1, 28, 0, 0],
            [26, 1, 44, 0, 0],
            [18, 2, 32, 0, 0],
            [24, 2, 43, 0, 0],
            [16, 4, 27, 0, 0],
            [18, 4, 31, 0, 0],
            [22, 2, 38, 2, 39],
            [22, 3, 36, 2, 37],
            [26, 4, 43, 1, 44],
        ],
        // Q
        [
            [13, 1, 13, 0, 0],
            [22, 1, 22, 0, 0],
            [18, 2, 17, 0, 0],
            [26, 2, 24, 0, 0],
            [18, 2, 15, 2, 16],
            [24, 4, 19, 0, 0],
            [18, 2, 14, 4, 15],
            [22, 4, 18, 2, 19],
            [20, 4, 16, 4, 17],
            [24, 6, 19, 2, 20],
        ],
        // H
        [
            [17, 1, 9, 0, 0],
            [28, 1, 16, 0, 0],
            [22, 2, 13, 0, 0],
            [16, 4, 9, 0, 0],
            [22, 2, 11, 2, 12],
            [28, 4, 15, 0, 0],
            [26, 4, 13, 1, 14],
            [26, 4, 14, 2, 15],
            [24, 4, 12, 4, 13],
            [28, 6, 15, 2, 16],
        ],
    ];

    private static readonly int[][] AlignmentPositions =
    [
        [],
        [6, 18],
        [6, 22],
        [6, 26],
        [6, 30],
        [6, 34],
        [6, 22, 38],
        [6, 24, 42],
        [6, 26, 46],
        [6, 28, 50],
    ];

    private static readonly byte[] GfExp = new byte[512];
    private static readonly byte[] GfLog = new byte[256];

    static QrEncoder()
    {
        int x = 1;
        for (int i = 0; i < 255; i++)
        {
            GfExp[i] = (byte)x;
            GfLog[x] = (byte)i;
            x <<= 1;
            if ((x & 0x100) != 0)
                x ^= 0x11d;
        }
        for (int i = 255; i < 512; i++)
            GfExp[i] = GfExp[i - 255];
    }

    private static int TotalDataCodewords(int version, QrEcc ecc)
    {
        var row = EccTable[(int)ecc][version - 1];
        return row[1] * row[2] + row[3] * row[4];
    }

    private static int CharCountBits(int version) => version <= 9 ? 8 : 16;

    private static int ChooseVersion(int byteLen, QrEcc ecc)
    {
        for (int v = 1; v <= 10; v++)
        {
            int dataBits = byteLen * 8 + 4 + CharCountBits(v);
            if (dataBits <= TotalDataCodewords(v, ecc) * 8)
                return v;
        }
        throw new System.ArgumentException($"QR data too large ({byteLen} bytes) for encoder (max v10).");
    }

    private static int GfMul(int a, int b)
    {
        if (a == 0 || b == 0)
            return 0;
        return GfExp[(GfLog[a] + GfLog[b]) % 255];
    }

    private static byte[] RsGeneratorPoly(int degree)
    {
        var poly = new byte[] { 1 };
        for (int i = 0; i < degree; i++)
        {
            var next = new byte[poly.Length + 1];
            for (int j = 0; j < poly.Length; j++)
            {
                next[j] = (byte)(next[j] ^ GfMul(poly[j], 1));
                next[j + 1] = (byte)(next[j + 1] ^ GfMul(poly[j], GfExp[i]));
            }
            poly = next;
        }
        return poly;
    }

    private static byte[] RsRemainder(byte[] data, int degree)
    {
        var generator = RsGeneratorPoly(degree);
        var remainder = new byte[degree];
        foreach (var d in data)
        {
            int factor = d ^ remainder[0];
            System.Array.Copy(remainder, 1, remainder, 0, degree - 1);
            remainder[degree - 1] = 0;
            for (int j = 0; j < degree; j++)
                remainder[j] = (byte)(remainder[j] ^ GfMul(generator[j + 1], factor));
        }
        return remainder;
    }

    private static byte[] BuildSegment(byte[] bytes, int version, QrEcc ecc)
    {
        int totalDataCw = TotalDataCodewords(version, ecc);
        int totalDataBits = totalDataCw * 8;
        var bits = new List<int>();
        void Push(int value, int length)
        {
            for (int i = length - 1; i >= 0; i--)
                bits.Add((value >> i) & 1);
        }

        Push(0b0100, 4);
        Push(bytes.Length, CharCountBits(version));
        foreach (var b in bytes)
            Push(b, 8);

        int remaining = totalDataBits - bits.Count;
        Push(0, System.Math.Min(4, remaining));
        while (bits.Count % 8 != 0)
            bits.Add(0);

        var data = new byte[bits.Count / 8];
        for (int i = 0; i < bits.Count; i++)
            data[i >> 3] |= (byte)(bits[i] << (7 - (i & 7)));

        var padded = new byte[totalDataCw];
        System.Array.Copy(data, padded, data.Length);
        for (int i = data.Length; i < totalDataCw; i++)
            padded[i] = (byte)((i - data.Length) % 2 == 0 ? 0xEC : 0x11);
        return padded;
    }

    private static byte[] InterleaveBlocks(byte[] data, int version, QrEcc ecc)
    {
        var row = EccTable[(int)ecc][version - 1];
        int eccCount = row[0];
        var blocksData = new List<byte[]>();
        var blocksEcc = new List<byte[]>();
        int pos = 0;
        void AddBlocks(int count, int len)
        {
            for (int i = 0; i < count; i++)
            {
                var bd = new byte[len];
                System.Array.Copy(data, pos, bd, 0, len);
                pos += len;
                blocksData.Add(bd);
                blocksEcc.Add(RsRemainder(bd, eccCount));
            }
        }
        AddBlocks(row[1], row[2]);
        AddBlocks(row[3], row[4]);

        int maxData = 0;
        foreach (var b in blocksData)
            maxData = System.Math.Max(maxData, b.Length);
        var outList = new List<byte>();
        for (int i = 0; i < maxData; i++)
            foreach (var b in blocksData)
                if (i < b.Length)
                    outList.Add(b[i]);
        for (int i = 0; i < eccCount; i++)
            foreach (var e in blocksEcc)
                outList.Add(e[i]);
        return outList.ToArray();
    }

    private sealed class Matrix
    {
        public readonly int Size;
        public readonly bool[] Modules;
        public readonly bool[] Reserved;

        public Matrix(int version)
        {
            Size = 17 + version * 4;
            Modules = new bool[Size * Size];
            Reserved = new bool[Size * Size];
        }

        public void Set(int x, int y, bool on) => Modules[y * Size + x] = on;

        public bool Get(int x, int y) => Modules[y * Size + x];

        public void Reserve(int x, int y) => Reserved[y * Size + x] = true;

        public bool IsReserved(int x, int y) => Reserved[y * Size + x];
    }

    private static void PlaceFinder(Matrix m, int x, int y)
    {
        for (int dy = -1; dy <= 7; dy++)
        for (int dx = -1; dx <= 7; dx++)
        {
            int xx = x + dx,
                yy = y + dy;
            if (xx < 0 || yy < 0 || xx >= m.Size || yy >= m.Size)
                continue;
            bool inFinder =
                (dx >= 0 && dx <= 6 && (dy == 0 || dy == 6))
                || (dy >= 0 && dy <= 6 && (dx == 0 || dx == 6))
                || (dx >= 2 && dx <= 4 && dy >= 2 && dy <= 4);
            m.Set(xx, yy, inFinder);
            m.Reserve(xx, yy);
        }
    }

    private static void PlaceAlignmentPattern(Matrix m, int x, int y)
    {
        for (int dy = -2; dy <= 2; dy++)
        for (int dx = -2; dx <= 2; dx++)
        {
            int r = System.Math.Max(System.Math.Abs(dx), System.Math.Abs(dy));
            m.Set(x + dx, y + dy, r == 0 || r == 2);
            m.Reserve(x + dx, y + dy);
        }
    }

    private static void PlaceAlignment(Matrix m, int version)
    {
        var positions = AlignmentPositions[version - 1];
        foreach (var x in positions)
        foreach (var y in positions)
        {
            if ((x == 6 && y == 6) || (x == 6 && y == m.Size - 7) || (x == m.Size - 7 && y == 6))
                continue;
            PlaceAlignmentPattern(m, x, y);
        }
    }

    private static void PlaceTimingPatterns(Matrix m)
    {
        for (int i = 8; i < m.Size - 8; i++)
        {
            m.Set(6, i, i % 2 == 0);
            m.Reserve(6, i);
            m.Set(i, 6, i % 2 == 0);
            m.Reserve(i, 6);
        }
    }

    private static void PlaceFormatBits(Matrix m, QrEcc ecc, int mask)
    {
        int data = (EccFormatBits(ecc) << 3) | mask;
        int bch = data << 10;
        for (int i = 14; i >= 10; i--)
            if (((bch >> i) & 1) != 0)
                bch ^= 0b10100110111 << (i - 10);
        int formatBits = (((data << 10) | bch) ^ 0b101010000010010) & 0b111111111111111;

        for (int i = 0; i < 6; i++)
        {
            m.Set(8, i, ((formatBits >> i) & 1) == 1);
            m.Reserve(8, i);
        }
        m.Set(8, 7, ((formatBits >> 6) & 1) == 1);
        m.Reserve(8, 7);
        m.Set(8, 8, ((formatBits >> 7) & 1) == 1);
        m.Reserve(8, 8);
        m.Set(7, 8, ((formatBits >> 8) & 1) == 1);
        m.Reserve(7, 8);
        for (int i = 9; i < 15; i++)
        {
            m.Set(14 - i, 8, ((formatBits >> i) & 1) == 1);
            m.Reserve(14 - i, 8);
        }
        for (int i = 0; i < 8; i++)
        {
            m.Set(m.Size - 1 - i, 8, ((formatBits >> i) & 1) == 1);
            m.Reserve(m.Size - 1 - i, 8);
        }
        for (int i = 8; i < 15; i++)
        {
            m.Set(8, m.Size - 15 + i, ((formatBits >> i) & 1) == 1);
            m.Reserve(8, m.Size - 15 + i);
        }
        m.Set(8, m.Size - 8, true);
        m.Reserve(8, m.Size - 8);
    }

    private static void PlaceData(Matrix m, byte[] data)
    {
        int bitIdx = 0;
        for (int right = m.Size - 1; right >= 1; right -= 2)
        {
            if (right == 6)
                right = 5;
            for (int v = 0; v < m.Size; v++)
            for (int j = 0; j < 2; j++)
            {
                int x = right - j;
                bool upward = ((right + 1) & 2) == 0;
                int y = upward ? m.Size - 1 - v : v;
                if (m.IsReserved(x, y))
                    continue;
                int totalBits = data.Length * 8;
                int bit = 0;
                if (bitIdx < totalBits)
                {
                    int b = data[bitIdx >> 3];
                    bit = (b >> (7 - (bitIdx & 7))) & 1;
                    bitIdx++;
                }
                m.Set(x, y, bit == 1);
            }
        }
    }

    private static bool MaskFn(int mask, int x, int y) =>
        mask switch
        {
            0 => (x + y) % 2 == 0,
            1 => y % 2 == 0,
            2 => x % 3 == 0,
            3 => (x + y) % 3 == 0,
            4 => (y / 2 + x / 3) % 2 == 0,
            5 => (x * y) % 2 + (x * y) % 3 == 0,
            6 => ((x * y) % 2 + (x * y) % 3) % 2 == 0,
            7 => ((x + y) % 2 + (x * y) % 3) % 2 == 0,
            _ => false,
        };

    private static void ApplyMask(Matrix m, int mask)
    {
        for (int y = 0; y < m.Size; y++)
        for (int x = 0; x < m.Size; x++)
        {
            if (m.IsReserved(x, y))
                continue;
            if (MaskFn(mask, x, y))
                m.Modules[y * m.Size + x] = !m.Modules[y * m.Size + x];
        }
    }

    private static int PenaltyScore(Matrix m)
    {
        int score = 0;
        for (int y = 0; y < m.Size; y++)
        {
            int runColor = -1,
                runLen = 0;
            for (int x = 0; x < m.Size; x++)
            {
                int c = m.Get(x, y) ? 1 : 0;
                if (c == runColor)
                {
                    runLen++;
                    if (runLen == 5)
                        score += 3;
                    else if (runLen > 5)
                        score += 1;
                }
                else
                {
                    runColor = c;
                    runLen = 1;
                }
            }
        }
        for (int x = 0; x < m.Size; x++)
        {
            int runColor = -1,
                runLen = 0;
            for (int y = 0; y < m.Size; y++)
            {
                int c = m.Get(x, y) ? 1 : 0;
                if (c == runColor)
                {
                    runLen++;
                    if (runLen == 5)
                        score += 3;
                    else if (runLen > 5)
                        score += 1;
                }
                else
                {
                    runColor = c;
                    runLen = 1;
                }
            }
        }
        for (int y = 0; y < m.Size - 1; y++)
        for (int x = 0; x < m.Size - 1; x++)
        {
            bool c = m.Get(x, y);
            if (c == m.Get(x + 1, y) && c == m.Get(x, y + 1) && c == m.Get(x + 1, y + 1))
                score += 3;
        }
        return score;
    }

    public static QrMatrix Encode(string text, QrEcc ecc = QrEcc.M)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        int version = ChooseVersion(bytes.Length, ecc);
        var padded = BuildSegment(bytes, version, ecc);
        var finalData = InterleaveBlocks(padded, version, ecc);

        Matrix? best = null;
        int bestScore = int.MaxValue;
        for (int mask = 0; mask < 8; mask++)
        {
            var m = new Matrix(version);
            PlaceFinder(m, 0, 0);
            PlaceFinder(m, m.Size - 7, 0);
            PlaceFinder(m, 0, m.Size - 7);
            PlaceAlignment(m, version);
            PlaceTimingPatterns(m);
            for (int i = 0; i < 9; i++)
            {
                m.Reserve(8, i);
                m.Reserve(i, 8);
                if (i < 8)
                    m.Reserve(m.Size - 1 - i, 8);
                if (i < 8)
                    m.Reserve(8, m.Size - 1 - i);
            }
            PlaceData(m, finalData);
            ApplyMask(m, mask);
            PlaceFormatBits(m, ecc, mask);
            int score = PenaltyScore(m);
            if (score < bestScore) // strict < → keep the first (lowest-index) mask on a tie
            {
                bestScore = score;
                best = m;
            }
        }

        var bestMatrix = best!;
        var modules = new bool[bestMatrix.Size, bestMatrix.Size];
        for (int y = 0; y < bestMatrix.Size; y++)
        for (int x = 0; x < bestMatrix.Size; x++)
            modules[y, x] = bestMatrix.Get(x, y);
        return new QrMatrix(bestMatrix.Size, modules);
    }
}
