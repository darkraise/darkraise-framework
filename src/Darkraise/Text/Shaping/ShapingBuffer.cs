// Origin: https://github.com/harfbuzz/harfbuzz/blob/11.4.5/src/hb-buffer.cc
// Version: HarfBuzz 11.4.5, ported to C#.
// Licence: Old MIT (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Runtime.CompilerServices;
using Darkraise.Imaging;
using Darkraise.IO;
using Darkraise.Text.Unicode;

namespace Darkraise.Text.Shaping;

// hb_buffer_scratch_flags_t.
[Flags]
internal enum ScratchFlags
{
    None = 0,
    HasNonAscii = 0x01,
    HasDefaultIgnorables = 0x02,
    HasSpaceFallback = 0x04,
    HasGposAttachment = 0x08,
    HasCgj = 0x10,
    HasGlyphFlags = 0x20,
    HasBrokenSyllable = 0x40,
    HasVariationSelectorFallback = 0x80,
    Shaper0 = 0x01000000,
    Shaper1 = 0x02000000,
    Shaper2 = 0x04000000,
    Shaper3 = 0x08000000,
}

// hb_buffer_t. The output buffer writes in place over Info while it is no longer than what has been read, and into
// a second array once it grows past it, as HarfBuzz's out_info does with the position array. A buffer that would grow
// past its glyph cap or spend past its operation cap fails the call (shaping plan D11) where HarfBuzz marks itself
// unsuccessful.
internal sealed class ShapingBuffer
{
    public const int ContextLength = 5;

    private const int OperationsPerTokenCheck = 4_096;

    private GlyphInfo[] _spare;
    private bool _separateOut;
    private long _operationsSinceCheck;

    public ShapingBuffer(int capacity, long maxLength, long maxOperations, CancellationToken cancellationToken)
    {
        int size = Math.Max(capacity, 8);
        Info = AllocationHook.Allocate<GlyphInfo>(size);
        Pos = AllocationHook.Allocate<GlyphPosition>(size);
        _spare = AllocationHook.Allocate<GlyphInfo>(size);
        MaxLength = maxLength;
        MaxOperations = maxOperations;
        CancellationToken = cancellationToken;
    }

    public GlyphInfo[] Info;
    public GlyphPosition[] Pos;
    public int Len;
    public int Idx;
    public int OutLen;
    public bool HaveOutput;
    public bool HavePositions;

    public ShapingFlags Flags;
    public ShapingClusterLevel ClusterLevel;
    public ShapingDirection Direction;
    public UnicodeScript Script;
    public string? Language;
    public ScratchFlags ScratchFlags;

    // Text before and after the item, ordered outward: index 0 is the pre-context, 1 the post-context.
    public readonly int[][] Context = [new int[ContextLength], new int[ContextLength]];
    public readonly int[] ContextLen = new int[2];

    public long MaxLength { get; }

    public long MaxOperations { get; private set; }

    public CancellationToken CancellationToken { get; }

    // The call's metric reads (shaping plan D11).
    public required GlyphMetrics Metrics { get; init; }

    public uint RandomState = 1;

    public int Invisible;

    public int NotFound;

    private byte _serial;

    public GlyphInfo[] OutInfo => _separateOut ? _spare : Info;

    public ref GlyphInfo Cur(int offset = 0) => ref Info[Idx + offset];

    public ref GlyphPosition CurPos(int offset = 0) => ref Pos[Idx + offset];

    public ref GlyphInfo Prev() => ref OutInfo[OutLen - 1];

    public byte NextSerial()
    {
        _serial++;
        return _serial;
    }

    // Charges the call's operation budget, and checks the token each OperationsPerTokenCheck operations, so that the
    // walks HarfBuzz leaves uncharged (cluster merges, the syllable sort, would-substitute queries) are bounded too.
    public void ConsumeOperations(long count)
    {
        MaxOperations -= count;
        if (MaxOperations < 0)
        {
            throw new ImageLimitExceededException("Shaping took more operations than ShapingLimits.MaxOperationFactor allows.");
        }

        _operationsSinceCheck += count;
        if (_operationsSinceCheck >= OperationsPerTokenCheck)
        {
            _operationsSinceCheck = 0;
            CancellationToken.ThrowIfCancellationRequested();
        }
    }

    public void Add(int codepoint, int cluster)
    {
        Ensure(Len + 1);
        Info[Len] = new GlyphInfo { Codepoint = codepoint, Cluster = cluster };
        Len++;
    }

    public void ClearOutput()
    {
        HaveOutput = true;
        HavePositions = false;
        Idx = 0;
        OutLen = 0;
        _separateOut = false;
    }

    public void ClearPositions()
    {
        HaveOutput = false;
        HavePositions = true;
        OutLen = 0;
        _separateOut = false;
        Array.Clear(Pos, 0, Len);
    }

    public void Sync()
    {
        NextGlyphs(Len - Idx);
        if (_separateOut)
        {
            (Info, _spare) = (_spare, Info);
            _separateOut = false;
        }

        Len = OutLen;
        HaveOutput = false;
        OutLen = 0;
        Idx = 0;
    }

    public int SyncSoFar()
    {
        bool hadOutput = HaveOutput;
        int outIndex = OutLen;
        int oldIdx = Idx;
        Sync();
        Idx = outIndex;
        if (hadOutput)
        {
            HaveOutput = true;
            OutLen = Idx;
        }

        return Idx - oldIdx;
    }

    public void MoveTo(int i)
    {
        if (!HaveOutput)
        {
            Idx = i;
            return;
        }

        if (OutLen < i)
        {
            int count = i - OutLen;
            MakeRoomFor(count, count);
            Array.Copy(Info, Idx, OutInfo, OutLen, count);
            Idx += count;
            OutLen += count;
        }
        else if (OutLen > i)
        {
            // Rewinding.
            int count = OutLen - i;
            if (Idx < count)
            {
                ShiftForward(count - Idx);
            }

            Idx -= count;
            OutLen -= count;
            Array.Copy(OutInfo, OutLen, Info, Idx, count);
        }
    }

    public void NextGlyph()
    {
        if (HaveOutput)
        {
            if (_separateOut || OutLen != Idx)
            {
                Ensure(OutLen + 1);
                OutInfo[OutLen] = Info[Idx];
            }

            OutLen++;
        }

        Idx++;
    }

    public void NextGlyphs(int n)
    {
        if (HaveOutput)
        {
            if (_separateOut || OutLen != Idx)
            {
                MakeRoomFor(n, n);
                Array.Copy(Info, Idx, OutInfo, OutLen, n);
            }

            OutLen += n;
        }

        Idx += n;
    }

    public void SkipGlyph() => Idx++;

    public void ReplaceGlyphs(int numIn, int numOut, ReadOnlySpan<int> glyphs)
    {
        MakeRoomFor(numIn, numOut);
        MergeClusters(Idx, Idx + numIn);
        GlyphInfo original = Idx < Len ? Cur() : Prev();
        GlyphInfo[] output = OutInfo;
        for (int i = 0; i < numOut; i++)
        {
            output[OutLen + i] = original;
            output[OutLen + i].Codepoint = glyphs[i];
        }

        Idx += numIn;
        OutLen += numOut;
    }

    // replace_glyph: one glyph for one, its info carried over, no cluster merge.
    public void ReplaceGlyph(int glyph)
    {
        if (_separateOut || OutLen != Idx)
        {
            MakeRoomFor(1, 1);
            OutInfo[OutLen] = Info[Idx];
        }

        OutInfo[OutLen].Codepoint = glyph;
        Idx++;
        OutLen++;
    }

    // backtrack_len and lookahead_len: the glyphs before and from the current position.
    public int BacktrackLen => HaveOutput ? OutLen : Idx;

    public int LookaheadLen => Len - Idx;

    public void OutputGlyph(int glyph) => ReplaceGlyphs(0, 1, [glyph]);

    public void OutputInfo(GlyphInfo info)
    {
        MakeRoomFor(0, 1);
        OutInfo[OutLen] = info;
        OutLen++;
    }

    public void CopyGlyph() => OutputInfo(Cur());

    public void ResetMasks(uint mask)
    {
        for (int j = 0; j < Len; j++)
        {
            Info[j].Mask = mask;
        }
    }

    public void AddMasks(uint mask)
    {
        for (int j = 0; j < Len; j++)
        {
            Info[j].Mask |= mask;
        }
    }

    public void SetMasks(uint value, uint mask, int clusterStart, int clusterEnd)
    {
        if (mask == 0)
        {
            return;
        }

        uint notMask = ~mask;
        value &= mask;
        (int first, int end) = (0, Len);
        if (IsMonotone(ClusterLevel) && Len > 0)
        {
            // Without the search a feature for every second character would cost the square of the text's length.
            bool isRising = Info[0].Cluster <= Info[Len - 1].Cluster;
            first = FirstFrom(isRising ? clusterStart : clusterEnd, isRising);
            end = FirstFrom(isRising ? clusterEnd : clusterStart, isRising);
        }

        for (int i = first; i < end; i++)
        {
            if ((uint)clusterStart <= (uint)Info[i].Cluster && (uint)Info[i].Cluster < (uint)clusterEnd)
            {
                Info[i].Mask = (Info[i].Mask & notMask) | value;
            }
        }
    }

    // In rising clusters the first glyph from the cluster on, in falling ones the first before it.
    private int FirstFrom(int cluster, bool isRising)
    {
        int low = 0;
        int high = Len;
        while (low < high)
        {
            int middle = (low + high) >>> 1;
            if (Info[middle].Cluster >= cluster == isRising)
            {
                high = middle;
            }
            else
            {
                low = middle + 1;
            }
        }

        return low;
    }

    public void MergeClusters(int start, int end)
    {
        if (end - start < 2)
        {
            return;
        }

        if (!IsMonotone(ClusterLevel))
        {
            UnsafeToBreak(start, end);
            return;
        }

        int cluster = Info[start].Cluster;
        for (int i = start + 1; i < end; i++)
        {
            cluster = Math.Min(cluster, Info[i].Cluster);
        }

        // Extend end.
        if (cluster != Info[end - 1].Cluster)
        {
            while (end < Len && Info[end - 1].Cluster == Info[end].Cluster)
            {
                end++;
            }
        }

        // Extend start.
        if (cluster != Info[start].Cluster)
        {
            while (Idx < start && Info[start - 1].Cluster == Info[start].Cluster)
            {
                start--;
            }
        }

        // At the start of the buffer, continue in the out-buffer.
        int walked = end - start;
        if (Idx == start && Info[start].Cluster != cluster)
        {
            GlyphInfo[] output = OutInfo;
            for (int i = OutLen; i > 0 && output[i - 1].Cluster == Info[start].Cluster; i--)
            {
                SetCluster(ref output[i - 1], cluster);
                walked++;
            }
        }

        for (int i = start; i < end; i++)
        {
            SetCluster(ref Info[i], cluster);
        }

        ConsumeOperations(walked);
    }

    public void MergeOutClusters(int start, int end)
    {
        if (!IsMonotone(ClusterLevel) || end - start < 2)
        {
            return;
        }

        GlyphInfo[] output = OutInfo;
        int cluster = output[start].Cluster;
        for (int i = start + 1; i < end; i++)
        {
            cluster = Math.Min(cluster, output[i].Cluster);
        }

        // Extend start.
        while (start > 0 && output[start - 1].Cluster == output[start].Cluster)
        {
            start--;
        }

        // Extend end.
        while (end < OutLen && output[end - 1].Cluster == output[end].Cluster)
        {
            end++;
        }

        // At the end of the out-buffer, continue in the buffer.
        int walked = end - start;
        if (end == OutLen)
        {
            for (int i = Idx; i < Len && Info[i].Cluster == output[end - 1].Cluster; i++)
            {
                SetCluster(ref Info[i], cluster);
                walked++;
            }
        }

        for (int i = start; i < end; i++)
        {
            SetCluster(ref output[i], cluster);
        }

        ConsumeOperations(walked);
    }

    // Merges clusters for deleting the current glyph, and skips it.
    public void DeleteGlyph()
    {
        int cluster = Info[Idx].Cluster;
        GlyphInfo[] output = OutInfo;
        if ((Idx + 1 < Len && cluster == Info[Idx + 1].Cluster) || (OutLen > 0 && cluster == output[OutLen - 1].Cluster))
        {
            // The cluster survives.
        }
        else if (OutLen > 0)
        {
            // Merge the cluster backward.
            if (cluster < output[OutLen - 1].Cluster)
            {
                uint mask = Info[Idx].Mask;
                int oldCluster = output[OutLen - 1].Cluster;
                int i = OutLen;
                for (; i > 0 && output[i - 1].Cluster == oldCluster; i--)
                {
                    SetCluster(ref output[i - 1], cluster, mask);
                }

                ConsumeOperations(1 + (OutLen - i));
            }
        }
        else if (Idx + 1 < Len)
        {
            // Merge the cluster forward.
            MergeClusters(Idx, Idx + 2);
        }

        SkipGlyph();
    }

    // Merges clusters and deletes the filtered glyphs in place; there is no out-buffer while positions are kept.
    public void DeleteGlyphsInplace(Func<GlyphInfo, bool> filter)
    {
        int j = 0;
        int count = Len;
        for (int i = 0; i < count; i++)
        {
            if (filter(Info[i]))
            {
                int cluster = Info[i].Cluster;
                if (i + 1 < count && cluster == Info[i + 1].Cluster)
                {
                    continue;
                }

                if (j > 0)
                {
                    if (cluster < Info[j - 1].Cluster)
                    {
                        uint mask = Info[i].Mask;
                        int oldCluster = Info[j - 1].Cluster;
                        int k = j;
                        for (; k > 0 && Info[k - 1].Cluster == oldCluster; k--)
                        {
                            SetCluster(ref Info[k - 1], cluster, mask);
                        }

                        ConsumeOperations(1 + (j - k));
                    }

                    continue;
                }

                if (i + 1 < count)
                {
                    MergeClusters(i, i + 2);
                }

                continue;
            }

            if (j != i)
            {
                Info[j] = Info[i];
                Pos[j] = Pos[i];
            }

            j++;
        }

        Len = j;
    }

    public void ReverseRange(int start, int end)
    {
        Array.Reverse(Info, start, end - start);
        if (HavePositions)
        {
            Array.Reverse(Pos, start, end - start);
        }
    }

    public void Reverse() => ReverseRange(0, Len);

    public void ReverseGroups(Func<GlyphInfo, GlyphInfo, bool> group, bool mergeClusters = false)
    {
        if (Len == 0)
        {
            return;
        }

        int start = 0;
        int i;
        for (i = 1; i < Len; i++)
        {
            if (!group(Info[i - 1], Info[i]))
            {
                if (mergeClusters)
                {
                    MergeClusters(start, i);
                }

                ReverseRange(start, i);
                start = i;
            }
        }

        if (mergeClusters)
        {
            MergeClusters(start, i);
        }

        ReverseRange(start, i);
        Reverse();
    }

    public int GroupEnd(int start, Func<GlyphInfo, GlyphInfo, bool> group)
    {
        while (++start < Len && group(Info[start - 1], Info[start])) { }

        return start;
    }

    public static bool SameCluster(GlyphInfo a, GlyphInfo b) => a.Cluster == b.Cluster;

    public static bool IsGraphemeContinuation(GlyphInfo a, GlyphInfo b) => UnicodeProps.IsContinuation(b);

    // An insertion sort that merges the clusters of what it moves; stable, as HarfBuzz's.
    public void Sort(int start, int end, Comparison<GlyphInfo> compare)
    {
        for (int i = start + 1; i < end; i++)
        {
            int j = i;
            while (j > start && compare(Info[j - 1], Info[i]) > 0)
            {
                j--;
            }

            ConsumeOperations(1 + (2L * (i - j)));
            if (i == j)
            {
                continue;
            }

            MergeClusters(j, i + 1);
            GlyphInfo moved = Info[i];
            Array.Copy(Info, j, Info, j + 1, i - j);
            Info[j] = moved;
        }
    }

    public void UnsafeToBreak(int start = 0, int end = int.MaxValue) =>
        SetGlyphFlags(GlyphFlag.UnsafeToBreak | GlyphFlag.UnsafeToConcat, start, end, interior: true, fromOutBuffer: false);

    public void SafeToInsertTatweel(int start = 0, int end = int.MaxValue)
    {
        if ((Flags & ShapingFlags.ProduceSafeToInsertTatweel) == 0)
        {
            UnsafeToBreak(start, end);
            return;
        }

        SetGlyphFlags(GlyphFlag.SafeToInsertTatweel, start, end, interior: true, fromOutBuffer: false);
    }

    public void UnsafeToConcat(int start = 0, int end = int.MaxValue)
    {
        if ((Flags & ShapingFlags.ProduceUnsafeToConcat) != 0)
        {
            SetGlyphFlags(GlyphFlag.UnsafeToConcat, start, end, interior: false, fromOutBuffer: false);
        }
    }

    public void UnsafeToBreakFromOutbuffer(int start = 0, int end = int.MaxValue) =>
        SetGlyphFlags(GlyphFlag.UnsafeToBreak | GlyphFlag.UnsafeToConcat, start, end, interior: true, fromOutBuffer: true);

    public void UnsafeToConcatFromOutbuffer(int start = 0, int end = int.MaxValue)
    {
        if ((Flags & ShapingFlags.ProduceUnsafeToConcat) != 0)
        {
            SetGlyphFlags(GlyphFlag.UnsafeToConcat, start, end, interior: false, fromOutBuffer: true);
        }
    }

    public void ShiftForward(int count)
    {
        Ensure(Len + count);
        ConsumeOperations(Len - Idx);
        Array.Copy(Info, Idx, Info, Idx + count, Len - Idx);
        if (Idx + count > Len)
        {
            Array.Clear(Info, Len, Idx + count - Len);
        }

        Len += count;
        Idx += count;
    }

    public void Ensure(int size)
    {
        if (size < Info.Length)
        {
            return;
        }

        if (size > MaxLength)
        {
            throw new ImageLimitExceededException("Shaping made more glyphs than ShapingLimits.MaxGlyphFactor allows.");
        }

        long allocated = Info.Length;
        while (size >= allocated)
        {
            allocated += (allocated >> 1) + 32;
        }

        int newSize = (int)Math.Min(allocated, Array.MaxLength);
        AllocationHook.Report((long)newSize * ((2 * Unsafe.SizeOf<GlyphInfo>()) + Unsafe.SizeOf<GlyphPosition>()));
        Array.Resize(ref Info, newSize);
        Array.Resize(ref Pos, newSize);
        Array.Resize(ref _spare, newSize);
    }

    public static void SetCluster(ref GlyphInfo info, int cluster, uint mask = 0)
    {
        if (info.Cluster != cluster)
        {
            info.Mask = (info.Mask & ~GlyphFlag.Defined) | (mask & GlyphFlag.Defined);
        }

        info.Cluster = cluster;
    }

    public static bool IsMonotone(ShapingClusterLevel level) =>
        level is ShapingClusterLevel.MonotoneGraphemes or ShapingClusterLevel.MonotoneCharacters;

    public static bool IsGraphemes(ShapingClusterLevel level) =>
        level is ShapingClusterLevel.MonotoneGraphemes or ShapingClusterLevel.Graphemes;

    private void MakeRoomFor(int numIn, int numOut)
    {
        Ensure(OutLen + numOut);
        if (!_separateOut && OutLen + numOut > Idx + numIn)
        {
            Array.Copy(Info, _spare, OutLen);
            _separateOut = true;
        }
    }

    private void SetGlyphFlags(uint mask, int start, int end, bool interior, bool fromOutBuffer)
    {
        if (end != int.MaxValue && end - start > 255)
        {
            return;
        }

        end = Math.Min(end, Len);
        if (interior && !fromOutBuffer && end - start < 2)
        {
            return;
        }

        ScratchFlags |= ScratchFlags.HasGlyphFlags;
        if (!fromOutBuffer || !HaveOutput)
        {
            if (!interior)
            {
                for (int i = start; i < end; i++)
                {
                    Info[i].Mask |= mask;
                }
            }
            else
            {
                int cluster = FindMinCluster(Info, start, end, int.MaxValue);
                SetInfosGlyphFlags(Info, start, end, cluster, mask);
            }
        }
        else
        {
            GlyphInfo[] output = OutInfo;
            if (!interior)
            {
                for (int i = start; i < OutLen; i++)
                {
                    output[i].Mask |= mask;
                }

                for (int i = Idx; i < end; i++)
                {
                    Info[i].Mask |= mask;
                }
            }
            else
            {
                int cluster = FindMinCluster(Info, Idx, end, int.MaxValue);
                cluster = FindMinCluster(output, start, OutLen, cluster);
                SetInfosGlyphFlags(output, start, OutLen, cluster, mask);
                SetInfosGlyphFlags(Info, Idx, end, cluster, mask);
            }
        }
    }

    private void SetInfosGlyphFlags(GlyphInfo[] infos, int start, int end, int cluster, uint mask)
    {
        if (start == end)
        {
            return;
        }

        int clusterFirst = infos[start].Cluster;
        int clusterLast = infos[end - 1].Cluster;
        if (ClusterLevel == ShapingClusterLevel.Characters || (cluster != clusterFirst && cluster != clusterLast))
        {
            for (int i = start; i < end; i++)
            {
                if (cluster != infos[i].Cluster)
                {
                    ScratchFlags |= ScratchFlags.HasGlyphFlags;
                    infos[i].Mask |= mask;
                }
            }

            return;
        }

        // Monotone clusters.
        if (cluster == clusterFirst)
        {
            for (int i = end; start < i && infos[i - 1].Cluster != clusterFirst; i--)
            {
                ScratchFlags |= ScratchFlags.HasGlyphFlags;
                infos[i - 1].Mask |= mask;
            }
        }
        else
        {
            for (int i = start; i < end && infos[i].Cluster != clusterLast; i++)
            {
                ScratchFlags |= ScratchFlags.HasGlyphFlags;
                infos[i].Mask |= mask;
            }
        }
    }

    private int FindMinCluster(GlyphInfo[] infos, int start, int end, int cluster)
    {
        if (start == end)
        {
            return cluster;
        }

        if (ClusterLevel == ShapingClusterLevel.Characters)
        {
            for (int i = start; i < end; i++)
            {
                cluster = Math.Min(cluster, infos[i].Cluster);
            }

            return cluster;
        }

        return Math.Min(cluster, Math.Min(infos[start].Cluster, infos[end - 1].Cluster));
    }
}
