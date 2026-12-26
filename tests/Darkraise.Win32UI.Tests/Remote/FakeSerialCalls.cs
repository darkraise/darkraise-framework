using Darkraise.Win32UI.Remote;
using Microsoft.Win32.SafeHandles;
using static Darkraise.Win32UI.Core.NativeMethods;

namespace Darkraise.Win32UI.Tests.Remote;

/// <summary>
/// Windows' calls for a serial port, answered over a handle that is none, one end of a pipe say. It notes each call with what it
/// was given, and the one that is told to fails.
/// </summary>
internal sealed class FakeSerialCalls(SafeFileHandle port) : ISerialCalls
{
    private readonly Lock _gate = new();
    private readonly List<string> _calls = [];
    private DCB _settings;

    /// <summary>The calls so far, each as the name of Windows' function and what it was given.</summary>
    public IReadOnlyList<string> Calls
    {
        get
        {
            lock (_gate)
            {
                return [.. _calls];
            }
        }
    }

    /// <summary>The settings of the port, at first those that the last program has left.</summary>
    public DCB Settings
    {
        get => _settings;
        init => _settings = value;
    }

    /// <summary>The name of the function that fails with <see cref="Error"/>, or null when all work.</summary>
    public string? FailingCall { get; set; }

    public int Error { get; init; }

    public int Open(string path, uint access, uint shareMode, uint disposition, uint flags, out SafeFileHandle handle)
    {
        int error = Answer(nameof(CreateFileW), $"{path} {access:X} {shareMode} {disposition} {flags:X}");
        handle = error == 0 ? port : new SafeFileHandle(INVALID_HANDLE_VALUE, ownsHandle: true);
        return error;
    }

    public int SetupComm(SafeFileHandle handle, uint receiveQueue, uint sendQueue) =>
        Answer(handle, nameof(SetupComm), $"{receiveQueue} {sendQueue}");

    public int GetCommState(SafeFileHandle handle, ref DCB settings)
    {
        int error = Answer(handle, nameof(GetCommState), $"{settings.DCBlength}");
        if (error == 0)
        {
            uint length = settings.DCBlength;
            settings = _settings;
            settings.DCBlength = length;
        }

        return error;
    }

    public int SetCommState(SafeFileHandle handle, in DCB settings)
    {
        int error = Answer(handle, nameof(SetCommState), $"{settings.DCBlength}");
        if (error == 0)
        {
            _settings = settings;
        }

        return error;
    }

    public int SetCommTimeouts(SafeFileHandle handle, in COMMTIMEOUTS timeouts) =>
        Answer(
            handle,
            nameof(SetCommTimeouts),
            $"{timeouts.ReadIntervalTimeout:X} {timeouts.ReadTotalTimeoutMultiplier:X} {timeouts.ReadTotalTimeoutConstant:X} "
                + $"{timeouts.WriteTotalTimeoutMultiplier} {timeouts.WriteTotalTimeoutConstant}"
        );

    public int ClearCommError(SafeFileHandle handle, out uint lineErrors)
    {
        lineErrors = 0;
        return Answer(handle, nameof(ClearCommError), "");
    }

    public int SetCommBreak(SafeFileHandle handle) => Answer(handle, nameof(SetCommBreak), "");

    public int ClearCommBreak(SafeFileHandle handle) => Answer(handle, nameof(ClearCommBreak), "");

    public int EscapeCommFunction(SafeFileHandle handle, uint function) =>
        Answer(handle, nameof(EscapeCommFunction), $"{function}");

    private int Answer(SafeFileHandle handle, string call, string given)
    {
        Assert.Same(port, handle);
        return Answer(call, given);
    }

    private int Answer(string call, string given)
    {
        lock (_gate)
        {
            _calls.Add($"{call} {given}".TrimEnd());
        }

        return call == FailingCall ? Error : 0;
    }
}
