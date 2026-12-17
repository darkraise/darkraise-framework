// Origin: https://aomedia.googlesource.com/aom/+/refs/tags/v3.14.1 av1/encoder/tx_search.c, av1/encoder/tx_prune_model_weights.h, av1/encoder/ml.c, aom_dsp/sse.c
// Version: libaom 3.14.1, ported to C#.
// Licence: BSD 2-Clause with the Alliance for Open Media Patent License 1.0 (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

namespace Darkraise.Imaging.Codecs.Avif.Av1.Rd;

// What ml_predict_intra_tx_depth_prune decides for an 8x8 block's largest transform: search every depth, skip the
// largest (TX_PRUNE_LARGEST) or skip the smaller depths (TX_PRUNE_SPLIT).
internal enum TxDepthPrune
{
    None,
    Largest,
    Split,
}

// ml_predict_intra_tx_depth_prune at 8 bits for an 8x8 luma block's 8x8 residual (speed 6,
// prune_intra_tx_depths_using_nn): the residual's mean and deviation features, the source variance and the dc step,
// scored by av1_intra_tx_split_nnconfig_8x8 through av1_nn_predict_c in single precision, in libaom's C order.
internal static class IntraTxDepthPrune
{
    private const int Features = 14;
    private const int Hidden = 16;
    private const float SplitThreshold = -0.405465f;
    private const float LargestThreshold = 0.405465f;

    internal static TxDepthPrune Predict(ReadOnlySpan<short> residual, uint sourceVariance, int dcStep)
    {
        Span<float> features = stackalloc float[Features];
        int index = MeanDevFeatures(residual, 8, 8, 8, features);
        features[index++] = Av1Math.Log1P((float)sourceVariance);
        features[index] = Av1Math.Log1P((float)(dcStep * dcStep) / 256.0f);
        for (int i = 0; i < Features; i++)
            features[i] = (features[i] - Mean[i]) / Std[i];

        // av1_nn_predict_c: one ReLU hidden layer, a linear output, then av1_nn_output_prec_reduce.
        Span<float> hidden = stackalloc float[Hidden];
        for (int node = 0; node < Hidden; node++)
        {
            float value = Bias0[node];
            for (int i = 0; i < Features; i++)
                value += Weights0[node * Features + i] * features[i];
            hidden[node] = value > 0.0f ? value : 0.0f;
        }

        float score = Bias1[0];
        for (int i = 0; i < Hidden; i++)
            score += Weights1[i] * hidden[i];
        score = (int)((double)(score * 512) + 0.5) * (float)(1.0 / 512);
        return score <= SplitThreshold ? TxDepthPrune.Split
            : score > LargestThreshold ? TxDepthPrune.Largest
            : TxDepthPrune.None;
    }

    // get_mean_dev_features over aom_get_blk_sse_sum_c: the block's mean and deviation, each half-sized sub-block's,
    // the deviation of the sub-block means and the mean sub-block deviation; returns the next feature index.
    private static int MeanDevFeatures(ReadOnlySpan<short> data, int stride, int width, int height, Span<float> features)
    {
        int subHeight = height >= width ? height >> 1 : height;
        int subWidth = width >= height ? width >> 1 : width;
        int count = width * height;
        int subCount = subWidth * subHeight;
        int index = 2;
        int totalSum = 0;
        long totalSquares = 0;
        int subBlocks = 0;
        double meanSquares = 0.0;
        float deviationSum = 0.0f;
        for (int row = 0; row < height; row += subHeight)
        {
            for (int col = 0; col < width; col += subWidth)
            {
                int sum = 0;
                long squares = 0;
                for (int y = 0; y < subHeight; y++)
                {
                    for (int x = 0; x < subWidth; x++)
                    {
                        int v = data[(row + y) * stride + col + x];
                        sum += v;
                        squares += v * v;
                    }
                }

                totalSum += sum;
                totalSquares += squares;
                float mean = (float)sum / subCount;
                float deviation = Deviation(mean, squares, subCount);
                features[index++] = mean;
                features[index++] = deviation;
                meanSquares += mean * mean;
                deviationSum += deviation;
                subBlocks++;
            }
        }

        float levelMean = (float)totalSum / count;
        features[0] = levelMean;
        features[1] = Deviation(levelMean, totalSquares, count);
        features[index++] = Deviation(levelMean, meanSquares, subBlocks);
        features[index++] = deviationSum / subBlocks;
        return index;
    }

    // get_dev.
    private static float Deviation(float mean, double squares, int count)
    {
        float expectedSquare = (float)(squares / count);
        float difference = expectedSquare - mean * mean;
        return difference > 0 ? Av1Math.Sqrt(difference) : 0;
    }

    // csharpier-ignore-start

    private static ReadOnlySpan<float> Mean =>
    [
        0.110706f, 18.901518f, 0.250436f, 13.483487f, 0.118141f, 14.318728f,
        0.028409f, 14.257664f, 0.045839f, 15.143358f, 9.702971f, 14.300809f,
        6.018646f, 3.682534f,
    ];

    private static ReadOnlySpan<float> Std =>
    [
        13.750575f, 13.440116f, 14.334330f, 12.236641f, 18.415247f, 12.733355f,
        18.309339f, 12.858130f, 23.465142f, 13.447014f, 8.625048f, 10.456774f,
        1.185447f, 1.810423f,
    ];

    private static ReadOnlySpan<float> Weights0 =>
    [
        -0.156142f, -0.753623f, 0.026883f, 0.039188f, -0.035310f, 0.106140f,
        0.051622f, 0.077838f, 0.101632f, 0.107278f, 0.232200f, 0.269083f,
        0.048966f, -1.553293f, -0.113983f, -0.151248f, -0.067369f, 0.787292f,
        0.076651f, -0.802634f, 0.266414f, 1.107563f, -0.068848f, -0.956468f,
        -0.074920f, -0.192258f, 0.006207f, 0.176196f, -0.493442f, 0.152290f,
        -0.208874f, -0.014658f, 0.297385f, -0.351695f, 0.246295f, -0.178519f,
        -0.204191f, 0.049663f, -0.330343f, -0.299754f, 0.246215f, -0.014558f,
        -0.117611f, 0.206445f, 0.045840f, -0.047563f, -0.049679f, 0.406892f,
        -0.052307f, -1.513404f, 0.166166f, 0.520760f, -0.143320f, -0.593928f,
        -0.010533f, 0.250752f, 0.076738f, 0.537512f, -0.082619f, -1.534031f,
        0.047109f, 0.634247f, -0.089730f, 0.545534f, -0.022742f, -0.779047f,
        -0.606358f, -0.199145f, -0.051269f, 0.248784f, 0.327545f, -0.851751f,
        0.071739f, 0.035975f, 0.387781f, -0.136427f, -0.284436f, 0.578449f,
        -0.198276f, 0.579950f, 0.600111f, -0.370164f, -0.215297f, 0.517342f,
        0.200061f, -2.507660f, -0.030851f, 0.227315f, -0.078289f, 0.276052f,
        -0.050281f, 0.251481f, -0.139318f, 0.281175f, 0.226524f, 0.058968f,
        0.197436f, 0.517294f, -0.105914f, -1.599567f, 0.064985f, 0.043209f,
        -0.280038f, 0.126874f, 0.330387f, -0.014407f, 0.031241f, 0.237801f,
        0.948959f, -0.253791f, -0.022622f, -0.061430f, 0.265852f, 0.750823f,
        0.086606f, 0.853527f, -0.180971f, -1.255744f, -0.152979f, -1.022198f,
        -0.044708f, 0.506424f, -0.501968f, -0.416863f, -0.012688f, 0.193523f,
        -0.093698f, 0.430875f, 0.007379f, 0.019278f, 0.080890f, 0.462755f,
        -0.054326f, -0.157611f, -0.004851f, -1.275676f, -0.060528f, -0.508170f,
        0.195429f, -0.023534f, 0.355211f, 0.983561f, -0.122036f, -0.911948f,
        -0.172280f, -1.135245f, -0.043211f, 0.576456f, -0.075247f, 0.429734f,
        -0.246309f, -0.355575f, -0.048809f, 0.217113f, 0.078385f, 0.720341f,
        0.007070f, 0.144617f, -0.167642f, 0.303056f, -0.031425f, 0.123448f,
        -0.320530f, 0.164070f, -0.497849f, -0.233918f, -0.032123f, 0.084983f,
        0.312216f, 0.062609f, -0.389815f, 0.237593f, 0.000157f, -0.642068f,
        0.167898f, 0.495234f, -0.083493f, -0.555971f, 0.124437f, 0.381125f,
        -0.459219f, 0.047924f, -0.138222f, -2.232816f, 0.127585f, -0.102420f,
        0.131598f, 0.036837f, -0.163055f, -0.067429f, -0.078521f, -0.055666f,
        1.387057f, 0.400154f, -0.003355f, -0.073627f, -0.305098f, -0.413383f,
        -0.008266f, -0.038329f, 0.209808f, 0.375777f, 0.037274f, -0.050226f,
        -0.100576f, 0.237441f, 0.237854f, 0.828296f, 0.001149f, -0.093964f,
        0.214051f, -0.031486f, -0.561307f, 0.014540f, 0.169357f, 0.323202f,
        -0.395334f, -0.038941f, 0.476800f, -0.213122f, -0.287521f, -0.420717f,
        -0.054142f, -0.102266f,
    ];

    private static ReadOnlySpan<float> Bias0 =>
    [
        -1.150850f, -0.236404f, 0.184554f, -0.904162f, -0.949979f, 0.427016f,
        -0.546867f, -0.611094f, -0.676570f, -0.208959f, -0.286384f, 0.562238f,
        0.434197f, -0.746518f, 0.123085f, -0.549836f,
    ];

    private static ReadOnlySpan<float> Weights1 =>
    [
        0.749814f, 0.598172f, 0.375611f, 0.751612f, 0.947538f, -0.282228f,
        -1.457522f, -1.092290f, 0.738657f, 0.575779f, 0.514823f, -0.560616f,
        -0.491619f, -1.482014f, 0.524625f, -0.533590f,
    ];

    private static ReadOnlySpan<float> Bias1 =>
    [
        -0.488888f,
    ];
    // csharpier-ignore-end
}
