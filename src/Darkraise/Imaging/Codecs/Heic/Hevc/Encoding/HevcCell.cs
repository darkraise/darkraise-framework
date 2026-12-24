namespace Darkraise.Imaging.Codecs.Heic.Hevc.Encoding;

// What the search decided for one 4x4 luma unit; every unit of a CU holds the CU's values, but LumaMode and Cbf of a CU of
// four 4x4 units, which are each unit's own.
internal struct HevcCell
{
    // The CU's depth: 0 for 64 samples, 3 for 8.
    internal byte Depth { get; set; }

    // The transform depth counted from the CTU, so a 64-sample CU has 1 and a CU of four units has 4.
    internal byte TransformDepth { get; set; }

    // Whether the CU is split into four 4x4 luma prediction units (part_mode NxN).
    internal bool IsSplit { get; set; }

    // intra_pred_mode of luma, 0 to 34. Chroma always takes the mode of the CU's first unit (intra_chroma_pred_mode 4).
    internal byte LumaMode { get; set; }

    // Coded block flags, five bits a component from the lowest (Y, Cb, Cr): bit 4 - d of a component is set when the TU at
    // transform depth d has a non-zero level, as Kvazaar's cbf_set keeps them.
    internal ushort Cbf { get; set; }

    // Whether the component's TU at transformDepth, or one below it, has a non-zero level.
    internal readonly bool IsCoded(int component, int transformDepth) =>
        ((Cbf >> (5 * component)) & (0x1f >> transformDepth)) != 0;
}
