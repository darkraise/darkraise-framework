// Origin: https://github.com/libjxl/libjxl/blob/v0.11.2/lib/jxl/enc_ac_strategy.cc, enc_chroma_from_luma.cc
// Version: libjxl 0.11.2, ported to C#.
// Licence: BSD 3-Clause, with Google's patent grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Codecs.JpegXl.VarDct;

namespace Darkraise.Imaging.Codecs.JpegXl.Encoding.VarDct;

// The per-tile searches over a 64x64 tile: chroma from luma and the transform sizes. One instance per thread; it owns
// the scratch. Tiles may be searched in any order; each reads only its own pixels and masks.
internal sealed class JxlTileSearch
{
    // libjxl's Hare tier, the first with a search, and Squirrel, the first with a correlation before the strategies.
    private const int SearchEffort = 5;
    private const int FullEffort = 7;

    private readonly JxlCorrelationSearch? _correlation;
    private readonly JxlStrategySearch? _strategies;

    public JxlTileSearch(
        JxlVarDctState state,
        JxlXybImage image,
        JxlQuantAnalysis analysis,
        JxlQuantWeights weights,
        JxlEncoderParameters parameters
    )
    {
        State = state;
        Image = image;
        Analysis = analysis;
        Weights = weights;
        Parameters = parameters;
        if (parameters.Effort >= SearchEffort)
        {
            var tables = new JxlSearchTables(weights);
            _correlation = new JxlCorrelationSearch(state, image, tables);
            _strategies = new JxlStrategySearch(state, image, analysis, tables, parameters);
        }
    }

    public JxlVarDctState State { get; }

    public JxlXybImage Image { get; }

    public JxlQuantAnalysis Analysis { get; }

    public JxlQuantWeights Weights { get; }

    public JxlEncoderParameters Parameters { get; }

    // Sets YToX and YToB of the tile. With final false, a pass of effort 7 alone, the tile is taken as 8x8 transforms;
    // with final true, from effort 5, its strategies and quant field are used. Below effort 5 the factors stay 0.
    public void ChooseCorrelation(int tileX, int tileY, bool final)
    {
        if (Parameters.Effort < (final ? SearchEffort : FullEffort))
        {
            return;
        }

        _correlation!.Search(tileX, tileY, final, fast: Parameters.Effort < FullEffort);
    }

    // Sets the tile's Strategy entries; below effort 5 to 8x8 transforms without a search.
    public void ChooseStrategies(int tileX, int tileY)
    {
        if (_strategies is not null)
        {
            _strategies.Search(tileX, tileY);
            return;
        }

        JxlBlockRect tile = TileBlocks(State, tileX, tileY);
        for (int y = 0; y < tile.Height; y++)
        {
            State
                .Strategy.AsSpan(((tile.Y + y) * State.XBlocks) + tile.X, tile.Width)
                .Fill(((int)JxlAcStrategyType.Dct << 1) | 1);
        }
    }

    internal static JxlBlockRect TileBlocks(JxlVarDctState state, int tileX, int tileY)
    {
        int x = tileX * JxlColorCorrelation.TileDimInBlocks;
        int y = tileY * JxlColorCorrelation.TileDimInBlocks;
        return new JxlBlockRect(
            x,
            y,
            Math.Min(JxlColorCorrelation.TileDimInBlocks, state.XBlocks - x),
            Math.Min(JxlColorCorrelation.TileDimInBlocks, state.YBlocks - y)
        );
    }
}

// The quantisation tables of the transforms up to 64x64, for channel c from c times the transform's size on: Steps are the
// decoder's multipliers and Inverse their reciprocals, 0 at a transform's lowest frequencies, which the DC carries.
internal sealed class JxlSearchTables
{
    private const int Strategies = (int)JxlAcStrategyType.Dct32X64 + 1;

    private readonly float[][] _steps = new float[Strategies][];
    private readonly float[][] _inverse = new float[Strategies][];

    public JxlSearchTables(JxlQuantWeights weights)
    {
        weights.EnsureComputed((1u << Strategies) - 1);
        var inverses = new Dictionary<float[], float[]>();
        for (int i = 0; i < Strategies; i++)
        {
            var strategy = (JxlAcStrategyType)i;
            float[] steps = weights.Matrix(strategy, 0).Table;
            if (!inverses.TryGetValue(steps, out float[]? inverse))
            {
                inverse = WithoutLowest(weights.InverseMatrix(strategy), strategy);
                inverses.Add(steps, inverse);
            }

            _steps[i] = steps;
            _inverse[i] = inverse;
        }
    }

    public float[] Steps(JxlAcStrategyType strategy) => _steps[(int)strategy];

    public float[] Inverse(JxlAcStrategyType strategy) => _inverse[(int)strategy];

    private static float[] WithoutLowest(float[] weights, JxlAcStrategyType strategy)
    {
        float[] inverse = [.. weights];
        int x = JxlAcStrategy.CoveredBlocksX(strategy);
        int y = JxlAcStrategy.CoveredBlocksY(strategy);
        int longer = Math.Max(x, y);
        for (int c = 0; c < 3; c++)
        {
            for (int row = 0; row < Math.Min(x, y); row++)
            {
                inverse.AsSpan((c * x * y * 64) + (row * longer * 8), longer).Clear();
            }
        }

        return inverse;
    }
}
