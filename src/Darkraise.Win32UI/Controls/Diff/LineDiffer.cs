namespace Darkraise.Win32UI.Controls.Diff;

using System;
using System.Collections.Generic;

/// <summary>
/// Line-level diff between a baseline and the current document. Trims the common prefix/suffix (so typical edits
/// are cheap), then runs an LCS over the differing middle to produce <see cref="DiffHunk"/>s. For a pathologically
/// large middle it falls back to a single coarse hunk rather than allocating a huge DP table.
/// </summary>
public static class LineDiffer
{
    private const long MaxCells = 1_000_000;

    public static List<DiffHunk> Compute(IReadOnlyList<string> baseline, IReadOnlyList<string> current)
    {
        ArgumentNullException.ThrowIfNull(baseline);
        ArgumentNullException.ThrowIfNull(current);
        var hunks = new List<DiffHunk>();

        int b0 = 0,
            c0 = 0,
            bN = baseline.Count,
            cN = current.Count;
        while (b0 < bN && c0 < cN && baseline[b0] == current[c0]) // common prefix
        {
            b0++;
            c0++;
        }
        while (bN > b0 && cN > c0 && baseline[bN - 1] == current[cN - 1]) // common suffix
        {
            bN--;
            cN--;
        }

        int bm = bN - b0,
            cm = cN - c0;
        if (bm == 0 && cm == 0)
            return hunks; // identical
        if ((long)bm * cm > MaxCells)
        {
            hunks.Add(new DiffHunk(c0, cm, b0, bm)); // too large to diff precisely → one coarse hunk
            return hunks;
        }

        // dp[i, j] = LCS length of baseline[b0+i ..) and current[c0+j ..) within the middle.
        var dp = new int[bm + 1, cm + 1];
        for (int i = bm - 1; i >= 0; i--)
        for (int j = cm - 1; j >= 0; j--)
            dp[i, j] = baseline[b0 + i] == current[c0 + j] ? dp[i + 1, j + 1] + 1 : Math.Max(dp[i + 1, j], dp[i, j + 1]);

        int ii = 0,
            jj = 0,
            hBaseStart = 0,
            hCurStart = 0,
            hBase = 0,
            hCur = 0;
        bool pending = false;

        void Begin()
        {
            if (pending)
                return;
            pending = true;
            hBaseStart = b0 + ii;
            hCurStart = c0 + jj;
            hBase = 0;
            hCur = 0;
        }

        void Flush()
        {
            if (pending)
                hunks.Add(new DiffHunk(hCurStart, hCur, hBaseStart, hBase));
            pending = false;
        }

        while (ii < bm && jj < cm)
        {
            if (baseline[b0 + ii] == current[c0 + jj])
            {
                Flush();
                ii++;
                jj++;
            }
            else if (dp[ii + 1, jj] >= dp[ii, jj + 1])
            {
                Begin();
                hBase++;
                ii++; // baseline line removed
            }
            else
            {
                Begin();
                hCur++;
                jj++; // current line inserted
            }
        }
        while (ii < bm)
        {
            Begin();
            hBase++;
            ii++;
        }
        while (jj < cm)
        {
            Begin();
            hCur++;
            jj++;
        }
        Flush();
        return hunks;
    }
}
