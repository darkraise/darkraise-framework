// Origin: https://aomedia.googlesource.com/aom/+/refs/tags/v3.14.1 av1/encoder/level.c, av1/common/av1_common_int.h, av1/common/enums.h
// Version: libaom 3.14.1, ported to C#.
// Licence: BSD 2-Clause with the Alliance for Open Media Patent License 1.0 (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Codecs.Avif.Av1.Bitstream;

// seq_level_idx from av1_level_defs: the smallest defined level whose picture size, dimensions and rates the stream
// meets. Levels 7.x and 8.x are left out as libaom leaves them out without CONFIG_CWG_C013, so a picture above level
// 6.3 gets SEQ_LEVEL_MAX.
internal static class Av1Levels
{
    internal const int Max = 31;

    // The first level index whose sequence header carries seq_tier.
    internal const int FirstTiered = 8;

    private static readonly LevelSpec[] s_levels =
    [
        new(0, 147456, 2048, 1152, 4423680L, 5529600L, 150, 1.5),
        new(1, 278784, 2816, 1584, 8363520L, 10454400L, 150, 3),
        new(4, 665856, 4352, 2448, 19975680L, 24969600L, 150, 6),
        new(5, 1065024, 5504, 3096, 31950720L, 39938400L, 150, 10),
        new(8, 2359296, 6144, 3456, 70778880L, 77856768L, 300, 12),
        new(9, 2359296, 6144, 3456, 141557760L, 155713536L, 300, 20),
        new(12, 8912896, 8192, 4352, 267386880L, 273715200L, 300, 30),
        new(13, 8912896, 8192, 4352, 534773760L, 547430400L, 300, 40),
        new(14, 8912896, 8192, 4352, 1069547520L, 1094860800L, 300, 60),
        new(15, 8912896, 8192, 4352, 1069547520L, 1176502272L, 300, 60),
        new(16, 35651584, 16384, 8704, 1069547520L, 1176502272L, 300, 60),
        new(17, 35651584, 16384, 8704, 2139095040L, 2189721600L, 300, 100),
        new(18, 35651584, 16384, 8704, 4278190080L, 4379443200L, 300, 160),
        new(19, 35651584, 16384, 8704, 4278190080L, 4706009088L, 300, 160),
    ];

    // A single frame has no rate; a sequence of shown key frames decodes and displays frameRate frames a second, each
    // with one frame header.
    // bitRate, where it is known, is held to the Main tier's MainMbps.
    internal static int Select(SizeI size, int frames, double frameRate, double bitRate = 0)
    {
        if (size.Width < 1 || size.Height < 1)
            throw new ArgumentOutOfRangeException(nameof(size));
        ArgumentOutOfRangeException.ThrowIfLessThan(frames, 1);
        if (frames > 1 && !(double.IsFinite(frameRate) && frameRate > 0))
            throw new ArgumentOutOfRangeException(nameof(frameRate));

        long pictureSize = (long)size.Width * size.Height;
        double sampleRate = pictureSize * frameRate;
        foreach (LevelSpec level in s_levels)
        {
            if (pictureSize > level.MaxPictureSize || size.Width > level.MaxHSize || size.Height > level.MaxVSize)
                continue;
            if (bitRate > level.MaxMegabits * 1_000_000)
                continue;
            if (
                frames > 1
                && (sampleRate > level.MaxDisplayRate || sampleRate > level.MaxDecodeRate || frameRate > level.MaxHeaderRate)
            )
                continue;
            return level.Index;
        }

        return Max;
    }

    private readonly record struct LevelSpec(
        int Index,
        int MaxPictureSize,
        int MaxHSize,
        int MaxVSize,
        long MaxDisplayRate,
        long MaxDecodeRate,
        int MaxHeaderRate,
        double MaxMegabits
    );
}

// seq_profile (spec section 6.2): Main for 8 and 10-bit 4:0:0 and 4:2:0, High for 8 and 10-bit 4:4:4, Professional for
// 12 bits and for 4:2:2.
internal static class Av1Profiles
{
    internal static int For(int bitDepth, Av1ChromaLayout layout)
    {
        if (bitDepth is not (8 or 10 or 12))
            throw new ArgumentOutOfRangeException(nameof(bitDepth));
        return bitDepth == 12 || layout == Av1ChromaLayout.Y422 ? 2
            : layout == Av1ChromaLayout.Y444 ? 1
            : layout is Av1ChromaLayout.Mono or Av1ChromaLayout.Y420 ? 0
            : throw new ArgumentOutOfRangeException(nameof(layout));
    }
}
