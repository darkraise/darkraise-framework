namespace Darkraise.Imaging.Codecs.Heic.Hevc.Inter;

// PartMode of an inter CU, in the order of part_mode (Table 7-10).
internal enum HevcPartMode : byte
{
    Whole,
    TwoRows,
    TwoColumns,
    Quarters,
    SmallAbove,
    SmallBelow,
    SmallLeft,
    SmallRight,
}
