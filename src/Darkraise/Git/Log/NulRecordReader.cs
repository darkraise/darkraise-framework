using System.Runtime.CompilerServices;

namespace Darkraise.Git.Log;

internal static class NulRecordReader
{
    public static async IAsyncEnumerable<byte[]> ReadAsync(
        Stream stream,
        [EnumeratorCancellation] CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(stream);

        var buffer = new byte[64 * 1024];
        var pending = new MemoryStream();
        int read;
        while ((read = await stream.ReadAsync(buffer.AsMemory(), cancellationToken).ConfigureAwait(false)) > 0)
        {
            var start = 0;
            int found;
            while ((found = buffer.AsSpan(start, read - start).IndexOf((byte)0)) >= 0)
            {
                var i = start + found;
                pending.Write(buffer, start, i - start);
                start = i + 1;
                if (pending.Length == 0)
                    continue;

                yield return pending.ToArray();
                pending.SetLength(0);
            }

            pending.Write(buffer, start, read - start);
        }

        if (pending.Length > 0)
            yield return pending.ToArray();
    }
}
