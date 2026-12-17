namespace Darkraise.Models.Rendering;

/// <summary>
/// 8-bit sRGB to linear light and back, through tables; the encoding table is fine enough that every 8-bit value
/// survives the round trip.
/// </summary>
internal static class SrgbEncoding
{
    private const int Steps = 16384;

    private static readonly byte[] EncodeTable = BuildEncode();

    private static readonly float[] DecodeTable = BuildDecode();

    public static byte Encode(float linear)
    {
        if (!(linear > 0))
            return 0;
        if (linear >= 1)
            return 255;
        return EncodeTable[(int)((linear * Steps) + 0.5f)];
    }

    public static float Decode(byte encoded) => DecodeTable[encoded];

    private static byte[] BuildEncode()
    {
        var table = new byte[Steps + 1];
        for (int i = 0; i <= Steps; i++)
        {
            double linear = (double)i / Steps;
            double encoded = linear <= 0.0031308 ? 12.92 * linear : (1.055 * Math.Pow(linear, 1 / 2.4)) - 0.055;
            table[i] = (byte)Math.Round(encoded * 255, MidpointRounding.AwayFromZero);
        }

        return table;
    }

    private static float[] BuildDecode()
    {
        var table = new float[256];
        for (int i = 0; i < 256; i++)
        {
            double encoded = i / 255.0;
            table[i] = (float)(encoded <= 0.04045 ? encoded / 12.92 : Math.Pow((encoded + 0.055) / 1.055, 2.4));
        }

        return table;
    }
}
