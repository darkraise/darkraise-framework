using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Darkraise.Remote.Ssh.Transport;

namespace Darkraise.Remote.Testing;

// The payloads that the client of a scripted server sent, by their number and in their order, each handed out once.
// CHANNEL_WINDOW_ADJUST, CHANNEL_DATA and CHANNEL_EXTENDED_DATA are kept in one array, whose size bounds what a transfer of
// any length leaves here, and an echo allocates nothing for them. When it is full, a later one is kept only for a test that
// waits for it by then.
[Experimental("DRREMOTE001")]
internal sealed class PeerJournal
{
    private const int DataSize = 64 * 1024;

    private readonly Lock _gate = new();
    private readonly Dictionary<byte, Queue<byte[]>> _payloads = [];
    private readonly Dictionary<byte, Queue<TaskCompletionSource<byte[]>>> _waiting = [];

    // Each payload behind its length, how far the array is full, and where the search for each of the three numbers goes on.
    private byte[]? _data;
    private int _dataEnd;
    private readonly int[] _dataStart = new int[3];
    private bool _dataWasLost;

    private bool _hasEnded;
    private Exception? _error;

    public void Add(ReadOnlySpan<byte> payload)
    {
        byte number = payload[0];
        lock (_gate)
        {
            if (_waiting.TryGetValue(number, out Queue<TaskCompletionSource<byte[]>>? waiting))
            {
                // One whose token was cancelled takes nothing.
                while (waiting.TryDequeue(out TaskCompletionSource<byte[]>? waiter))
                {
                    if (waiter.TrySetResult(payload.ToArray()))
                    {
                        return;
                    }
                }
            }

            if (IsData(number))
            {
                AddData(payload);
                return;
            }

            if (!_payloads.TryGetValue(number, out Queue<byte[]>? payloads))
            {
                payloads = new Queue<byte[]>();
                _payloads.Add(number, payloads);
            }

            payloads.Enqueue(payload.ToArray());
        }
    }

    public async Task<byte[]> NextAsync(byte number, CancellationToken cancellationToken)
    {
        TaskCompletionSource<byte[]> waiter;
        lock (_gate)
        {
            if ((IsData(number) ? TakeData(number) : Take(number)) is { } payload)
            {
                return payload;
            }

            if (_hasEnded)
            {
                throw Ended(number);
            }

            waiter = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
            if (!_waiting.TryGetValue(number, out Queue<TaskCompletionSource<byte[]>>? waiting))
            {
                waiting = new Queue<TaskCompletionSource<byte[]>>();
                _waiting.Add(number, waiting);
            }

            waiting.Enqueue(waiter);
        }

        using CancellationTokenRegistration registration = cancellationToken.UnsafeRegister(
            static (state, token) => ((TaskCompletionSource<byte[]>)state!).TrySetCanceled(token),
            waiter
        );
        return await waiter.Task.ConfigureAwait(false);
    }

    // The client says nothing more: whoever waits for a payload, now or later, learns that none comes, and why.
    public void End(Exception? error)
    {
        lock (_gate)
        {
            _hasEnded = true;
            _error = error;
            foreach ((byte number, Queue<TaskCompletionSource<byte[]>> waiting) in _waiting)
            {
                while (waiting.TryDequeue(out TaskCompletionSource<byte[]>? waiter))
                {
                    waiter.TrySetException(Ended(number));
                }
            }
        }
    }

    private static bool IsData(byte number) => number is >= SshMessage.ChannelWindowAdjust and <= SshMessage.ChannelExtendedData;

    private EndOfStreamException Ended(byte number) =>
        new(
            string.Create(
                CultureInfo.InvariantCulture,
                $"The connection has ended, and the client sent no further message {number}."
            ),
            _error
        );

    private byte[]? Take(byte number) =>
        _payloads.TryGetValue(number, out Queue<byte[]>? payloads) && payloads.TryDequeue(out byte[]? payload) ? payload : null;

    private void AddData(ReadOnlySpan<byte> payload)
    {
        _data ??= new byte[DataSize];
        if (_dataWasLost || payload.Length > DataSize - _dataEnd - sizeof(int))
        {
            _dataWasLost = true;
            return;
        }

        BinaryPrimitives.WriteInt32LittleEndian(_data.AsSpan(_dataEnd), payload.Length);
        payload.CopyTo(_data.AsSpan(_dataEnd + sizeof(int)));
        _dataEnd += sizeof(int) + payload.Length;
    }

    private byte[]? TakeData(byte number)
    {
        ref int start = ref _dataStart[number - SshMessage.ChannelWindowAdjust];
        while (start < _dataEnd)
        {
            int length = BinaryPrimitives.ReadInt32LittleEndian(_data.AsSpan(start));
            ReadOnlySpan<byte> payload = _data.AsSpan(start + sizeof(int), length);
            start += sizeof(int) + length;
            if (payload[0] == number)
            {
                return payload.ToArray();
            }
        }

        if (_dataWasLost)
        {
            throw new InvalidOperationException(
                "Of the client's data messages only the first 64 KiB are kept, and those are gone."
            );
        }

        return null;
    }
}
