namespace Darkraise.Git.Objects;

internal static class InflateBuffer
{
    internal const int SinglePassLimit = 16 * 1024 * 1024;
    private const int ScratchLength = 81920;

    // The size comes from an untrusted header. Up to SinglePassLimit it is allocated directly. Above it, a counting
    // pass over source proves the data really holds that many bytes before the exact buffer is allocated and filled
    // from reopen, a fresh stream positioned where source started: a corrupt size allocates nothing large, and a
    // valid object peaks at its own size.
    public static byte[] Read(Stream source, int size, Func<Stream> reopen, string subject)
    {
        if (size <= SinglePassLimit)
            return Fill(source, size, subject);

        var count = CountUpTo(source, size + 1L);
        if (count != size)
            throw Mismatch(count < size, subject);
        using var again = reopen();
        return Fill(again, size, subject);
    }

    private static byte[] Fill(Stream source, int size, string subject)
    {
        var buffer = new byte[size];
        if (source.ReadAtLeast(buffer, size, throwOnEndOfStream: false) < size)
            throw Mismatch(shorter: true, subject);
        if (source.ReadByte() != -1)
            throw Mismatch(shorter: false, subject);
        return buffer;
    }

    private static long CountUpTo(Stream source, long limit)
    {
        var scratch = new byte[ScratchLength];
        long count = 0;
        while (count < limit)
        {
            var read = source.Read(scratch);
            if (read == 0)
                break;
            count += read;
        }
        return count;
    }

    private static InvalidDataException Mismatch(bool shorter, string subject) =>
        new($"{subject} is {(shorter ? "shorter" : "longer")} than its header says.");
}
