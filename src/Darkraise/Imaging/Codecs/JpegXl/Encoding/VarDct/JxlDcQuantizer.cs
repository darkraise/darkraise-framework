// Origin: https://github.com/libjxl/libjxl/blob/v0.11.2/lib/jxl/enc_modular.cc, quantizer.h, compressed_dc.cc
// Version: libjxl 0.11.2, ported to C#.
// Licence: BSD 3-Clause, with Google's patent grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Codecs.JpegXl.Encoding.Modular;
using Darkraise.Imaging.Codecs.JpegXl.Modular;
using Darkraise.Imaging.Codecs.JpegXl.VarDct;

namespace Darkraise.Imaging.Codecs.JpegXl.Encoding.VarDct;

// The quantised DC of a frame whose DC steps and chroma-from-luma base are the format's defaults: X is not predicted from
// Y, and B is Y plus its own part.
internal static class JxlDcQuantizer
{
    // What a DC sample may be off its prediction, in steps, and still take it.
    private const float DeadZone = 0.62f;

    // AddVarDCTDC's values. With extra precision each sample is quantised as its difference from the weighted predictor's
    // guess, and a large difference to an even number; the predictor starts anew in every DC group.
    public static void Quantize(
        JxlVarDctState state,
        float[][] dc,
        JxlEncoderParameters parameters,
        int dcGroup,
        CancellationToken cancellationToken
    )
    {
        for (int c = 0; c < 3; c++)
        {
            if (state.Dc[c].Length == 0)
            {
                state.Dc[c] = new int[state.XBlocks * state.YBlocks];
            }
        }

        JxlBlockRect blocks = state.DcGroupBlocks(dcGroup);
        bool predicted = parameters.ExtraDcPrecision != 0;
        float mul = 1 << parameters.ExtraDcPrecision;
        float lumaStep = Step(state, 1) / mul;
        int[] output = new int[blocks.Width * blocks.Height];
        float[] row = new float[blocks.Width];
        foreach (int c in (ReadOnlySpan<int>)[1, 0, 2])
        {
            float inverseStep = InverseStep(state, c) * mul;
            var predictor = new JxlWeightedState(JxlWpHeader.Default, blocks.Width);
            for (int y = 0; y < blocks.Height; y++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                int at = ((blocks.Y + y) * state.XBlocks) + blocks.X;
                dc[c].AsSpan(at, blocks.Width).CopyTo(row);
                if (c == 2)
                {
                    ReadOnlySpan<int> luma = state.Dc[1].AsSpan(at, blocks.Width);
                    for (int x = 0; x < row.Length; x++)
                    {
                        row[x] -= luma[x] * lumaStep;
                    }
                }

                for (int x = 0; x < row.Length; x++)
                {
                    float value = row[x] * inverseStep;
                    output[(y * blocks.Width) + x] = predicted
                        ? AgainstPrediction(value, output, blocks.Width, x, y, predictor)
                        : (int)MathF.Round(value, MidpointRounding.AwayFromZero);
                }

                output.AsSpan(y * blocks.Width, blocks.Width).CopyTo(state.Dc[c].AsSpan(at));
            }
        }
    }

    // DequantDC of the whole frame: the DC a decoder restores, before it is smoothed.
    public static void Restore(JxlVarDctState state, JxlEncoderParameters parameters, float[][] dc)
    {
        float mul = 1.0f / (1 << parameters.ExtraDcPrecision);
        float stepX = Step(state, 0) * mul;
        float stepY = Step(state, 1) * mul;
        float stepB = Step(state, 2) * mul;
        for (int i = 0; i < dc[1].Length; i++)
        {
            float luma = state.Dc[1][i] * stepY;
            dc[0][i] = state.Dc[0][i] * stepX;
            dc[1][i] = luma;
            dc[2][i] = luma + (state.Dc[2][i] * stepB);
        }
    }

    // GetDcStep: what one step of a channel's DC is worth without extra precision.
    public static float Step(JxlVarDctState state, int channel) =>
        JxlAcQuantizer.InverseGlobalScale(state) / state.QuantDc * (1.0f / InverseDcQuant(channel));

    // GetInvDcStep.
    private static float InverseStep(JxlVarDctState state, int channel) =>
        InverseDcQuant(channel) * (JxlAcQuantizer.GlobalScale(state) * state.QuantDc);

    // kInvDCQuant.
    private static float InverseDcQuant(int channel) =>
        channel == 0 ? 4096.0f
        : channel == 1 ? 512.0f
        : 256.0f;

    // QuantizeWP.
    private static int AgainstPrediction(float value, int[] output, int width, int x, int y, JxlWeightedState predictor)
    {
        var around = new JxlNeighbours(output, width, x, y);
        long guess = predictor.Predict(
            x,
            y,
            width,
            around.Top,
            around.Left,
            around.TopRight,
            around.TopLeft,
            around.TopTop,
            properties: null,
            offset: 0
        );
        value -= guess;
        if (value is > -DeadZone and < DeadZone)
        {
            value = 0;
        }

        int residual = (int)MathF.Round(value, MidpointRounding.AwayFromZero);
        if (residual is > 2 or < -2)
        {
            residual = (int)(MathF.Round(value * 0.5f, MidpointRounding.AwayFromZero) * 2);
        }

        int quantized = residual + (int)guess;
        predictor.UpdateErrors(quantized, x, y, width);
        return quantized;
    }
}
