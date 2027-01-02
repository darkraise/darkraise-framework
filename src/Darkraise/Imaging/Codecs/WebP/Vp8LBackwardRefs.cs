// Origin: https://github.com/webmproject/libwebp/blob/v1.6.0/src/enc/backward_references_enc.c
// Version: libwebp 1.6.0, ported to C#.
// Licence: BSD 3-Clause with the WebM Project's additional IP rights grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Runtime.CompilerServices;

namespace Darkraise.Imaging.Codecs.WebP;

// Also ports src/enc/backward_references_cost_enc.c (the cost-based trace) and the encode side of
// src/utils/color_cache_utils.h (VP8LColorCache).

internal enum PixOrCopyMode : byte
{
    Literal,
    CacheIdx,
    Copy,
    None,
}

internal readonly record struct PixOrCopy(PixOrCopyMode Mode, ushort Len, uint ArgbOrDistance)
{
    public uint Literal(int component) => (ArgbOrDistance >> (component * 8)) & 0xff;

    public uint CacheIdx => ArgbOrDistance;

    public uint Distance => ArgbOrDistance;

    public bool IsLiteral => Mode == PixOrCopyMode.Literal;

    public bool IsCacheIdx => Mode == PixOrCopyMode.CacheIdx;

    public bool IsCopy => Mode == PixOrCopyMode.Copy;

    public static PixOrCopy CreateLiteral(uint argb) => new(PixOrCopyMode.Literal, 1, argb);

    public static PixOrCopy CreateCacheIdx(int idx) => new(PixOrCopyMode.CacheIdx, 1, (uint)idx);

    public static PixOrCopy CreateCopy(uint distance, ushort len) => new(PixOrCopyMode.Copy, len, distance);
}

// Loops whose pixel index moves by more than one check once each time it crosses a multiple of 65,536 (the first
// call always checks), which for a step of one is the (i & 0xFFFF) == 0 cadence.
internal struct Vp8LPixelCadence
{
    private long next;

    public void Check(long index, CancellationToken cancellationToken)
    {
        if (index >= next)
        {
            WebPCheckpoints.Check(WebPCheckpoint.EncodePixels, index, cancellationToken);
            next = (index | 0xFFFF) + 1;
        }
    }
}

internal sealed class Vp8LColorCache
{
    private const uint HashMul = 0x1e35a7bdu;

    public readonly uint[] Colors;
    public readonly int HashShift;
    public readonly int HashBits;

    // VP8LColorCacheInit: zero-filled entries.
    public Vp8LColorCache(int hashBits)
    {
        Colors = new uint[1 << hashBits];
        HashShift = 32 - hashBits;
        HashBits = hashBits;
    }

    public static int HashPix(uint argb, int shift) => (int)((argb * HashMul) >> shift);

    public uint Lookup(uint key) => Colors[key];

    public void Set(uint key, uint argb) => Colors[key] = argb;

    public void Insert(uint argb) => Colors[HashPix(argb, HashShift)] = argb;

    public int GetIndex(uint argb) => HashPix(argb, HashShift);

    // The key if the cache holds argb, -1 otherwise.
    public int Contains(uint argb)
    {
        int key = HashPix(argb, HashShift);
        return Colors[key] == argb ? key : -1;
    }
}

internal sealed class Vp8LHashChain
{
    internal const int HashBits = 18;
    internal const int HashSize = 1 << HashBits;
    internal const int MaxLengthBits = 12;
    internal const int WindowSizeBits = 20;
    internal const int MaxLength = (1 << MaxLengthBits) - 1;

    // 1M window minus the 120 special codes for short distances.
    internal const int WindowSize = (1 << WindowSizeBits) - 120;

    private const uint HashMultiplierHi = 0xc6a4a793u;
    private const uint HashMultiplierLo = 0x5bd1e996u;

    // Per pixel: the best match's offset in the 20 high bits, its length in the 12 low bits.
    internal readonly uint[] OffsetLength;

    public Vp8LHashChain(int size)
    {
        OffsetLength = new uint[size];
        Size = size;
    }

    public int Size { get; }

    public int FindOffset(int basePosition) => (int)(OffsetLength[basePosition] >> MaxLengthBits);

    public int FindLength(int basePosition) => (int)(OffsetLength[basePosition] & ((1u << MaxLengthBits) - 1));

    public void FindCopy(int basePosition, out int offset, out int length)
    {
        offset = FindOffset(basePosition);
        length = FindLength(basePosition);
    }

    private static uint GetPixPairHash64(uint argb0, uint argb1)
    {
        uint key = argb1 * HashMultiplierHi;
        key += argb0 * HashMultiplierLo;
        return key >> (32 - HashBits);
    }

    // In [8, 86].
    private static int GetMaxItersForQuality(int quality) => 8 + (quality * quality) / 128;

    private static int GetWindowSizeForHashChain(int quality, int xsize)
    {
        int maxWindowSize =
            (quality > 75) ? WindowSize
            : (quality > 50) ? (xsize << 8)
            : (quality > 25) ? (xsize << 6)
            : (xsize << 4);
        return (maxWindowSize > WindowSize) ? WindowSize : maxWindowSize;
    }

    internal static int MaxFindCopyLength(int len) => (len < MaxLength) ? len : MaxLength;

    // FindMatchLength: 0 when the arrays already differ at bestLenMatch, else the first index where they differ.
    internal static int FindMatchLength(ReadOnlySpan<uint> argb, int start1, int start2, int bestLenMatch, int maxLimit)
    {
        if (argb[start1 + bestLenMatch] != argb[start2 + bestLenMatch])
        {
            return 0;
        }
        return Vp8LEntropy.VectorMismatch(argb[start1..], argb[start2..], maxLimit);
    }

    // The last position of each hash. Emptying the table takes longer than a small picture does, so it is kept for the next one, which
    // counts its positions from where this one's end: what is below that is empty.
    private sealed class FirstIndexes
    {
        private static FirstIndexes? s_kept;

        private readonly int[] _last = new int[HashSize];
        private int _from = 1;

        internal static FirstIndexes Rent(int size)
        {
            FirstIndexes first = Interlocked.Exchange(ref s_kept, null) ?? new FirstIndexes();
            if (first._from > int.MaxValue - size)
            {
                Array.Clear(first._last);
                first._from = 1;
            }

            return first;
        }

        internal void Return(int size)
        {
            _from += size;
            s_kept = this;
        }

        // Gives the position that came last for a hash, or -1, and puts another in its place.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal int Exchange(uint hash, int position)
        {
            ref int last = ref _last[hash];
            int before = Math.Max(last - _from, -1);
            last = _from + position;
            return before;
        }
    }

    // VP8LHashChainFill: the best match at every pixel.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public void Fill(
        int quality,
        ReadOnlySpan<uint> argb,
        int xsize,
        int ysize,
        bool lowEffort,
        CancellationToken cancellationToken
    )
    {
        int size = xsize * ysize;
        int iterMax = GetMaxItersForQuality(quality);
        uint windowSize = (uint)GetWindowSizeForHashChain(quality, xsize);
        int pos;
        // OffsetLength doubles as the chain linking pixels of the same hash until the second pass overwrites it.
        Span<int> chain = System.Runtime.InteropServices.MemoryMarshal.Cast<uint, int>(OffsetLength.AsSpan());

        if (size <= 2)
        {
            OffsetLength[0] = OffsetLength[size - 1] = 0;
            return;
        }

        FirstIndexes first = FirstIndexes.Rent(size);
        var cadence = new Vp8LPixelCadence();
        bool argbComp = argb[0] == argb[1];
        for (pos = 0; pos < size - 2; )
        {
            cadence.Check(pos, cancellationToken);
            uint hashCode;
            bool argbCompNext = argb[pos + 1] == argb[pos + 2];
            if (argbComp && argbCompNext)
            {
                // A run of one colour hashes the colour with the run length instead of the pixel pair.
                uint tmp0 = argb[pos];
                uint len = 1;
                while (pos + (int)len + 2 < size && argb[(int)(pos + len + 2)] == argb[pos])
                {
                    ++len;
                }
                if (len > MaxLength)
                {
                    // Pixels matching at distance 1 beyond MaxLength get no predecessor; the main loop checks
                    // distance 1 anyway.
                    chain.Slice(pos, (int)(len - MaxLength)).Fill(-1);
                    pos += (int)(len - MaxLength);
                    len = MaxLength;
                }
                while (len != 0)
                {
                    uint tmp1 = len--;
                    hashCode = GetPixPairHash64(tmp0, tmp1);
                    chain[pos] = first.Exchange(hashCode, pos);
                    pos++;
                }
                argbComp = false;
            }
            else
            {
                hashCode = GetPixPairHash64(argb[pos], argb[pos + 1]);
                chain[pos] = first.Exchange(hashCode, pos);
                pos++;
                argbComp = argbCompNext;
            }
        }
        chain[pos] = first.Exchange(GetPixPairHash64(argb[pos], argb[pos + 1]), pos);
        first.Return(size);

        // The right-most pixel matches nothing to its right (length 0), the left-most nothing to its left (offset 0).
        OffsetLength[0] = OffsetLength[size - 1] = 0;
        cadence = new Vp8LPixelCadence();
        for (uint basePosition = (uint)size - 2; basePosition > 0; )
        {
            cadence.Check(size - 2 - basePosition, cancellationToken);
            int maxLen = MaxFindCopyLength((int)((uint)size - 1 - basePosition));
            int argbStart = (int)basePosition;
            int iter = iterMax;
            int bestLength = 0;
            uint bestDistance = 0;
            uint bestArgb;
            int minPos = (basePosition > windowSize) ? (int)(basePosition - windowSize) : 0;
            int lengthMax = (maxLen < 256) ? maxLen : 256;
            uint maxBasePosition;

            pos = chain[(int)basePosition];
            if (!lowEffort)
            {
                int currLength;
                // Heuristics: the row above, then the previous pixel, as initial guesses.
                if (basePosition >= (uint)xsize)
                {
                    currLength = FindMatchLength(argb, argbStart - xsize, argbStart, bestLength, maxLen);
                    if (currLength > bestLength)
                    {
                        bestLength = currLength;
                        bestDistance = (uint)xsize;
                    }
                    --iter;
                }
                currLength = FindMatchLength(argb, argbStart - 1, argbStart, bestLength, maxLen);
                if (currLength > bestLength)
                {
                    bestLength = currLength;
                    bestDistance = 1;
                }
                --iter;
                if (bestLength == MaxLength)
                {
                    pos = minPos - 1;
                }
            }
            bestArgb = argb[argbStart + bestLength];

            for (; pos >= minPos && --iter != 0; pos = chain[pos])
            {
                if (argb[pos + bestLength] != bestArgb)
                {
                    continue;
                }
                int currLength = Vp8LEntropy.VectorMismatch(argb[pos..], argb[argbStart..], maxLen);
                if (bestLength < currLength)
                {
                    bestLength = currLength;
                    bestDistance = basePosition - (uint)pos;
                    bestArgb = argb[argbStart + bestLength];
                    if (bestLength >= lengthMax)
                    {
                        break;
                    }
                }
            }
            // The match also gives the best matches of the left-extended pixels while both intervals keep matching.
            maxBasePosition = basePosition;
            while (true)
            {
                OffsetLength[basePosition] = (bestDistance << MaxLengthBits) | (uint)bestLength;
                --basePosition;
                if (bestDistance == 0 || basePosition == 0)
                {
                    break;
                }
                if (basePosition < bestDistance || argb[(int)(basePosition - bestDistance)] != argb[(int)basePosition])
                {
                    break;
                }
                // At the maximum length a closer interval of the same length may exist, unless the distance is 1.
                if (bestLength == MaxLength && bestDistance != 1 && basePosition + MaxLength < maxBasePosition)
                {
                    break;
                }
                if (bestLength < MaxLength)
                {
                    ++bestLength;
                    maxBasePosition = basePosition;
                }
            }
        }
    }
}

internal sealed class Vp8LBackwardRefs
{
    internal const int MaxColorCacheBits = 10;
    internal const int Lz77Standard = 1;
    internal const int Lz77Rle = 2;
    internal const int Lz77Box = 4;

    private const int MinBlockSize = 256;

    // The minimum length for which a distance and length is cheaper than literals.
    private const int MinLength = 4;
    private const int WindowOffsetsSizeMax = 32;
    private const int MaxLength = Vp8LHashChain.MaxLength;
    private const int ValuesInByte = 256;

    // csharpier-ignore
    private static ReadOnlySpan<byte> PlaneToCodeLut =>
    [
        96, 73, 55, 39, 23, 13, 5, 1, 255, 255, 255, 255, 255, 255, 255, 255,
        101, 78, 58, 42, 26, 16, 8, 2, 0, 3, 9, 17, 27, 43, 59, 79,
        102, 86, 62, 46, 32, 20, 10, 6, 4, 7, 11, 21, 33, 47, 63, 87,
        105, 90, 70, 52, 37, 28, 18, 14, 12, 15, 19, 29, 38, 53, 71, 91,
        110, 99, 82, 66, 48, 35, 30, 24, 22, 25, 31, 36, 49, 67, 83, 100,
        115, 108, 94, 76, 64, 50, 44, 40, 34, 41, 45, 51, 65, 77, 95, 109,
        118, 113, 103, 92, 80, 68, 60, 56, 54, 57, 61, 69, 81, 93, 104, 114,
        119, 116, 111, 106, 97, 88, 84, 74, 72, 75, 85, 89, 98, 107, 112, 117,
    ];

    private PixOrCopy[] items = [];
    private int count;
    private int blockSize;

    // libwebp stores the references in blocks of blockSize; here they are one array grown a block at a time.
    public Vp8LBackwardRefs(int blockSize)
    {
        this.blockSize = (blockSize < MinBlockSize) ? MinBlockSize : blockSize;
    }

    public int Count => count;

    public ReadOnlySpan<PixOrCopy> AsSpan() => items.AsSpan(0, count);

    internal Span<PixOrCopy> AsWritableSpan() => items.AsSpan(0, count);

    // VP8LClearBackwardRefs: empties the list and keeps its storage.
    public void Clear() => count = 0;

    // VP8LBackwardRefsCursorAdd.
    internal void Add(PixOrCopy v)
    {
        if (count == items.Length)
        {
            Array.Resize(ref items, items.Length + blockSize);
        }
        items[count++] = v;
    }

    // BackwardRefsSwap: swaps the contents (a swap with itself does nothing).
    internal static void Swap(Vp8LBackwardRefs refs1, Vp8LBackwardRefs refs2)
    {
        (refs1.items, refs2.items) = (refs2.items, refs1.items);
        (refs1.count, refs2.count) = (refs2.count, refs1.count);
        (refs1.blockSize, refs2.blockSize) = (refs2.blockSize, refs1.blockSize);
    }

    // BackwardRefsClone.
    internal static void Clone(Vp8LBackwardRefs from, Vp8LBackwardRefs to)
    {
        to.Clear();
        if (to.items.Length < from.count)
        {
            int blocks = (from.count + to.blockSize - 1) / to.blockSize;
            to.items = new PixOrCopy[blocks * to.blockSize];
        }
        from.AsSpan().CopyTo(to.items);
        to.count = from.count;
    }

    internal static int DistanceToPlaneCode(int xsize, int dist)
    {
        int yoffset = dist / xsize;
        int xoffset = dist - yoffset * xsize;
        if (xoffset <= 8 && yoffset < 8)
        {
            return PlaneToCodeLut[yoffset * 16 + 8 - xoffset] + 1;
        }
        else if (xoffset > xsize - 8 && yoffset < 7)
        {
            return PlaneToCodeLut[(yoffset + 1) * 16 + 8 + (xsize - xoffset)] + 1;
        }
        return dist + 120;
    }

    private static void AddSingleLiteral(uint pixel, bool useColorCache, Vp8LColorCache? hashers, Vp8LBackwardRefs refs)
    {
        PixOrCopy v;
        if (useColorCache)
        {
            uint key = (uint)hashers!.GetIndex(pixel);
            if (hashers.Lookup(key) == pixel)
            {
                v = PixOrCopy.CreateCacheIdx((int)key);
            }
            else
            {
                v = PixOrCopy.CreateLiteral(pixel);
                hashers.Set(key, pixel);
            }
        }
        else
        {
            v = PixOrCopy.CreateLiteral(pixel);
        }
        refs.Add(v);
    }

    private static void BackwardReferencesRle(
        int xsize,
        int ysize,
        ReadOnlySpan<uint> argb,
        int cacheBits,
        Vp8LBackwardRefs refs,
        CancellationToken cancellationToken
    )
    {
        int pixCount = xsize * ysize;
        bool useColorCache = cacheBits > 0;
        Vp8LColorCache? hashers = useColorCache ? new Vp8LColorCache(cacheBits) : null;
        var cadence = new Vp8LPixelCadence();
        refs.Clear();
        cadence.Check(0, cancellationToken);
        AddSingleLiteral(argb[0], useColorCache, hashers, refs);
        int i = 1;
        while (i < pixCount)
        {
            cadence.Check(i, cancellationToken);
            int maxLen = Vp8LHashChain.MaxFindCopyLength(pixCount - i);
            int rleLen = Vp8LHashChain.FindMatchLength(argb, i, i - 1, 0, maxLen);
            int prevRowLen = (i < xsize) ? 0 : Vp8LHashChain.FindMatchLength(argb, i, i - xsize, 0, maxLen);
            if (rleLen >= prevRowLen && rleLen >= MinLength)
            {
                refs.Add(PixOrCopy.CreateCopy(1, (ushort)rleLen));
                // Copying the same pixel leaves the colour cache unchanged.
                i += rleLen;
            }
            else if (prevRowLen >= MinLength)
            {
                refs.Add(PixOrCopy.CreateCopy((uint)xsize, (ushort)prevRowLen));
                if (useColorCache)
                {
                    for (int k = 0; k < prevRowLen; ++k)
                    {
                        hashers!.Insert(argb[i + k]);
                    }
                }
                i += prevRowLen;
            }
            else
            {
                AddSingleLiteral(argb[i], useColorCache, hashers, refs);
                i++;
            }
        }
    }

    private static void BackwardReferencesLz77(
        int xsize,
        int ysize,
        ReadOnlySpan<uint> argb,
        int cacheBits,
        Vp8LHashChain hashChain,
        Vp8LBackwardRefs refs,
        CancellationToken cancellationToken
    )
    {
        int iLastCheck = -1;
        bool useColorCache = cacheBits > 0;
        int pixCount = xsize * ysize;
        Vp8LColorCache? hashers = useColorCache ? new Vp8LColorCache(cacheBits) : null;
        var cadence = new Vp8LPixelCadence();
        refs.Clear();
        for (int i = 0; i < pixCount; )
        {
            cadence.Check(i, cancellationToken);
            int j;
            hashChain.FindCopy(i, out int offset, out int len);
            if (len >= MinLength)
            {
                int lenIni = len;
                int maxReach = 0;
                int jMax = (i + lenIni >= pixCount) ? pixCount - 1 : i + lenIni;
                // Only start from what was not checked already.
                iLastCheck = (i > iLastCheck) ? i : iLastCheck;
                // Looks for the best [i, j) + [j, best match at j) instead of [i, i + len) + [i + len, ...).
                for (j = iLastCheck + 1; j <= jMax; ++j)
                {
                    int lenJ = hashChain.FindLength(j);
                    int reach = j + (lenJ >= MinLength ? lenJ : 1);
                    if (reach > maxReach)
                    {
                        len = j - i;
                        maxReach = reach;
                        if (maxReach >= pixCount)
                        {
                            break;
                        }
                    }
                }
            }
            else
            {
                len = 1;
            }
            if (len == 1)
            {
                AddSingleLiteral(argb[i], useColorCache, hashers, refs);
            }
            else
            {
                refs.Add(PixOrCopy.CreateCopy((uint)offset, (ushort)len));
                if (useColorCache)
                {
                    for (j = i; j < i + len; ++j)
                    {
                        hashers!.Insert(argb[j]);
                    }
                }
            }
            i += len;
        }
    }

    // LZ77 restricted to the 32 cheapest plane-code distances around each pixel.
    private static void BackwardReferencesLz77Box(
        int xsize,
        int ysize,
        ReadOnlySpan<uint> argb,
        int cacheBits,
        Vp8LHashChain hashChainBest,
        Vp8LHashChain hashChain,
        Vp8LBackwardRefs refs,
        CancellationToken cancellationToken
    )
    {
        int i;
        int pixCount = xsize * ysize;
        Span<int> windowOffsets = stackalloc int[WindowOffsetsSizeMax];
        Span<int> windowOffsetsNew = stackalloc int[WindowOffsetsSizeMax];
        windowOffsets.Clear();
        windowOffsetsNew.Clear();
        int windowOffsetsSize = 0;
        int windowOffsetsNewSize = 0;
        ushort[] countsIni = new ushort[xsize * ysize];
        int bestOffsetPrev = -1,
            bestLengthPrev = -1;

        // countsIni[i]: how many times the pixel at i repeats from i on, capped at MaxLength.
        i = pixCount - 2;
        countsIni[i + 1] = 1;
        var cadence = new Vp8LPixelCadence();
        for (; i >= 0; --i)
        {
            cadence.Check(pixCount - 2 - i, cancellationToken);
            if (argb[i] == argb[i + 1])
            {
                countsIni[i] = (ushort)(countsIni[i + 1] + (countsIni[i + 1] != MaxLength ? 1 : 0));
            }
            else
            {
                countsIni[i] = 1;
            }
        }

        // The window offsets around a pixel, in the spiral order of DistanceToPlaneCode.
        for (int y = 0; y <= 6; ++y)
        {
            for (int x = -6; x <= 6; ++x)
            {
                int offset = y * xsize + x;
                // Offsets after the pixel are ignored.
                if (offset <= 0)
                {
                    continue;
                }
                int planeCode = DistanceToPlaneCode(xsize, offset) - 1;
                if (planeCode >= WindowOffsetsSizeMax)
                {
                    continue;
                }
                windowOffsets[planeCode] = offset;
            }
        }
        // Narrow images do not reach every plane code.
        for (i = 0; i < WindowOffsetsSizeMax; ++i)
        {
            if (windowOffsets[i] == 0)
            {
                continue;
            }
            windowOffsets[windowOffsetsSize++] = windowOffsets[i];
        }
        // The offsets that reach pixels P - 1 cannot reach with any offset.
        for (i = 0; i < windowOffsetsSize; ++i)
        {
            bool isReachable = false;
            for (int j = 0; j < windowOffsetsSize && !isReachable; ++j)
            {
                isReachable |= windowOffsets[i] == windowOffsets[j] + 1;
            }
            if (!isReachable)
            {
                windowOffsetsNew[windowOffsetsNewSize] = windowOffsets[i];
                ++windowOffsetsNewSize;
            }
        }

        hashChain.OffsetLength[0] = 0;
        cadence = new Vp8LPixelCadence();
        for (i = 1; i < pixCount; ++i)
        {
            cadence.Check(i, cancellationToken);
            int ind;
            int bestLength = hashChainBest.FindLength(i);
            int bestOffset = 0;
            bool doCompute = true;

            if (bestLength >= MaxLength)
            {
                // A maximal match already in the window needs no search.
                bestOffset = hashChainBest.FindOffset(i);
                for (ind = 0; ind < windowOffsetsSize; ++ind)
                {
                    if (bestOffset == windowOffsets[ind])
                    {
                        doCompute = false;
                        break;
                    }
                }
            }
            if (doCompute)
            {
                // With the previous pixel's match as the initial guess, only windowOffsetsNew needs inspecting.
                bool usePrev = (bestLengthPrev > 1) && (bestLengthPrev < MaxLength);
                int numInd = usePrev ? windowOffsetsNewSize : windowOffsetsSize;
                bestLength = usePrev ? bestLengthPrev - 1 : 0;
                bestOffset = usePrev ? bestOffsetPrev : 0;
                for (ind = 0; ind < numInd; ++ind)
                {
                    int currLength = 0;
                    int j = i;
                    int jOffset = usePrev ? i - windowOffsetsNew[ind] : i - windowOffsets[ind];
                    if (jOffset < 0 || argb[jOffset] != argb[i])
                    {
                        continue;
                    }
                    // The longest match is the sum of how many times each pixel repeats.
                    do
                    {
                        int countsJOffset = countsIni[jOffset];
                        int countsJ = countsIni[j];
                        if (countsJOffset != countsJ)
                        {
                            currLength += (countsJOffset < countsJ) ? countsJOffset : countsJ;
                            break;
                        }
                        currLength += countsJOffset;
                        jOffset += countsJOffset;
                        j += countsJOffset;
                    } while (currLength <= MaxLength && j < pixCount && argb[jOffset] == argb[j]);
                    if (bestLength < currLength)
                    {
                        bestOffset = usePrev ? windowOffsetsNew[ind] : windowOffsets[ind];
                        if (currLength >= MaxLength)
                        {
                            bestLength = MaxLength;
                            break;
                        }
                        else
                        {
                            bestLength = currLength;
                        }
                    }
                }
            }

            if (bestLength <= MinLength)
            {
                hashChain.OffsetLength[i] = 0;
                bestOffsetPrev = 0;
                bestLengthPrev = 0;
            }
            else
            {
                hashChain.OffsetLength[i] = ((uint)bestOffset << Vp8LHashChain.MaxLengthBits) | (uint)bestLength;
                bestOffsetPrev = bestOffset;
                bestLengthPrev = bestLength;
            }
        }
        hashChain.OffsetLength[0] = 0;

        BackwardReferencesLz77(xsize, ysize, argb, cacheBits, hashChain, refs, cancellationToken);
    }

    private static void BackwardReferences2DLocality(int xsize, Vp8LBackwardRefs refs, CancellationToken cancellationToken)
    {
        Span<PixOrCopy> span = refs.AsWritableSpan();
        for (int i = 0; i < span.Length; ++i)
        {
            if ((i & 0xFFFF) == 0)
            {
                WebPCheckpoints.Check(WebPCheckpoint.EncodePixels, i, cancellationToken);
            }
            if (span[i].IsCopy)
            {
                int dist = (int)span[i].ArgbOrDistance;
                int transformedDist = DistanceToPlaneCode(xsize, dist);
                span[i] = span[i] with { ArgbOrDistance = (uint)transformedDist };
            }
        }
    }

    // The cache bits (0 up to the input bestCacheBits) of lowest entropy; the cache is off at quality 25 and below.
    private static void CalculateBestCacheSize(
        ReadOnlySpan<uint> argb,
        int quality,
        Vp8LBackwardRefs refs,
        ref int bestCacheBits,
        CancellationToken cancellationToken
    )
    {
        int cacheBitsMax = (quality <= 25) ? 0 : bestCacheBits;
        ulong entropyMin = ulong.MaxValue;
        if (cacheBitsMax == 0)
        {
            bestCacheBits = 0;
            return;
        }

        var histos = new Vp8LHistogram[cacheBitsMax + 1];
        var hashers = new Vp8LColorCache[cacheBitsMax + 1];
        for (int i = 0; i <= cacheBitsMax; ++i)
        {
            histos[i] = new Vp8LHistogram(i);
            histos[i].Init(i, initArrays: true);
            if (i == 0)
            {
                continue;
            }
            hashers[i] = new Vp8LColorCache(i);
        }

        // Brute force: the entropy as a function of the cache bits can be anything.
        int a = 0;
        var cadence = new Vp8LPixelCadence();
        foreach (ref readonly PixOrCopy v in refs.AsSpan())
        {
            cadence.Check(a, cancellationToken);
            if (v.IsLiteral)
            {
                uint pix = argb[a++];
                uint pa = (pix >> 24) & 0xff;
                uint r = (pix >> 16) & 0xff;
                uint g = (pix >> 8) & 0xff;
                uint b = (pix >> 0) & 0xff;
                // The keys of the smaller caches derive from the longest one.
                int key = Vp8LColorCache.HashPix(pix, 32 - cacheBitsMax);
                ++histos[0].Blue[b];
                ++histos[0].Literal[g];
                ++histos[0].Red[r];
                ++histos[0].Alpha[pa];
                for (int i = cacheBitsMax; i >= 1; --i, key >>= 1)
                {
                    if (hashers[i].Lookup((uint)key) == pix)
                    {
                        ++histos[i].Literal[Vp8LEntropy.NumLiteralCodes + Vp8LEntropy.NumLengthCodes + key];
                    }
                    else
                    {
                        hashers[i].Set((uint)key, pix);
                        ++histos[i].Blue[b];
                        ++histos[i].Literal[g];
                        ++histos[i].Red[r];
                        ++histos[i].Alpha[pa];
                    }
                }
            }
            else
            {
                // The distance and length histograms do not depend on the cache size, except the length prefix
                // in the literal histogram.
                int len = v.Len;
                uint argbPrev = argb[a] ^ 0xffffffffu;
                Vp8LEntropy.PrefixEncode(len, out int code, out _, out _);
                for (int i = 0; i <= cacheBitsMax; ++i)
                {
                    ++histos[i].Literal[Vp8LEntropy.NumLiteralCodes + code];
                }
                do
                {
                    if (argb[a] != argbPrev)
                    {
                        // Only a colour change needs inserting.
                        int key = Vp8LColorCache.HashPix(argb[a], 32 - cacheBitsMax);
                        for (int i = cacheBitsMax; i >= 1; --i, key >>= 1)
                        {
                            hashers[i].Colors[key] = argb[a];
                        }
                        argbPrev = argb[a];
                    }
                    a++;
                } while (--len != 0);
            }
        }

        for (int i = 0; i <= cacheBitsMax; ++i)
        {
            ulong entropy = Vp8LHistogram.EstimateBits(histos[i]);
            if (i == 0 || entropy < entropyMin)
            {
                entropyMin = entropy;
                bestCacheBits = i;
            }
        }
    }

    // Rewrites, in place, the literals of cache-less references as cache indices where the cache holds them.
    private static void BackwardRefsWithLocalCache(
        ReadOnlySpan<uint> argb,
        int cacheBits,
        Vp8LBackwardRefs refs,
        CancellationToken cancellationToken
    )
    {
        int pixelIndex = 0;
        var hashers = new Vp8LColorCache(cacheBits);
        Span<PixOrCopy> span = refs.AsWritableSpan();
        var cadence = new Vp8LPixelCadence();
        for (int r = 0; r < span.Length; ++r)
        {
            cadence.Check(pixelIndex, cancellationToken);
            PixOrCopy v = span[r];
            if (v.IsLiteral)
            {
                uint argbLiteral = v.ArgbOrDistance;
                int ix = hashers.Contains(argbLiteral);
                if (ix >= 0)
                {
                    span[r] = PixOrCopy.CreateCacheIdx(ix);
                }
                else
                {
                    hashers.Insert(argbLiteral);
                }
                ++pixelIndex;
            }
            else
            {
                for (int k = 0; k < v.Len; ++k)
                {
                    hashers.Insert(argb[pixelIndex++]);
                }
            }
        }
    }

    private static void GetBackwardReferencesLowEffort(
        int width,
        int height,
        ReadOnlySpan<uint> argb,
        out int cacheBits,
        Vp8LHashChain hashChain,
        Vp8LBackwardRefs refsLz77,
        CancellationToken cancellationToken
    )
    {
        cacheBits = 0;
        BackwardReferencesLz77(width, height, argb, 0, hashChain, refsLz77, cancellationToken);
        BackwardReferences2DLocality(width, refsLz77, cancellationToken);
    }

    private static void GetBackwardReferencesFull(
        int width,
        int height,
        ReadOnlySpan<uint> argb,
        int quality,
        int lz77TypesToTry,
        int cacheBitsMax,
        bool doNoCache,
        Vp8LHashChain hashChain,
        Vp8LBackwardRefs[] refs,
        ref int cacheBitsBest,
        CancellationToken cancellationToken
    )
    {
        // Index 0 is for a colour cache, index 1 for no cache (if needed).
        Span<int> lz77TypesBest = [0, 0];
        Span<ulong> bitCostsBest = [ulong.MaxValue, ulong.MaxValue];
        Vp8LHashChain? hashChainBox = null;
        Vp8LBackwardRefs refsTmp = refs[doNoCache ? 2 : 1];
        var histo = new Vp8LHistogram(MaxColorCacheBits);

        for (int lz77Type = 1; lz77TypesToTry != 0; lz77TypesToTry &= ~lz77Type, lz77Type <<= 1)
        {
            ulong bitCost = 0;
            if ((lz77TypesToTry & lz77Type) == 0)
            {
                continue;
            }
            switch (lz77Type)
            {
                case Lz77Rle:
                    BackwardReferencesRle(width, height, argb, 0, refsTmp, cancellationToken);
                    break;
                case Lz77Standard:
                    // LZ77 without a cache: the ideal LZ77 with one differs little in practice.
                    BackwardReferencesLz77(width, height, argb, 0, hashChain, refsTmp, cancellationToken);
                    break;
                case Lz77Box:
                    hashChainBox = new Vp8LHashChain(width * height);
                    BackwardReferencesLz77Box(width, height, argb, 0, hashChain, hashChainBox, refsTmp, cancellationToken);
                    break;
                default:
                    throw new InvalidOperationException("Unknown LZ77 type.");
            }

            // The no-cache case first.
            for (int i = 1; i >= 0; --i)
            {
                int cacheBits = (i == 1) ? 0 : cacheBitsMax;
                if (i == 1 && !doNoCache)
                {
                    continue;
                }
                if (i == 0)
                {
                    CalculateBestCacheSize(argb, quality, refsTmp, ref cacheBits, cancellationToken);
                    if (cacheBits > 0)
                    {
                        BackwardRefsWithLocalCache(argb, cacheBits, refsTmp, cancellationToken);
                    }
                }

                // With no cache chosen, the bit cost of i == 1 still holds.
                if (!(i == 0 && doNoCache && cacheBits == 0))
                {
                    Vp8LHistogram.Create(histo, refsTmp, cacheBits);
                    bitCost = Vp8LHistogram.EstimateBits(histo);
                }

                if (bitCost < bitCostsBest[i])
                {
                    if (i == 1)
                    {
                        // A clone, not a swap: the cache analysis of i == 0 starts from refsTmp.
                        Clone(refsTmp, refs[1]);
                    }
                    else
                    {
                        Swap(refsTmp, refs[0]);
                    }
                    bitCostsBest[i] = bitCost;
                    lz77TypesBest[i] = lz77Type;
                    if (i == 0)
                    {
                        cacheBitsBest = cacheBits;
                    }
                }
            }
        }

        // TraceBackwards improves on plain LZ77, but costs too much below quality 25.
        for (int i = 1; i >= 0; --i)
        {
            if (i == 1 && !doNoCache)
            {
                continue;
            }
            if ((lz77TypesBest[i] == Lz77Standard || lz77TypesBest[i] == Lz77Box) && quality >= 25)
            {
                Vp8LHashChain hashChainTmp = (lz77TypesBest[i] == Lz77Standard) ? hashChain : hashChainBox!;
                int cacheBits = (i == 1) ? 0 : cacheBitsBest;
                BackwardReferencesTraceBackwards(
                    width,
                    height,
                    argb,
                    cacheBits,
                    hashChainTmp,
                    refs[i],
                    refsTmp,
                    cancellationToken
                );
                Vp8LHistogram.Create(histo, refsTmp, cacheBits);
                ulong bitCostTrace = Vp8LHistogram.EstimateBits(histo);
                if (bitCostTrace < bitCostsBest[i])
                {
                    Swap(refsTmp, refs[i]);
                }
            }

            BackwardReferences2DLocality(width, refs[i], cancellationToken);

            if (i == 1 && lz77TypesBest[0] == lz77TypesBest[1] && cacheBitsBest == 0)
            {
                // Same LZ77 and no cache: the no-cache result is the result.
                Clone(refs[1], refs[0]);
                break;
            }
        }
    }

    // VP8LGetBackwardReferences: refs is an array of 4 (refs[0] gets the result, refs[1] the best without cache when
    // doNoCache, the next one is scratch); cacheBitsMax 0 disables the colour cache.
    public static void GetBackwardReferences(
        int width,
        int height,
        ReadOnlySpan<uint> argb,
        int quality,
        bool lowEffort,
        int lz77TypesToTry,
        int cacheBitsMax,
        bool doNoCache,
        Vp8LHashChain hashChain,
        Vp8LBackwardRefs[] refs,
        out int cacheBitsBest,
        CancellationToken cancellationToken
    )
    {
        if (lowEffort)
        {
            GetBackwardReferencesLowEffort(width, height, argb, out cacheBitsBest, hashChain, refs[0], cancellationToken);
        }
        else
        {
            cacheBitsBest = 0;
            GetBackwardReferencesFull(
                width,
                height,
                argb,
                quality,
                lz77TypesToTry,
                cacheBitsMax,
                doNoCache,
                hashChain,
                refs,
                ref cacheBitsBest,
                cancellationToken
            );
        }
    }

    // ---- backward_references_cost_enc.c ----

    private sealed class CostModel(int cacheBits)
    {
        public readonly uint[] Alpha = new uint[ValuesInByte];
        public readonly uint[] Red = new uint[ValuesInByte];
        public readonly uint[] Blue = new uint[ValuesInByte];
        public readonly uint[] Distance = new uint[Vp8LEntropy.NumDistanceCodes];
        public readonly uint[] Literal = new uint[Vp8LHistogram.NumCodes(cacheBits)];
    }

    private static void ConvertPopulationCountTableToBitEstimates(
        int numSymbols,
        ReadOnlySpan<uint> populationCounts,
        Span<uint> output
    )
    {
        uint sum = 0;
        int nonzeros = 0;
        for (int i = 0; i < numSymbols; ++i)
        {
            sum += populationCounts[i];
            if (populationCounts[i] > 0)
            {
                ++nonzeros;
            }
        }
        if (nonzeros <= 1)
        {
            output[..numSymbols].Clear();
        }
        else
        {
            uint logsum = Vp8LEntropy.FastLog2(sum);
            for (int i = 0; i < numSymbols; ++i)
            {
                output[i] = logsum - Vp8LEntropy.FastLog2(populationCounts[i]);
            }
        }
    }

    private static Func<int, int, int> PlaneCodeModifier { get; } = DistanceToPlaneCode;

    private static void CostModelBuild(CostModel m, int xsize, int cacheBits, Vp8LBackwardRefs refs)
    {
        var histo = new Vp8LHistogram(cacheBits);
        // As VP8LHistogramCreate, with distances converted to plane codes.
        histo.Init(cacheBits, initArrays: true);
        Vp8LHistogram.StoreRefs(refs, PlaneCodeModifier, xsize, histo);

        ConvertPopulationCountTableToBitEstimates(Vp8LHistogram.NumCodes(histo.PaletteCodeBits), histo.Literal, m.Literal);
        ConvertPopulationCountTableToBitEstimates(ValuesInByte, histo.Red, m.Red);
        ConvertPopulationCountTableToBitEstimates(ValuesInByte, histo.Blue, m.Blue);
        ConvertPopulationCountTableToBitEstimates(ValuesInByte, histo.Alpha, m.Alpha);
        ConvertPopulationCountTableToBitEstimates(Vp8LEntropy.NumDistanceCodes, histo.Distance, m.Distance);
    }

    private static long GetLiteralCost(CostModel m, uint v) =>
        (long)m.Alpha[v >> 24] + m.Red[(v >> 16) & 0xff] + m.Literal[(v >> 8) & 0xff] + m.Blue[v & 0xff];

    private static long GetCacheCost(CostModel m, uint idx) => m.Literal[ValuesInByte + Vp8LEntropy.NumLengthCodes + (int)idx];

    private static long GetLengthCost(CostModel m, uint length)
    {
        Vp8LEntropy.PrefixEncodeBits((int)length, out int code, out int extraBits);
        return (long)m.Literal[ValuesInByte + code] + ((long)extraBits << Vp8LEntropy.Log2PrecisionBits);
    }

    private static long GetDistanceCost(CostModel m, uint distance)
    {
        Vp8LEntropy.PrefixEncodeBits((int)distance, out int code, out int extraBits);
        return (long)m.Distance[code] + ((long)extraBits << Vp8LEntropy.Log2PrecisionBits);
    }

    private static void AddSingleLiteralWithCostModel(
        ReadOnlySpan<uint> argb,
        Vp8LColorCache? hashers,
        CostModel costModel,
        int idx,
        bool useColorCache,
        long prevCost,
        long[] cost,
        ushort[] distArray
    )
    {
        long costVal = prevCost;
        uint color = argb[idx];
        int ix = useColorCache ? hashers!.Contains(color) : -1;
        if (ix >= 0)
        {
            costVal += Vp8LEntropy.DivRound(GetCacheCost(costModel, (uint)ix) * 68, 100);
        }
        else
        {
            if (useColorCache)
            {
                hashers!.Insert(color);
            }
            costVal += Vp8LEntropy.DivRound(GetLiteralCost(costModel, color) * 82, 100);
        }
        if (cost[idx] > costVal)
        {
            cost[idx] = costVal;
            distArray[idx] = 1;
        }
    }

    // Each pixel 'index' gives the MaxLength following pixels a cost of its distance cost plus GetLengthCost(k);
    // instead of MaxLength comparisons per pixel, the minima are kept as a list of non-overlapping intervals of constant
    // cost, ordered by Start, each valid on [Start, End).
    private sealed class CostInterval
    {
        public long Cost;
        public int Start;
        public int End;
        public int Index;
        public CostInterval? Previous;
        public CostInterval? Next;

        // One of the manager's ten preallocated intervals (CostIntervalIsInFreeList).
        public bool IsPreallocated;
    }

    // The cached GetLengthCost(k), as intervals of constant cost.
    private struct CostCacheInterval
    {
        public long Cost;
        public int Start;
        public int End;
    }

    private sealed class CostManager
    {
        // Empirical cap on stored intervals, to bound memory.
        public const int CostCacheIntervalSizeMax = 500;
        public const int MaxFreeList = 10;

        public CostInterval? Head;
        public int Count;
        public CostCacheInterval[] CacheIntervals = [];
        public readonly long[] CostCache = new long[MaxLength];
        public long[] Costs = [];
        public ushort[] DistArray = [];
        public readonly CostInterval[] Intervals = new CostInterval[MaxFreeList];
        public CostInterval? FreeIntervals;
        public CostInterval? RecycledIntervals;

        public CostManager()
        {
            for (int i = 0; i < MaxFreeList; ++i)
            {
                Intervals[i] = new CostInterval { IsPreallocated = true };
            }
        }

        public void AddToFreeList(CostInterval interval)
        {
            interval.Next = FreeIntervals;
            FreeIntervals = interval;
        }

        public void InitFreeList()
        {
            FreeIntervals = null;
            for (int i = 0; i < MaxFreeList; ++i)
            {
                AddToFreeList(Intervals[i]);
            }
        }
    }

    private static void CostManagerInit(CostManager manager, ushort[] distArray, int pixCount, CostModel costModel)
    {
        int costCacheSize = (pixCount > MaxLength) ? MaxLength : pixCount;
        manager.Head = null;
        manager.RecycledIntervals = null;
        manager.Count = 0;
        manager.DistArray = distArray;
        manager.InitFreeList();

        // Two passes, as libwebp (a GCC i686 bug workaround there).
        for (int i = 0; i < costCacheSize; ++i)
        {
            manager.CostCache[i] = GetLengthCost(costModel, (uint)i);
        }
        int cacheIntervalsSize = 1;
        for (int i = 1; i < costCacheSize; ++i)
        {
            if (manager.CostCache[i] != manager.CostCache[i - 1])
            {
                ++cacheIntervalsSize;
            }
        }

        manager.CacheIntervals = new CostCacheInterval[cacheIntervalsSize];
        int cur = 0;
        manager.CacheIntervals[cur].Start = 0;
        manager.CacheIntervals[cur].End = 1;
        manager.CacheIntervals[cur].Cost = manager.CostCache[0];
        for (int i = 1; i < costCacheSize; ++i)
        {
            long costVal = manager.CostCache[i];
            if (costVal != manager.CacheIntervals[cur].Cost)
            {
                ++cur;
                manager.CacheIntervals[cur].Start = i;
                manager.CacheIntervals[cur].Cost = costVal;
            }
            manager.CacheIntervals[cur].End = i + 1;
        }

        manager.Costs = new long[pixCount];
        // Every pixel starts at INT64_MAX: the minimum is kept.
        Array.Fill(manager.Costs, Vp8LEntropy.Int64Max);
    }

    private static void UpdateCost(CostManager manager, int i, int position, long cost)
    {
        int k = i - position;
        if (manager.Costs[i] > cost)
        {
            manager.Costs[i] = cost;
            manager.DistArray[i] = (ushort)(k + 1);
        }
    }

    private static void UpdateCostPerInterval(CostManager manager, int start, int end, int position, long cost)
    {
        for (int i = start; i < end; ++i)
        {
            UpdateCost(manager, i, position, cost);
        }
    }

    private static void ConnectIntervals(CostManager manager, CostInterval? prev, CostInterval? next)
    {
        if (prev != null)
        {
            prev.Next = next;
        }
        else
        {
            manager.Head = next;
        }
        if (next != null)
        {
            next.Previous = prev;
        }
    }

    private static void PopInterval(CostManager manager, CostInterval? interval)
    {
        if (interval == null)
        {
            return;
        }
        ConnectIntervals(manager, interval.Previous, interval.Next);
        if (interval.IsPreallocated)
        {
            manager.AddToFreeList(interval);
        }
        else
        {
            interval.Next = manager.RecycledIntervals;
            manager.RecycledIntervals = interval;
        }
        --manager.Count;
    }

    // Updates the cost at i from every stored interval covering it; with doCleanIntervals, pops those ending before i.
    private static void UpdateCostAtIndex(CostManager manager, int i, bool doCleanIntervals)
    {
        CostInterval? current = manager.Head;
        while (current != null && current.Start <= i)
        {
            CostInterval? next = current.Next;
            if (current.End <= i)
            {
                if (doCleanIntervals)
                {
                    PopInterval(manager, current);
                }
            }
            else
            {
                UpdateCost(manager, i, current.Index, current.Cost);
            }
            current = next;
        }
    }

    // Links an orphan interval in by Start, starting the search from 'previous' (its neighbour before, or null).
    private static void PositionOrphanInterval(CostManager manager, CostInterval current, CostInterval? previous)
    {
        previous ??= manager.Head;
        while (previous != null && current.Start < previous.Start)
        {
            previous = previous.Previous;
        }
        while (previous != null && previous.Next != null && previous.Next.Start < current.Start)
        {
            previous = previous.Next;
        }

        if (previous != null)
        {
            ConnectIntervals(manager, current, previous.Next);
        }
        else
        {
            ConnectIntervals(manager, current, manager.Head);
        }
        ConnectIntervals(manager, previous, current);
    }

    private static void InsertInterval(CostManager manager, CostInterval? intervalIn, long cost, int position, int start, int end)
    {
        CostInterval intervalNew;
        if (start >= end)
        {
            return;
        }
        if (manager.Count >= CostManager.CostCacheIntervalSizeMax)
        {
            // Too many intervals: apply this one right away.
            UpdateCostPerInterval(manager, start, end, position, cost);
            return;
        }
        if (manager.FreeIntervals != null)
        {
            intervalNew = manager.FreeIntervals;
            manager.FreeIntervals = intervalNew.Next;
        }
        else if (manager.RecycledIntervals != null)
        {
            intervalNew = manager.RecycledIntervals;
            manager.RecycledIntervals = intervalNew.Next;
        }
        else
        {
            intervalNew = new CostInterval();
        }

        intervalNew.Cost = cost;
        intervalNew.Index = position;
        intervalNew.Start = start;
        intervalNew.End = end;
        PositionOrphanInterval(manager, intervalNew, intervalIn);

        ++manager.Count;
    }

    // Adds the interval starting at 'position' with length 'len' and the given distance cost, splitting or removing
    // the stored intervals it beats.
    private static void PushInterval(CostManager manager, long distanceCost, int position, int len)
    {
        CostInterval? interval = manager.Head;
        CostInterval? intervalNext;
        CostCacheInterval[] costCacheIntervals = manager.CacheIntervals;
        // Empirical: short intervals are applied right away.
        const int SkipDistance = 10;

        if (len < SkipDistance)
        {
            for (int j = position; j < position + len; ++j)
            {
                int k = j - position;
                long costTmp = distanceCost + manager.CostCache[k];
                if (manager.Costs[j] > costTmp)
                {
                    manager.Costs[j] = costTmp;
                    manager.DistArray[j] = (ushort)(k + 1);
                }
            }
            return;
        }

        for (int i = 0; i < costCacheIntervals.Length && costCacheIntervals[i].Start < len; ++i)
        {
            // The intersection of the i-th cached interval with the new one.
            int start = position + costCacheIntervals[i].Start;
            int end = position + (costCacheIntervals[i].End > len ? len : costCacheIntervals[i].End);
            long cost = distanceCost + costCacheIntervals[i].Cost;

            for (; interval != null && interval.Start < end; interval = intervalNext)
            {
                intervalNext = interval.Next;

                if (start >= interval.End)
                {
                    continue;
                }

                if (cost >= interval.Cost)
                {
                    // Worse than the stored interval: keep what comes before it.
                    int startNew = interval.End;
                    InsertInterval(manager, interval, cost, position, start, interval.Start);
                    start = startNew;
                    if (start >= end)
                    {
                        break;
                    }
                    continue;
                }

                if (start <= interval.Start)
                {
                    if (interval.End <= end)
                    {
                        // The stored interval is fully covered.
                        PopInterval(manager, interval);
                    }
                    else
                    {
                        interval.Start = end;
                        break;
                    }
                }
                else
                {
                    if (end < interval.End)
                    {
                        // The stored interval contains the new one: split it.
                        int endOriginal = interval.End;
                        interval.End = start;
                        InsertInterval(manager, interval, interval.Cost, interval.Index, end, endOriginal);
                        interval = interval.Next;
                        break;
                    }
                    else
                    {
                        interval.End = start;
                    }
                }
            }
            InsertInterval(manager, interval, cost, position, start, end);
        }
    }

    private static void BackwardReferencesHashChainDistanceOnly(
        int xsize,
        int ysize,
        ReadOnlySpan<uint> argb,
        int cacheBits,
        Vp8LHashChain hashChain,
        Vp8LBackwardRefs refs,
        ushort[] distArray,
        CancellationToken cancellationToken
    )
    {
        int pixCount = xsize * ysize;
        bool useColorCache = cacheBits > 0;
        var costModel = new CostModel(cacheBits);
        Vp8LColorCache? hashers = useColorCache ? new Vp8LColorCache(cacheBits) : null;
        var costManager = new CostManager();
        int offsetPrev = -1,
            lenPrev = -1;
        long offsetCost = -1;
        int firstOffsetIsConstant = -1;
        int reach = 0;

        CostModelBuild(costModel, xsize, cacheBits, refs);
        CostManagerInit(costManager, distArray, pixCount, costModel);

        // One pixel at a time, keeping the best points to every not yet processed location.
        distArray[0] = 0;
        var cadence = new Vp8LPixelCadence();
        cadence.Check(0, cancellationToken);
        AddSingleLiteralWithCostModel(argb, hashers, costModel, 0, useColorCache, 0, costManager.Costs, distArray);

        for (int i = 1; i < pixCount; ++i)
        {
            cadence.Check(i, cancellationToken);
            long prevCost = costManager.Costs[i - 1];
            hashChain.FindCopy(i, out int offset, out int len);

            AddSingleLiteralWithCostModel(argb, hashers, costModel, i, useColorCache, prevCost, costManager.Costs, distArray);

            if (len >= 2)
            {
                if (offset != offsetPrev)
                {
                    int code = DistanceToPlaneCode(xsize, offset);
                    offsetCost = GetDistanceCost(costModel, (uint)code);
                    firstOffsetIsConstant = 1;
                    PushInterval(costManager, prevCost + offsetCost, i, len);
                }
                else
                {
                    // The same offset as the previous pixel (a constant colour region, say): its contributions are
                    // mostly those already pushed.
                    if (firstOffsetIsConstant != 0)
                    {
                        reach = i - 1 + lenPrev - 1;
                        firstOffsetIsConstant = 0;
                    }

                    if (i + len - 1 > reach)
                    {
                        // Going further with the same offset needs len_prev == len == MaxLength. The pixel at 'reach'
                        // is considered already to add the intervals that beat it.
                        int offsetJ,
                            lenJ = 0;
                        int j;
                        for (j = i; j <= reach; ++j)
                        {
                            hashChain.FindCopy(j + 1, out offsetJ, out lenJ);
                            if (offsetJ != offset)
                            {
                                hashChain.FindCopy(j, out offsetJ, out lenJ);
                                break;
                            }
                        }
                        UpdateCostAtIndex(costManager, j - 1, false);
                        UpdateCostAtIndex(costManager, j, false);

                        PushInterval(costManager, costManager.Costs[j - 1] + offsetCost, j, lenJ);
                        reach = j + lenJ - 1;
                    }
                }
            }

            UpdateCostAtIndex(costManager, i, true);
            offsetPrev = offset;
            lenPrev = len;
        }
    }

    // Packs the chosen path at the end of distArray and returns where it starts.
    // Example: distArray = [1x2xx3x2] => packed [1x2x1232], chosen path [1232].
    private static int TraceBackwards(ushort[] distArray, int distArraySize, CancellationToken cancellationToken)
    {
        int path = distArraySize;
        int cur = distArraySize - 1;
        var cadence = new Vp8LPixelCadence();
        while (cur >= 0)
        {
            cadence.Check(distArraySize - 1 - cur, cancellationToken);
            int k = distArray[cur];
            --path;
            distArray[path] = (ushort)k;
            cur -= k;
        }
        return path;
    }

    private static void BackwardReferencesHashChainFollowChosenPath(
        ReadOnlySpan<uint> argb,
        int cacheBits,
        ReadOnlySpan<ushort> chosenPath,
        Vp8LHashChain hashChain,
        Vp8LBackwardRefs refs,
        CancellationToken cancellationToken
    )
    {
        bool useColorCache = cacheBits > 0;
        int i = 0;
        Vp8LColorCache? hashers = useColorCache ? new Vp8LColorCache(cacheBits) : null;
        var cadence = new Vp8LPixelCadence();

        refs.Clear();
        for (int ix = 0; ix < chosenPath.Length; ++ix)
        {
            cadence.Check(i, cancellationToken);
            int len = chosenPath[ix];
            if (len != 1)
            {
                int offset = hashChain.FindOffset(i);
                refs.Add(PixOrCopy.CreateCopy((uint)offset, (ushort)len));
                if (useColorCache)
                {
                    for (int k = 0; k < len; ++k)
                    {
                        hashers!.Insert(argb[i + k]);
                    }
                }
                i += len;
            }
            else
            {
                PixOrCopy v;
                int idx = useColorCache ? hashers!.Contains(argb[i]) : -1;
                if (idx >= 0)
                {
                    v = PixOrCopy.CreateCacheIdx(idx);
                }
                else
                {
                    if (useColorCache)
                    {
                        hashers!.Insert(argb[i]);
                    }
                    v = PixOrCopy.CreateLiteral(argb[i]);
                }
                refs.Add(v);
                ++i;
            }
        }
    }

    // VP8LBackwardReferencesTraceBackwards: re-derives refsDst from the cheapest path under refsSrc's cost model.
    internal static void BackwardReferencesTraceBackwards(
        int xsize,
        int ysize,
        ReadOnlySpan<uint> argb,
        int cacheBits,
        Vp8LHashChain hashChain,
        Vp8LBackwardRefs refsSrc,
        Vp8LBackwardRefs refsDst,
        CancellationToken cancellationToken
    )
    {
        int distArraySize = xsize * ysize;
        ushort[] distArray = new ushort[distArraySize];

        BackwardReferencesHashChainDistanceOnly(xsize, ysize, argb, cacheBits, hashChain, refsSrc, distArray, cancellationToken);
        int chosenPath = TraceBackwards(distArray, distArraySize, cancellationToken);
        BackwardReferencesHashChainFollowChosenPath(
            argb,
            cacheBits,
            distArray.AsSpan(chosenPath, distArraySize - chosenPath),
            hashChain,
            refsDst,
            cancellationToken
        );
    }
}
