using System.Buffers.Binary;
using System.IO.Compression;

namespace Darkraise.AotTests.Modules;

// Three cases of the heic conformance corpus and the planes of four heic-encode cases, byte for byte (HeicSampleTests
// compares them), as the checks read no repository file.
internal static class HeicSamples
{
    // cases/alpha-grid.heic: a 2x2 grid of 64x64 4:2:0 tiles cropped to 120x100, with a grid of 4:0:0 alpha tiles.
    public static byte[] AlphaGrid { get; } =
        Convert.FromBase64String(
            """
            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
            hBEAkHcQZZJiJIzUF4T2hFMP5oAAAAEBAHgAZA==
            """
        );

    // cases/alpha-depth.heic: a 128x96 4:2:0 image with a 4:0:0 alpha item and a half-size depth item.
    public static byte[] AlphaDepth { get; } =
        Convert.FromBase64String(
            """
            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
            azFJtEZY4GHW1T9pgA==
            """
        );

    // cases/single-10bit.heic: a single 10-bit 4:2:0 image.
    public static byte[] Single10 { get; } =
        Convert.FromBase64String(
            """
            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
            """
        );

    // The planes three heic-encode cases are coded from, references/graphic-8-420.yuv (128x96), graphic-10-420.yuv and
    // odd-8-400.yuv (68x46): Y, then Cb and Cr, a byte a sample at 8 bits and two little-endian ones at 10.
    public static byte[] Graphic8 { get; } =
        Inflate(
            """
            eNrt2zlPFVEcBfAPYkFhAXwDIx0JhdFIBMMiahTFQIIbS2Q3roC4ESlYjBo1MbGwIDERSMAEWqWgpaDhG9A/7mSGcyhOM5mQKe751fN/h7z77tz/nTtU
            KuXqERqFfaFJ+Cb8Fe5mnO985zs/1vxBYVL4IbwTLgk7wo2M853vfOc7v5z8ktv/yilhXHgitAttQofQknG+853v/FjzrwovhC9Cr/BJuC1UZZzvfOc7
            3/nl5Jfd/w8JzcJ5YUP4LrwSjvZLzne+850fa/4f4b0wIpwVVoTTwnTG+c53vvOdX05+2f3/SZ1rH6eekx2tg853vvOdH2v+SZ0rHzcvtGac73znO9/5
            5eT3wyN4Dg+Bbyd1wlhwB+7BNNwCvt3aAMNB7PU8uXkAfOuL5zUfoRWS34Xri9XziehNYOf0EkZhGH4Fc1APV2AGOLv6YDeIvZ5PvX/COdgCjjM/Mxlh
            1xer/wpvgafOnEmXgTNmMdiEJeAVb6AGPsDvIPZ6vqU1AFz19+AicJzXAtcXq8/T66QeQ3JtnrU+xfrk2tjr86zVKfaws4Hri9Vz1rDDmYJV4Kjdh89B
            N3CFZ9YBTMB1WA9ir38GHAmuFdvAU3/Orv+B64vV8740C9yJs7tiDmdcMtbcP7OT+gfck7Cn4q8jmUOx1/N75X2Fd50LwDsZ15nXgeuL1fOu9RTYE7Hr
            vwbcSSSjzlT+JVw/qqEO2LF1BbHX8xvm+1r8r48uOAPccdcGri9Wn6fXSXEnsBDkWetTXFOWg9jr86zVKX5SMhquL1Z/CK5AxmM=
            """
        );

    public static byte[] Graphic10 { get; } =
        Inflate(
            """
            eNrt3V1ojnEYx/H7uv4lJWLCAZN24CWvJyyZcTClZNsxNYqVHExWlPKWlCSavKQQQnJCycmQA0WJ8pJSiibLvKQkZUUe6b5X9/Ncv9V1cne3/r99zvfr
            W1vP8/8/e/ZUQiVqV8Wn2el08FktPkfVJzi/bks19rOf/exnP/vZz372x9X/2mm6+px3anJaJT5rg89+qcZ+9rOf/exnP/vZz372x9Rfifz+vyvx+Sk+
            o9Rns/hscNrmtK4G+9nPfvazn/3sZz/74+rvdpqsPgecbonPLvU5Lj57kmrsZz/72c9+9rOf/exnf0z9sd//vxefNU7znSrqc8JpjtOKGuxnP/vZz372
            s5/97I+s32ml02fxGUh8+tXnWOIzU6uxn/3sZz/72c9+9rOf/TH1x37/P9Lerz2cTqfa8yD72c9+9rOf/exnP/vj6h9p71cezib16ZBq7Gc/+9nPfvaz
            n/3sZ39M/U+Bt8AEtR6J9RI4DPzInAF6gQa1joh1BagD+jPcj3v/BnAfmKZWj1jb1Vov1jJNcZ/7Ze7PBg6Khe6cpqj1TawPQK+m2oHRYm0BFqj1Riz0
            ONUdUtyPe79PrOtqNYhVF6ybYs1Vqz7Dfe6XuX8IaAQmAlOBdrFmqbU1My5YXWqh77EEuJhYrWq9ynA/7v2NYj0DmtXaF6xGsa6p9TXDfe6XuV/UvU7e
            X+Bhpqhzfd5vYOj7cj/u/aLO1XkdQEuG+9wvc/+5WOgOB33WwSfgj1h3gd2auiAWOsMvV+tFsAbF2gn80hT3494fC6DnOpcSqylY88RCnye4NKS4z/0y
            9z+K1aLWWQD9n4wxatUDQ68rPwHQndTiYD0Qa5Ja6DHxjqS4H/c++nlFz1cG1FooFnpOhs4zizTFfe6Xuf9OLPR5BeOBVrF2AOg1iaHf9XsAekycAZxL
            rC9A7d88/Xcqw/2499uAHrXQveZJoC+x2tS6nKS4z/0y94u618n7Llanpoo61+ehc8pjTXE/7v2iztV5g2rtzXCf+2Xu/wOfzl3o
            """
        );

    public static byte[] OddGray { get; } =
        Inflate(
            """
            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
            11//jzv+CyyWAT0=
            """
        );

    // The 10-bit 4:2:0 planes of the corpus's picture "smooth", as tools/conformance/heic_encode_generate.py makes them: a
    // flat area, a ramp and a textured CTU, which take the 64x64 coding units no other sample has.
    public static byte[] Smooth10 { get; } = Smooth();

    private static byte[] Smooth()
    {
        const int Width = 192;
        const int Height = 128;
        var planes = new byte[Width * Height * 3];
        Span<byte> free = planes;
        for (int plane = 0; plane < 3; plane++)
        {
            int step = plane == 0 ? 1 : 2;
            for (int y = 0; y < Height; y += step)
            {
                for (int x = 0; x < Width; x += step)
                {
                    int luma = x < 64 ? 240 : 240 + x - 64 + (2 * y);
                    if (x >= 128 && y >= 64)
                        luma += 4 * ((((x * x) + (7 * x * y)) % 64) - 32);
                    int value =
                        plane == 0 ? luma
                        : plane == 1 ? 400 + y
                        : 600 - (4 * x / 6);
                    BinaryPrimitives.WriteUInt16LittleEndian(free, (ushort)value);
                    free = free[2..];
                }
            }
        }

        return planes;
    }

    private static byte[] Inflate(string base64)
    {
        using var packed = new ZLibStream(new MemoryStream(Convert.FromBase64String(base64)), CompressionMode.Decompress);
        using var planes = new MemoryStream();
        packed.CopyTo(planes);
        return planes.ToArray();
    }
}
