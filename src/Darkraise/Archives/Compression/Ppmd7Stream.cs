using Darkraise.Imaging;

namespace Darkraise.Archives.Compression;

/// <summary>The output of PPMd data as 7z holds it.</summary>
internal sealed class Ppmd7Stream : DecodingStream
{
    private readonly Ppmd7Model _model;
    private readonly PpmdRange _range;
    private long _left;

    internal Ppmd7Stream(Stream input, int order, uint memory, long length, long maxMemory)
    {
        if (order is < Ppmd7Model.MinOrder or > Ppmd7Model.MaxOrder || memory < Ppmd7Model.MinMemory)
            throw new MalformedFileException("The PPMd properties are not valid.");
        CompressionLimits.Window(memory, Math.Min(maxMemory, Array.MaxLength - 64));
        _model = new Ppmd7Model(memory);
        _model.Start(order);
        _range = new PpmdRange(new ByteFeed(input), isRar: false);
        _range.Start();
        _left = length;
    }

    public override int Read(Span<byte> buffer)
    {
        int count = (int)Math.Min(buffer.Length, _left);
        for (int i = 0; i < count; i++)
        {
            int value = _model.Decode(_range);
            if (value < 0)
                throw ByteFeed.Truncated();
            buffer[i] = (byte)value;
        }

        _left -= count;
        return count;
    }
}
