namespace Darkraise.Text.Fonts.Variations;

// A signed 16-bit number with 14 fraction bits, as normalized coordinates are written.
internal static class F2Dot14
{
    public const int Bytes = 2;

    public static float Read(ref FontReader reader) => reader.ReadInt16() / 16_384f;
}
