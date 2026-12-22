// Origin: https://github.com/libjxl/libjxl/blob/v0.11.2/lib/jxl/modular/transform/rct.cc
// Version: libjxl 0.11.2, ported to C#.
// Licence: BSD 3-Clause, with Google's patent grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

namespace Darkraise.Imaging.Codecs.JpegXl.Modular;

// InvRCT: the reversible colour transform of three channels, its type a permutation (type / 7) and one of seven
// decorrelations (type % 7, 6 being YCoCg), in wrapping 32-bit arithmetic.
internal static class JxlRct
{
    public static void Inverse(JxlModularImage image, int begin, int rctType, CancellationToken cancellationToken)
    {
        JxlTransform.CheckEqualChannels(image, begin, (long)begin + 2);
        if (rctType == 0)
        {
            return;
        }

        int permutation = rctType / 7;
        int custom = rctType % 7;
        var channels = image.Channels;
        var inputs = (channels[begin], channels[begin + 1], channels[begin + 2]);
        int out0 = permutation % 3;
        int out1 = (permutation + 1 + (permutation / 3)) % 3;
        int out2 = (permutation + 2 - (permutation / 3)) % 3;
        if (custom == 0)
        {
            channels[begin + out0] = inputs.Item1;
            channels[begin + out1] = inputs.Item2;
            channels[begin + out2] = inputs.Item3;
            return;
        }

        int[] in0 = inputs.Item1.Pixels,
            in1 = inputs.Item2.Pixels,
            in2 = inputs.Item3.Pixels;
        var outputs = new[] { in0, in1, in2 };
        int[] o0 = outputs[out0],
            o1 = outputs[out1],
            o2 = outputs[out2];
        int width = inputs.Item1.Width;
        int second = custom >> 1;
        int third = custom & 1;
        for (int y = 0; y < inputs.Item1.Height; y++)
        {
            JxlCheckpoints.Check(JxlCheckpoint.Rct, y, cancellationToken);
            int end = (y * width) + width;
            for (int i = y * width; i < end; i++)
            {
                unchecked
                {
                    int a = in0[i],
                        b = in1[i],
                        c = in2[i];
                    if (custom == 6)
                    {
                        int tmp = a - (c >> 1);
                        int green = c + tmp;
                        int blue = tmp - (b >> 1);
                        o0[i] = blue + b;
                        o1[i] = green;
                        o2[i] = blue;
                    }
                    else
                    {
                        if (third != 0)
                        {
                            c += a;
                        }

                        if (second == 1)
                        {
                            b += a;
                        }
                        else if (second == 2)
                        {
                            b += (a + c) >> 1;
                        }

                        o0[i] = a;
                        o1[i] = b;
                        o2[i] = c;
                    }
                }
            }
        }
    }
}
