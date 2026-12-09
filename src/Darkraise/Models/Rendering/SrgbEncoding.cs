namespace Darkraise.Models.Rendering;

/// <summary>Linear light to 8-bit sRGB through a table fine enough that exact quarter values encode exactly.</summary>
internal static class SrgbEncoding
{
    private const int Steps = 16384;

    private static readonly byte[] Table = Build();

    public static byte Encode(float linear)
    {
        if (!(linear > 0))
            return 0;
        if (linear >= 1)
            return 255;
        return Table[(int)((linear * Steps) + 0.5f)];
    }

    private static byte[] Build()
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
}
