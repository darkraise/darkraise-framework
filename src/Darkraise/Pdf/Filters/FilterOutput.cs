using System.Buffers;
using Darkraise.Imaging;
using Darkraise.Pdf.Objects;

namespace Darkraise.Pdf.Filters;

/// <summary>Bytes that grow up to a limit, each counted as work.</summary>
internal sealed class FilterOutput(PdfWork work, long maxBytes, CancellationToken cancellationToken)
{
    private readonly ArrayBufferWriter<byte> _bytes = new();

    internal int Length => _bytes.WrittenCount;

    internal ReadOnlyMemory<byte> ToMemory() => _bytes.WrittenMemory;

    /// <summary>Room for some bytes, which <see cref="Advance"/> then takes.</summary>
    internal Span<byte> GetSpan(int size) => _bytes.GetSpan(size)[..size];

    internal void Advance(int count)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (count > maxBytes - _bytes.WrittenCount)
            throw new ImageLimitExceededException($"The data of a stream of the PDF file has more than {maxBytes} bytes.");
        work.Charge(count);
        _bytes.Advance(count);
    }

    internal void Write(ReadOnlySpan<byte> bytes)
    {
        bytes.CopyTo(GetSpan(bytes.Length));
        Advance(bytes.Length);
    }
}
