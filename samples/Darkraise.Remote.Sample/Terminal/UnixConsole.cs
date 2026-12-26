using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Darkraise.Remote.Sample;

/// <summary>The terminal of Linux and macOS, by the calls of the C library.</summary>
internal sealed partial class UnixConsole : ISystemConsole, IDisposable
{
    private const int Input = 0;

    // TCSADRAIN and TCSAFLUSH: behind the output that is on its way, and what was typed is kept or dropped.
    private const int KeepsInput = 1;
    private const int DropsInput = 2;

    // More than struct termios has anywhere. The systems lay it out in different ways, so the C library alone looks into it.
    private const int MostState = 256;

    private readonly Lock _gate = new();

    // Not that of Console, which reads whole lines from a terminal. Without a buffer nothing is read ahead.
    private readonly FileStream _input = new(new SafeFileHandle(Input, ownsHandle: false), FileAccess.Read, bufferSize: 0);

    // The mode that the terminal had, while it is in another one.
    private byte[]? _before;

    public void EnterRawMode(bool dropsInput)
    {
        if (Console.IsInputRedirected)
        {
            return;
        }

        lock (_gate)
        {
            byte[] state = new byte[MostState];
            Require(GetState(Input, state));
            _before ??= [.. state];
            MakeRaw(state);
            Require(SetState(Input, dropsInput ? DropsInput : KeepsInput, state));
        }
    }

    public void Restore()
    {
        lock (_gate)
        {
            if (_before is { } state)
            {
                // It fails when the terminal has gone, and then there is nothing to put back.
                _ = SetState(Input, KeepsInput, state);
                _before = null;
            }
        }
    }

    public void Show(string text) => Console.Error.Write(text);

    public int Read(byte[] buffer) => _input.Read(buffer, 0, buffer.Length);

    public void Dispose()
    {
        Restore();
        _input.Dispose();
    }

    private static void Require(int result)
    {
        if (result != 0)
        {
            throw new IOException($"The terminal takes no other mode: {Marshal.GetLastPInvokeErrorMessage()}");
        }
    }

    [LibraryImport("libc", EntryPoint = "tcgetattr", SetLastError = true)]
    private static partial int GetState(int descriptor, Span<byte> state);

    [LibraryImport("libc", EntryPoint = "tcsetattr", SetLastError = true)]
    private static partial int SetState(int descriptor, int when, ReadOnlySpan<byte> state);

    [LibraryImport("libc", EntryPoint = "cfmakeraw")]
    private static partial void MakeRaw(Span<byte> state);
}
