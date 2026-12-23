using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Pixels;

namespace Darkraise.Imaging.Formats.Raw;

/// <summary>The caller's sink, which keeps what it throws apart from what a reader or a codec says of the file.</summary>
internal sealed class CallerSink(IPixelSink inner) : IFormatChoosingSink
{
    /// <summary>Whether the caller has been given a header, after which no other picture can be drawn.</summary>
    public bool HasBegun { get; private set; }

    /// <summary>What the caller's sink threw, or null.</summary>
    public Exception? Failure { get; private set; }

    public PixelFormat ChooseFormat(PixelFormat native, IReadOnlyList<PixelFormat> available)
    {
        try
        {
            return inner is IFormatChoosingSink chooser ? chooser.ChooseFormat(native, available) : native;
        }
        catch (Exception exception)
        {
            Failure = exception;
            throw;
        }
    }

    public void Begin(ImageHeader header)
    {
        HasBegun = true;
        try
        {
            inner.Begin(header);
        }
        catch (Exception exception)
        {
            Failure = exception;
            throw;
        }
    }

    public void WriteRows(int plane, int y, int rowCount, ReadOnlySpan<byte> rows, int stride)
    {
        try
        {
            inner.WriteRows(plane, y, rowCount, rows, stride);
        }
        catch (Exception exception)
        {
            Failure = exception;
            throw;
        }
    }
}
