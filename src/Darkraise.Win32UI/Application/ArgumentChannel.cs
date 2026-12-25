namespace Darkraise.Win32UI.Application;

using System.Buffers.Binary;
using System.Diagnostics;
using System.IO.Pipes;
using System.Security.Principal;
using System.Text;

/// <summary>
/// Carries a second launch's command-line arguments to the running copy over a named pipe that only the
/// current user's processes can open. The payload is a little-endian count, then each argument as a
/// little-endian byte length and its UTF-8 bytes.
/// </summary>
internal static class ArgumentChannel
{
    internal const int MaxPayloadBytes = 1024 * 1024;

    internal static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(2);

    // A writer that connects and never closes must not hold the only listening instance hostage.
    internal static readonly TimeSpan ReadTimeout = TimeSpan.FromSeconds(5);

    // The session id keeps two users signed in to one machine from meeting on one pipe name.
    internal static string PipeName(string applicationName, int sessionId) => $"Darkraise.{applicationName}.{sessionId}.args";

    internal static string PipeNameForCurrentSession(string applicationName)
    {
        using var process = Process.GetCurrentProcess();
        return PipeName(applicationName, process.SessionId);
    }

    internal static byte[] Encode(IReadOnlyList<string> args)
    {
        ArgumentNullException.ThrowIfNull(args);
        var parts = new byte[args.Count][];
        int total = sizeof(int);
        for (int i = 0; i < args.Count; i++)
        {
            parts[i] = Encoding.UTF8.GetBytes(args[i]);
            total += sizeof(int) + parts[i].Length;
        }

        var payload = new byte[total];
        BinaryPrimitives.WriteInt32LittleEndian(payload, args.Count);
        int offset = sizeof(int);
        foreach (byte[] part in parts)
        {
            BinaryPrimitives.WriteInt32LittleEndian(payload.AsSpan(offset), part.Length);
            offset += sizeof(int);
            part.CopyTo(payload, offset);
            offset += part.Length;
        }
        return payload;
    }

    internal static bool TryDecode(ReadOnlySpan<byte> payload, out string[] args)
    {
        args = [];
        if (payload.Length < sizeof(int) || payload.Length > MaxPayloadBytes)
            return false;

        int count = BinaryPrimitives.ReadInt32LittleEndian(payload);
        if (count < 0 || count > (payload.Length - sizeof(int)) / sizeof(int))
            return false;

        var decoded = new string[count];
        int offset = sizeof(int);
        for (int i = 0; i < count; i++)
        {
            if (payload.Length - offset < sizeof(int))
                return false;
            int length = BinaryPrimitives.ReadInt32LittleEndian(payload[offset..]);
            offset += sizeof(int);
            if (length < 0 || length > payload.Length - offset)
                return false;
            decoded[i] = Encoding.UTF8.GetString(payload.Slice(offset, length));
            offset += length;
        }

        if (offset != payload.Length)
            return false;
        args = decoded;
        return true;
    }

    /// <summary>
    /// Sends <paramref name="args"/> to the running copy's listener. Synchronous on purpose: a second launch
    /// never pumps messages, so a continuation posted to its synchronization context would never run. It waits
    /// for the listener to read the payload before closing: a client that writes and closes before the server
    /// has finished accepting the connection loses its bytes (the accept fails with ERROR_NO_DATA).
    /// </summary>
    internal static bool TrySend(string pipeName, IReadOnlyList<string> args, TimeSpan timeout)
    {
        byte[] payload = Encode(args);
        try
        {
            // Not PipeOptions.CurrentUserOnly: it wants the token's owner to own the pipe, which is Administrators for an
            // elevated process, so that one would refuse the pipe of the copy the user started normally.
            using var client = new NamedPipeClientStream(".", pipeName, PipeDirection.Out);
            client.Connect((int)timeout.TotalMilliseconds);
            using (var identity = WindowsIdentity.GetCurrent())
            {
                if (!IsOurs(client.GetAccessControl().GetOwner(typeof(SecurityIdentifier)), identity.User, identity.Owner))
                    return false;
            }
            client.Write(payload);
            client.Flush();
            client.WaitForPipeDrain();
            return true;
        }
        catch (Exception ex) when (ex is TimeoutException or IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    internal static bool IsOurs(IdentityReference? pipeOwner, SecurityIdentifier? user, SecurityIdentifier? tokenOwner) =>
        pipeOwner is not null && (pipeOwner.Equals(user) || pipeOwner.Equals(tokenOwner));

    /// <summary>
    /// Accepts one connection at a time until <paramref name="cancellationToken"/> is cancelled, handing every
    /// well-formed payload to <paramref name="onPayload"/> on a pool thread. A malformed or oversized payload, or
    /// a writer that drops mid-payload, is skipped and listening continues.
    /// </summary>
    internal static async Task ListenAsync(string pipeName, Action<string[]> onPayload, CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            NamedPipeServerStream server;
            try
            {
                server = new NamedPipeServerStream(
                    pipeName,
                    PipeDirection.In,
                    NamedPipeServerStream.MaxAllowedServerInstances,
                    PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly
                );
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Another user's process holds the name; this copy cannot receive forwards.
                Debug.WriteLine($"ArgumentChannel.ListenAsync: cannot create pipe '{pipeName}', forwarding is off: {ex.Message}");
                return;
            }

            await using (server.ConfigureAwait(false))
            {
                try
                {
                    await server.WaitForConnectionAsync(cancellationToken).ConfigureAwait(false);
                    using var read = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                    read.CancelAfter(ReadTimeout);
                    byte[]? payload = await ReadBoundedAsync(server, read.Token).ConfigureAwait(false);
                    if (payload is not null && TryDecode(payload, out string[] args))
                        onPayload(args);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    return;
                }
                catch (OperationCanceledException)
                {
                    // A writer that stalled past ReadTimeout; drop it and accept the next launch.
                }
                catch (IOException)
                {
                    // A writer that disconnected mid-payload is one bad launch, not a reason to stop listening.
                }
            }
        }
    }

    private static async Task<byte[]?> ReadBoundedAsync(Stream stream, CancellationToken cancellationToken)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[4096];
        int read;
        while ((read = await stream.ReadAsync(chunk, cancellationToken).ConfigureAwait(false)) > 0)
        {
            if (buffer.Length + read > MaxPayloadBytes)
                return null;
            buffer.Write(chunk, 0, read);
        }
        return buffer.ToArray();
    }
}
