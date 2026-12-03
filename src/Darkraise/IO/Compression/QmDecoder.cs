// Origin: https://github.com/libjpeg-turbo/libjpeg-turbo/blob/3.1.4.1/src/jdarith.c and src/jaricom.c
// Version: 3.1.4.1, ported to C#.
// Licence: IJG License and Modified (3-clause) BSD License (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

namespace Darkraise.IO.Compression;

// T.81 Annex D's adaptive binary arithmetic decoder (the QM coder) as jdarith.c's arith_decode implements it. Byte
// input skips FF 00 stuffing; at a marker it stops and supplies zero bytes, as libjpeg-turbo does, and past the end of
// the data it supplies zero bytes and sets Overrun. It never throws on exhausted input.
internal ref struct QmDecoder(ReadOnlySpan<byte> data)
{
    // jaricom.c's jpeg_aritab (T.81 Table D.2): Qe in bits 16-31, Next_Index_MPS in bits 8-15, Switch_MPS in bit 7,
    // Next_Index_LPS in bits 0-6. The last entry is T.851's fixed 0.5 estimate.
    private static readonly int[] ProbabilityTable =
    [
        V(0x5a1d, 1, 1, 1),
        V(0x2586, 14, 2, 0),
        V(0x1114, 16, 3, 0),
        V(0x080b, 18, 4, 0),
        V(0x03d8, 20, 5, 0),
        V(0x01da, 23, 6, 0),
        V(0x00e5, 25, 7, 0),
        V(0x006f, 28, 8, 0),
        V(0x0036, 30, 9, 0),
        V(0x001a, 33, 10, 0),
        V(0x000d, 35, 11, 0),
        V(0x0006, 9, 12, 0),
        V(0x0003, 10, 13, 0),
        V(0x0001, 12, 13, 0),
        V(0x5a7f, 15, 15, 1),
        V(0x3f25, 36, 16, 0),
        V(0x2cf2, 38, 17, 0),
        V(0x207c, 39, 18, 0),
        V(0x17b9, 40, 19, 0),
        V(0x1182, 42, 20, 0),
        V(0x0cef, 43, 21, 0),
        V(0x09a1, 45, 22, 0),
        V(0x072f, 46, 23, 0),
        V(0x055c, 48, 24, 0),
        V(0x0406, 49, 25, 0),
        V(0x0303, 51, 26, 0),
        V(0x0240, 52, 27, 0),
        V(0x01b1, 54, 28, 0),
        V(0x0144, 56, 29, 0),
        V(0x00f5, 57, 30, 0),
        V(0x00b7, 59, 31, 0),
        V(0x008a, 60, 32, 0),
        V(0x0068, 62, 33, 0),
        V(0x004e, 63, 34, 0),
        V(0x003b, 32, 35, 0),
        V(0x002c, 33, 9, 0),
        V(0x5ae1, 37, 37, 1),
        V(0x484c, 64, 38, 0),
        V(0x3a0d, 65, 39, 0),
        V(0x2ef1, 67, 40, 0),
        V(0x261f, 68, 41, 0),
        V(0x1f33, 69, 42, 0),
        V(0x19a8, 70, 43, 0),
        V(0x1518, 72, 44, 0),
        V(0x1177, 73, 45, 0),
        V(0x0e74, 74, 46, 0),
        V(0x0bfb, 75, 47, 0),
        V(0x09f8, 77, 48, 0),
        V(0x0861, 78, 49, 0),
        V(0x0706, 79, 50, 0),
        V(0x05cd, 48, 51, 0),
        V(0x04de, 50, 52, 0),
        V(0x040f, 50, 53, 0),
        V(0x0363, 51, 54, 0),
        V(0x02d4, 52, 55, 0),
        V(0x025c, 53, 56, 0),
        V(0x01f8, 54, 57, 0),
        V(0x01a4, 55, 58, 0),
        V(0x0160, 56, 59, 0),
        V(0x0125, 57, 60, 0),
        V(0x00f6, 58, 61, 0),
        V(0x00cb, 59, 62, 0),
        V(0x00ab, 61, 63, 0),
        V(0x008f, 61, 32, 0),
        V(0x5b12, 65, 65, 1),
        V(0x4d04, 80, 66, 0),
        V(0x412c, 81, 67, 0),
        V(0x37d8, 82, 68, 0),
        V(0x2fe8, 83, 69, 0),
        V(0x293c, 84, 70, 0),
        V(0x2379, 86, 71, 0),
        V(0x1edf, 87, 72, 0),
        V(0x1aa9, 87, 73, 0),
        V(0x174e, 72, 74, 0),
        V(0x1424, 72, 75, 0),
        V(0x119c, 74, 76, 0),
        V(0x0f6b, 74, 77, 0),
        V(0x0d51, 75, 78, 0),
        V(0x0bb6, 77, 79, 0),
        V(0x0a40, 77, 48, 0),
        V(0x5832, 80, 81, 1),
        V(0x4d1c, 88, 82, 0),
        V(0x438e, 89, 83, 0),
        V(0x3bdd, 90, 84, 0),
        V(0x34ee, 91, 85, 0),
        V(0x2eae, 92, 86, 0),
        V(0x299a, 93, 87, 0),
        V(0x2516, 86, 71, 0),
        V(0x5570, 88, 89, 1),
        V(0x4ca9, 95, 90, 0),
        V(0x44d9, 96, 91, 0),
        V(0x3e22, 97, 92, 0),
        V(0x3824, 99, 93, 0),
        V(0x32b4, 99, 94, 0),
        V(0x2e17, 93, 86, 0),
        V(0x56a8, 95, 96, 1),
        V(0x4f46, 101, 97, 0),
        V(0x47e5, 102, 98, 0),
        V(0x41cf, 103, 99, 0),
        V(0x3c3d, 104, 100, 0),
        V(0x375e, 99, 93, 0),
        V(0x5231, 105, 102, 0),
        V(0x4c0f, 106, 103, 0),
        V(0x4639, 107, 104, 0),
        V(0x415e, 103, 99, 0),
        V(0x5627, 105, 106, 1),
        V(0x50e7, 108, 107, 0),
        V(0x4b85, 109, 103, 0),
        V(0x5597, 110, 109, 0),
        V(0x504f, 111, 107, 0),
        V(0x5a10, 110, 111, 1),
        V(0x5522, 112, 109, 0),
        V(0x59eb, 112, 111, 1),
        V(0x5a1d, 113, 113, 0),
    ];

    private readonly ReadOnlySpan<byte> _data = data;
    private int _position;
    private long _c;
    private long _a;
    private int _ct = -16;

    public bool Overrun { get; private set; }

    // The offset in the data of the next byte to read; past a marker, the offset after its second byte.
    public readonly int Position => _position;

    public int Marker { get; private set; } = -1;

    // state is the caller's context byte in arith_decode's layout: the MPS in bit 7, the table index in bits 0-6.
    public int Decode(ref byte state)
    {
        // Renormalization and data input, T.81 D.2.6.
        while (_a < 0x8000)
        {
            if (--_ct < 0)
            {
                _c = (_c << 8) | (uint)NextByte();
                if ((_ct += 8) < 0 && ++_ct == 0)
                    _a = 0x8000; // the two initial bytes are in: A becomes 0x10000 below
            }
            _a <<= 1;
        }

        int sv = state;
        int qe = ProbabilityTable[sv & 0x7F];
        int nl = qe & 0xFF;
        qe >>= 8;
        int nm = qe & 0xFF;
        qe >>= 8;

        // Decoding and estimation, T.81 D.2.4 and D.2.5.
        long temp = _a - qe;
        _a = temp;
        temp <<= _ct;
        if (_c >= temp)
        {
            _c -= temp;
            if (_a < qe)
            {
                _a = qe;
                state = (byte)((sv & 0x80) ^ nm);
            }
            else
            {
                _a = qe;
                state = (byte)((sv & 0x80) ^ nl);
                sv ^= 0x80;
            }
        }
        else if (_a < 0x8000)
        {
            if (_a < qe)
            {
                state = (byte)((sv & 0x80) ^ nl);
                sv ^= 0x80;
            }
            else
            {
                state = (byte)((sv & 0x80) ^ nm);
            }
        }
        return sv >> 7;
    }

    private static int V(int qe, int nextLps, int nextMps, int switchMps) =>
        (qe << 16) | (nextMps << 8) | (switchMps << 7) | nextLps;

    private int NextByte()
    {
        if (Marker >= 0)
            return 0;
        if (_position >= _data.Length)
        {
            Overrun = true;
            return 0;
        }
        int value = _data[_position++];
        if (value != 0xFF)
            return value;
        while (_position < _data.Length && _data[_position] == 0xFF)
            _position++;
        if (_position >= _data.Length)
        {
            Overrun = true;
            return 0;
        }
        int next = _data[_position++];
        if (next == 0)
            return 0xFF;
        Marker = next;
        return 0;
    }
}
