// Origin: https://github.com/libjxl/libjxl/blob/v0.11.2/lib/jxl/epf.cc
// Version: libjxl 0.11.2, ported to C#.
// Licence: BSD 3-Clause, with Google's patent grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Codecs.JpegXl.Frames;

namespace Darkraise.Imaging.Codecs.JpegXl.VarDct;

// ComputeSigma: the edge-preserving filter's inverse sigma per block, from each varblock's quantisation step and each
// block's sharpness. libjxl pads the image by mirrored blocks for its groups' borders; a whole-frame stage reads only
// the blocks under its output pixels, so the port keeps none.
internal static class JxlEpfSigma
{
    // kInvSigmaNum.
    public const float InvSigmaNum = -1.1715728752538099024f;

    public static float[] Compute(JxlLoopFilter filter, JxlVarDctFrame frame, JxlDecodeBudget budget)
    {
        int xBlocks = frame.XBlocks;
        float quantScale = frame.Quantizer.GlobalScaleFloat;
        float[] sigma = budget.Allocate<float>((long)xBlocks * frame.YBlocks, "EPF sigma");
        for (int by = 0; by < frame.YBlocks; by++)
        {
            for (int bx = 0; bx < xBlocks; bx++)
            {
                int at = (by * xBlocks) + bx;
                byte strategy = frame.Strategy[at];
                if ((strategy & 1) == 0)
                {
                    continue;
                }

                var type = (JxlAcStrategyType)(strategy >> 1);
                float sigmaQuant = filter.EpfQuantMul / (quantScale * frame.QuantField[at] * InvSigmaNum);
                for (int iy = 0; iy < JxlAcStrategy.CoveredBlocksY(type); iy++)
                {
                    for (int ix = 0; ix < JxlAcStrategy.CoveredBlocksX(type); ix++)
                    {
                        int block = at + (iy * xBlocks) + ix;
                        float value = sigmaQuant * filter.EpfSharpLut[frame.EpfSharpness[block]];
                        sigma[block] = 1.0f / Math.Min(-1e-4f, value);
                    }
                }
            }
        }

        return sigma;
    }
}
