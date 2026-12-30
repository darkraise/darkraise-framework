// Origin: https://vcgit.hhi.fraunhofer.de/jvet/HM/-/tree/HM-18.0 source/Lib/TLibDecoder/TDecCu.cpp, source/Lib/TLibDecoder/TDecEntropy.cpp, source/Lib/TLibDecoder/TDecSbac.cpp, source/Lib/TLibDecoder/TDecSlice.cpp, source/Lib/TLibCommon/TComDataCU.cpp
// Version: HM-18.0, ported to C#.
// Licence: BSD 3-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Codecs.Heic.Hevc.Bitstream;
using Darkraise.Imaging.Codecs.Heic.Hevc.Transform;
using Darkraise.IO;

namespace Darkraise.Imaging.Codecs.Heic.Hevc.Syntax;

// What decoding a picture keeps of its blocks, for the blocks after them and for the in-loop filters. Per 4x4 luma unit:
// the coding tree depth, the luma intra mode (DC for a PCM or an inter CU, as 8.4.2 reads it), QpY, the flags below, and
// the region (one slice within one tile, 6.4.1) that reconstructed it; per CTB its slice, tile, region, slice header and
// SAO parameters. One object serves the pictures of a sequence one after the other, whose regions are never alike.
internal sealed class HevcPictureMaps
{
    internal const byte PcmFlag = 1;
    internal const byte BypassFlag = 2;

    // A coding or transform block begins at the unit's left or top side.
    internal const byte LeftEdgeFlag = 4;
    internal const byte TopEdgeFlag = 8;

    // A prediction block does.
    internal const byte LeftPartFlag = 16;
    internal const byte TopPartFlag = 32;

    // The unit's luma transform block has coefficients.
    internal const byte CodedFlag = 64;
    internal const byte SkippedFlag = 128;

    // Beyond it the numbers of the regions begin again.
    private const int MostRegions = 1 << 30;

    internal HevcPictureMaps(HevcSps sps)
    {
        Sps = sps;
        UnitsWide = sps.Width >> 2;
        int units = UnitsWide * (sps.Height >> 2);
        CtDepth = AllocationHook.Allocate<byte>(units);
        IntraMode = AllocationHook.Allocate<byte>(units);
        Flags = AllocationHook.Allocate<byte>(units);
        QpY = AllocationHook.Allocate<sbyte>(units);
        Reconstructed = AllocationHook.Allocate<int>(units);
        CtbSlice = AllocationHook.Allocate<int>(sps.PicSizeInCtbs);
        CtbTile = AllocationHook.Allocate<int>(sps.PicSizeInCtbs);
        CtbRegion = AllocationHook.Allocate<int>(sps.PicSizeInCtbs);
        TsToRs = AllocationHook.Allocate<int>(sps.PicSizeInCtbs);
        CtbHeader = new HevcSliceHeader[sps.PicSizeInCtbs];
        Sao = AllocationHook.Allocate<HevcSaoParameters>(3L * sps.PicSizeInCtbs);
    }

    internal HevcSps Sps { get; }

    internal HevcPps Pps { get; private set; } = null!;

    internal HevcPicture Picture { get; private set; } = null!;

    internal HevcScalingFactors? Scaling { get; private set; }

    internal int UnitsWide { get; }

    internal byte[] CtDepth { get; }

    internal byte[] IntraMode { get; }

    internal byte[] Flags { get; }

    internal sbyte[] QpY { get; }

    internal int[] Reconstructed { get; }

    // Per CTB in raster order: the tile scan address of the slice that holds it (HM's SliceCurStartCtuTsAddr, so a
    // later slice has a larger value) or -1, its tile, and its slice's header.
    internal int[] CtbSlice { get; }

    internal int[] CtbTile { get; }

    internal int[] CtbRegion { get; }

    internal HevcSliceHeader[] CtbHeader { get; }

    // CtbAddrTsToRs.
    internal int[] TsToRs { get; }

    // Each CTB's SAO parameters, three components each.
    internal HevcSaoParameters[] Sao { get; }

    // Room for the deblocked samples that SAO reads, kept for the next picture.
    private readonly ushort[]?[] _copies = new ushort[3][];

    internal ushort[] CopyOf(int component, int samples) => _copies[component] ??= AllocationHook.Allocate<ushort>(samples);

    // The region decoded last; they are numbered from 1.
    internal int Region { get; set; }

    // The bytes a picture of the SPS's size keeps in these maps.
    internal static long Bytes(HevcSps sps)
    {
        long units = (long)(sps.Width >> 2) * (sps.Height >> 2);
        return (units * 8) + (sps.PicSizeInCtbs * (16L + 8 + (3 * 28)));
    }

    // Makes ready for a picture of the SPS.
    internal void Begin(HevcPps pps, HevcPicture picture)
    {
        Picture = picture;
        if (Region > MostRegions)
        {
            Array.Clear(Reconstructed);
            Array.Clear(CtbRegion);
            Region = 0;
        }

        Array.Fill(CtbSlice, -1);
        Array.Clear(Sao);
        if (ReferenceEquals(pps, Pps))
            return;
        Pps = pps;
        Scaling = Sps.ScalingListEnabled ? HevcScalingFactors.Create(pps.ScalingList ?? Sps.ScalingList!) : null;

        // CtbAddrTsToRs and TileId of 6.5.1, with the tiles in raster order.
        int[] columns = pps.ColumnBoundaries;
        int[] rows = pps.RowBoundaries;
        int ts = 0;
        for (int tileY = 0; tileY < pps.TileRows; tileY++)
        {
            for (int tileX = 0; tileX < pps.TileColumns; tileX++)
            {
                for (int y = rows[tileY]; y < rows[tileY + 1]; y++)
                {
                    for (int x = columns[tileX]; x < columns[tileX + 1]; x++)
                    {
                        int rs = (y * Sps.PicWidthInCtbs) + x;
                        TsToRs[ts++] = rs;
                        CtbTile[rs] = (tileY * pps.TileColumns) + tileX;
                    }
                }
            }
        }
    }

    // Every CTB of the picture belongs to a decoded slice segment.
    internal void CheckComplete()
    {
        if (Array.IndexOf(CtbSlice, -1) >= 0)
            throw new MalformedFileException("An HEVC picture's slice segments do not cover all of its CTBs.");
    }
}
