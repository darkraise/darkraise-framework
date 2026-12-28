using Darkraise.Imaging.Codecs;

namespace Darkraise.Video.Vp9;

/// <summary>Everything that the tiles of a frame need, and that they do not change but for the blocks and samples of their own.</summary>
internal sealed class Vp9Frame
{
    internal const int Planes = 3;

    private readonly short[] _steps = new short[Vp9Header.Segments * 4];
    private readonly byte[] _levels = new byte[Vp9Header.Segments * 4 * 2];

    internal Vp9Header Header { get; } = new();

    internal Vp9FrameModes Modes { get; } = new();

    internal Vp9Odds Odds { get; } = new();

    internal Vp9Grid Grid { get; private set; } = new(0, 0);

    /// <summary>The picture that is made.</summary>
    internal Picture<ushort> Picture { get; set; } = null!;

    /// <summary>The pictures it is made from, by their number; the first stands for none.</summary>
    internal Vp9Reference?[] References { get; } = new Vp9Reference?[4];

    /// <summary>Whether the vectors of the frame before can be like those of this one.</summary>
    internal bool HasTraces { get; set; }

    internal byte[] Data { get; private set; } = [];

    internal void SetData(ReadOnlySpan<byte> data)
    {
        if (Data.Length < data.Length)
            Data = new byte[data.Length];
        data.CopyTo(Data);
    }

    internal void SetGrid(int columns, int rows) => Grid = new Vp9Grid(columns, rows);

    /// <summary>The steps between the values of a segment: the mean and the rest of the brightness, and the same of the colours.</summary>
    internal ReadOnlySpan<short> StepsOf(int segment) => _steps.AsSpan(4 * segment, 4);

    internal int LevelOf(in Vp9Block block) =>
        _levels[8 * block.Segment + 2 * Math.Max((int)block.First, 0) + (block.IsWithin || block.Mode == Vp9Mode.Still ? 0 : 1)];

    /// <summary>Works out the steps and the levels of all segments.</summary>
    internal void Prepare()
    {
        ReadOnlySpan<short> means = Header.Format.Depth switch
        {
            8 => Vp9Tables.Dc8,
            10 => Vp9Tables.Dc10,
            _ => Vp9Tables.Dc12,
        };
        ReadOnlySpan<short> others = Header.Format.Depth switch
        {
            8 => Vp9Tables.Ac8,
            10 => Vp9Tables.Ac10,
            _ => Vp9Tables.Ac12,
        };
        for (int segment = 0; segment < Vp9Header.Segments; segment++)
        {
            int step = Header.StepOf(segment);
            _steps[4 * segment] = means[Math.Clamp(step + Header.MeanStep, 0, 255)];
            _steps[4 * segment + 1] = others[step];
            _steps[4 * segment + 2] = means[Math.Clamp(step + Header.ColourMeanStep, 0, 255)];
            _steps[4 * segment + 3] = others[Math.Clamp(step + Header.ColourStep, 0, 255)];
            PrepareLevels(segment);
        }
    }

    private void PrepareLevels(int segment)
    {
        int level = Header.Level;
        if (Header.Has(segment, Vp9Header.OwnLevel))
        {
            int value = Header.ValueOf(segment, Vp9Header.OwnLevel);
            level = Math.Clamp(Header.AreSegmentValuesWhole ? value : level + value, 0, 63);
        }

        int weight = Header.Level >> 5;
        for (int reference = 0; reference < 4; reference++)
        {
            for (int mode = 0; mode < 2; mode++)
            {
                int own = level;
                if (Header.HasLevelChanges)
                {
                    own += Header.ReferenceLevels[reference] << weight;
                    if (reference > 0)
                        own += Header.ModeLevels[mode] << weight;
                }

                _levels[8 * segment + 2 * reference + mode] = (byte)Math.Clamp(own, 0, 63);
            }
        }
    }
}
