using Darkraise.Imaging;

namespace Darkraise.Pdf.Objects;

/// <summary>Counts bytes that are read or unpacked against a limit, for any number of threads.</summary>
internal sealed class PdfWork(long limit, string what)
{
    private long _done;

    /// <summary>What was counted so far.</summary>
    internal long Done => Interlocked.Read(ref _done);

    /// <summary>What may still be counted.</summary>
    internal long Left => Math.Max(0, limit - Done);

    internal void Charge(long bytes)
    {
        if (bytes > limit || Interlocked.Add(ref _done, bytes) > limit)
            throw new ImageLimitExceededException($"The PDF file's {what} take more than {limit} bytes.");
    }
}
