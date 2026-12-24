namespace Darkraise.Imaging.Codecs.Heic.Hevc.Encoding;

// A CU coded with one mode, or a 32x32 quarter of a CU of 64: a TU of each component, of up to 32x32 samples, held row by
// row without padding until the search knows whether the picture takes it.
internal sealed class HevcCtuSearchUnit
{
    private const int LumaSamples = 32 * 32;

    internal readonly ushort[][] Samples = [new ushort[LumaSamples], new ushort[LumaSamples / 4], new ushort[LumaSamples / 4]];

    // Undefined for a component that is not coded.
    internal readonly short[][] Levels = [new short[LumaSamples], new short[LumaSamples / 4], new short[LumaSamples / 4]];

    // By component: whether a level is non-zero, and the sum of squared differences at the scale of 8-bit samples.
    internal readonly bool[] IsCoded = new bool[3];
    internal readonly int[] Distortion = new int[3];

    internal int Mode { get; set; }

    // False at 4:0:0 and for the last three of four 4x4 luma units; Cb and Cr are then neither coded nor distorted.
    internal bool HasChroma { get; private set; }

    internal bool IsAnyCoded => IsCoded[0] || IsCoded[1] || IsCoded[2];

    // Readies the buffers for a unit of another place or size.
    internal void Start(bool hasChroma)
    {
        HasChroma = hasChroma;
        IsCoded.AsSpan().Clear();
        Distortion.AsSpan().Clear();
    }

    // The flags of HevcCell.Cbf for TUs at transformDepth.
    internal ushort Cbf(int transformDepth)
    {
        int flags = (IsCoded[0] ? 1 : 0) | (IsCoded[1] ? 1 << 5 : 0) | (IsCoded[2] ? 1 << 10 : 0);
        return (ushort)(flags << (4 - transformDepth));
    }
}
