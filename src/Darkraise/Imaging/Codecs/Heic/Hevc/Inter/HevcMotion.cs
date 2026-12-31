namespace Darkraise.Imaging.Codecs.Heic.Hevc.Inter;

// A motion vector in quarters of a luma sample.
internal readonly record struct HevcVector(short X, short Y);

// The motion of a 4x4 luma unit: for each list its vector and reference index, -1 where the list is not used. An intra
// unit uses neither. The vector of an unused list is zero, so equal motion has equal fields.
internal readonly record struct HevcMotion(HevcVector Vector0, HevcVector Vector1, sbyte Index0, sbyte Index1)
{
    internal static HevcMotion Intra => new(default, default, -1, -1);

    internal bool IsInter => Index0 >= 0 || Index1 >= 0;

    internal bool IsBi => (Index0 | Index1) >= 0;

    internal HevcVector Vector(int list) => list == 0 ? Vector0 : Vector1;

    internal int Index(int list) => list == 0 ? Index0 : Index1;
}

// Which pictures the reference indexes of a slice mean: PicOrderCntVal and "used for long-term reference", by list and
// index, as they were when the slice was decoded. It outlives the slice, for the pictures that take their picture as the
// collocated one.
internal sealed record HevcReferenceOrders(int[][] Orders, bool[][] IsLongTerm);

// The motion of a picture, which its deblocking and later pictures read.
internal sealed class HevcMotionField(int unitsWide, int units, int log2Ctb, int ctbsWide, int ctbs)
{
    // Per 4x4 luma unit, row-major.
    internal HevcMotion[] Units { get; } = new HevcMotion[units];

    // Per CTB in raster order.
    internal HevcReferenceOrders?[] CtbOrders { get; } = new HevcReferenceOrders?[ctbs];

    internal HevcMotion At(int x, int y) => Units[((y >> 2) * unitsWide) + (x >> 2)];

    internal HevcReferenceOrders? OrdersAt(int x, int y) => CtbOrders[((y >> log2Ctb) * ctbsWide) + (x >> log2Ctb)];

    // Makes every unit an intra one.
    internal void Clear()
    {
        Units.AsSpan().Fill(HevcMotion.Intra);
        CtbOrders.AsSpan().Clear();
    }
}

// What the blocks of a P or B slice are predicted from.
internal sealed class HevcSliceReferences
{
    // By list and reference index, RefPicList0 and RefPicList1.
    internal required HevcPicture[][] Pictures { get; init; }

    internal required HevcReferenceOrders Orders { get; init; }

    // PicOrderCntVal of the current picture.
    internal required int Order { get; init; }

    // ColPic, or null when slice_temporal_mvp_enabled_flag is 0.
    internal HevcPicture? Collocated { get; init; }

    internal bool IsCollocatedFromList0 { get; init; }

    // NoBackwardPredFlag: no reference follows the current picture in output order.
    internal bool HasNoBackward { get; init; }
}
