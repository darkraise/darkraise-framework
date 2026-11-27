using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Pixels;

namespace Darkraise.Imaging.Testing.Fuzzing;

/// <summary>
/// A sink that stores no pixels and records the first way a decoder breaks the sink contract: the order of
/// <see cref="ChooseFormat"/>, <see cref="Begin"/> and <see cref="WriteRows"/>, and each write's plane, rows,
/// stride and span. Violations are recorded, never thrown. Each message names its own rule only.
/// </summary>
public sealed class ContractSink(bool chooseBgra) : IFormatChoosingSink
{
    private int[] _next = [];

    /// <summary>The first violation's message, or null when the decoder kept the contract so far.</summary>
    public string? Violation { get; private set; }

    public bool BeginSeen { get; private set; }

    /// <summary>The header the first <see cref="Begin"/> received, or null before it.</summary>
    public ImageHeader? Header { get; private set; }

    /// <summary>The next expected row of each plane, empty before <see cref="Begin"/>.</summary>
    public IReadOnlyList<int> RowsSeen => _next;

    /// <summary>What the first <see cref="ChooseFormat"/> returned, or null when it was not asked.</summary>
    public PixelFormat? ChosenFormat { get; private set; }

    public PixelFormat ChooseFormat(PixelFormat native, IReadOnlyList<PixelFormat> available)
    {
        ArgumentNullException.ThrowIfNull(available);
        PixelFormat choice = native;
        if (chooseBgra)
        {
            foreach (PixelFormat format in available)
            {
                if (format.ChannelOrder == ChannelOrder.Bgr && format.AlphaMode != AlphaMode.None)
                {
                    choice = format;
                    break;
                }
            }
        }

        if (BeginSeen)
            Record("ChooseFormat after Begin.");
        else if (ChosenFormat is not null)
            Record("ChooseFormat twice.");
        else
        {
            ChosenFormat = choice;
            if (!available.Contains(choice))
                Record($"ChooseFormat returned format {choice}, not one of the available [{string.Join(", ", available)}].");
        }
        return choice;
    }

    public void Begin(ImageHeader header)
    {
        ArgumentNullException.ThrowIfNull(header);
        if (BeginSeen)
        {
            Record("Begin twice.");
            return;
        }

        BeginSeen = true;
        Header = header;
        _next = new int[header.Format.PlaneCount];
        if (ChosenFormat is PixelFormat chosen && header.Format != chosen)
            Record($"Begin received format {header.Format}, not the chosen {chosen}.");
    }

    public void WriteRows(int plane, int y, int rowCount, ReadOnlySpan<byte> rows, int stride)
    {
        if (Header is not ImageHeader header)
        {
            Record("WriteRows came before Begin.");
            return;
        }

        PixelFormat format = header.Format;
        if (plane < 0 || plane >= format.PlaneCount)
        {
            Record($"WriteRows to plane {plane} of a {format.PlaneCount}-plane image.");
            return;
        }
        if (y < 0)
        {
            Record($"WriteRows at negative row {y}.");
            return;
        }
        if (rowCount < 1)
        {
            Record($"WriteRows with row count {rowCount}.");
            return;
        }

        int planeHeight = format.PlaneSize(plane, header.Extent.Width, header.Extent.Height).Height;
        if ((long)y + rowCount > planeHeight)
        {
            Record($"WriteRows past the height: rows {y} to {(long)y + rowCount - 1} of {planeHeight}.");
            return;
        }

        int expected = _next[plane];
        if (y > expected)
        {
            Record($"WriteRows left a gap: started at {y} where {expected} was due.");
            return;
        }
        if (y < expected)
        {
            Record($"WriteRows would repeat: started at {y} where {expected} was due.");
            return;
        }

        int rowBytes = format.MinStride(plane, header.Extent.Width);
        if (stride < rowBytes)
        {
            Record($"WriteRows stride {stride} is below the {rowBytes} bytes of one row.");
            return;
        }
        if (rows.Length < ((long)(rowCount - 1) * stride) + rowBytes)
        {
            Record($"WriteRows span of {rows.Length} bytes is too short for {rowCount} rows {stride} bytes apart.");
            return;
        }

        _next[plane] = y + rowCount;
    }

    private void Record(string message) => Violation ??= message;
}
