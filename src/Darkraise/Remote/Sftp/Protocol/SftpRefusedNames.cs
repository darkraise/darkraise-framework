using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Darkraise.Logging;

namespace Darkraise.Remote.Sftp.Protocol;

// The names a server listed that are not handed on: those that no file can have in a listing, and in a tree those that this
// system cannot hold. A line for each would let a server fill the log, so there is one at the end, with their number and the
// first of them. One thread at a time.
[Experimental("DRREMOTE001")]
internal sealed class SftpRefusedNames
{
    public int Count { get; private set; }

    public string? First { get; private set; }

    public void Add(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        First ??= name;
        if (Count < int.MaxValue)
        {
            Count++;
        }
    }

    // `directory` is what was listed, or the root of a tree. Nothing is logged when no name was refused.
    public void Log(ISimpleLogger? logger, string directory)
    {
        if (First is null || !RemoteDiagnostics.IsEnabled(logger, LogLevel.Warning))
        {
            return;
        }

        string message = string.Create(
            CultureInfo.InvariantCulture,
            $"Names that the SFTP server listed in \"{RemoteText.EscapeShort(directory)}\" cannot be used here and were passed over:"
                + $" {Count}, the first of them \"{RemoteText.EscapeShort(First)}\"."
        );
        RemoteDiagnostics.Log(logger, LogLevel.Warning, message);
    }
}
