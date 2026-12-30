using System.Runtime.InteropServices;
using System.Text;

namespace Darkraise.Remote.Sample;

/// <summary>The console of Windows, whose keys arrive as the sequences of a terminal in raw mode.</summary>
internal sealed partial class WindowsConsole : ISystemConsole, IDisposable
{
    private const int InputHandle = -10;
    private const int OutputHandle = -11;
    private const int ErrorHandle = -12;

    // ENABLE_PROCESSED_INPUT, ENABLE_LINE_INPUT and ENABLE_ECHO_INPUT, which make Ctrl+C a signal, wait for Enter and echo.
    private const uint Cooked = 0x1 | 0x2 | 0x4;
    private const uint VirtualTerminalInput = 0x200;

    // ENABLE_PROCESSED_OUTPUT, ENABLE_VIRTUAL_TERMINAL_PROCESSING and DISABLE_NEWLINE_AUTO_RETURN.
    private const uint TerminalOutput = 0x1 | 0x4 | 0x8;

    private const uint Utf8 = 65001;

    private readonly Lock _gate = new();
    private readonly nint _input = GetStdHandle(InputHandle);
    private readonly nint _output = GetStdHandle(OutputHandle);
    private readonly nint _error = GetStdHandle(ErrorHandle);
    private readonly Stream _redirected = Console.OpenStandardInput();
    private readonly Encoder _encoder = Encoding.UTF8.GetEncoder();

    // What the console had, while it is in another mode. Null for a side that is redirected.
    private (uint? Input, uint? Output, uint CodePage)? _before;

    public void EnterRawMode(bool dropsInput)
    {
        lock (_gate)
        {
            uint? input = GetConsoleMode(_input, out uint inputMode) ? inputMode : null;
            uint? output = GetConsoleMode(_output, out uint outputMode) ? outputMode : null;
            _before ??= (input, output, GetConsoleOutputCP());
            if (output is { } shown)
            {
                Require(SetConsoleMode(_output, shown | TerminalOutput));
                Require(SetConsoleOutputCP(Utf8));
            }

            if (input is { } typed)
            {
                Require(SetConsoleMode(_input, (typed & ~Cooked) | VirtualTerminalInput));
                if (dropsInput)
                {
                    Require(FlushConsoleInputBuffer(_input));
                }
            }
        }
    }

    public void Restore()
    {
        lock (_gate)
        {
            if (_before is not { } before)
            {
                return;
            }

            // They fail when the console has gone, and then there is nothing to put back.
            if (before.Input is { } input)
            {
                _ = SetConsoleMode(_input, input);
            }

            if (before.Output is { } output)
            {
                _ = SetConsoleMode(_output, output);
                _ = SetConsoleOutputCP(before.CodePage);
            }

            _before = null;
        }
    }

    // WriteConsoleW takes characters. .NET writes bytes in the code page that the console had at first, and the raw mode sets
    // another one, so a name with an umlaut would come out wrong.
    public void Show(string text)
    {
        if (!GetConsoleMode(_error, out _))
        {
            Console.Error.Write(text);
            return;
        }

        ReadOnlySpan<char> left = text;
        while (!left.IsEmpty)
        {
            Require(WriteConsole(_error, left, (uint)left.Length, out uint written, 0));
            left = left[(int)written..];
        }
    }

    // ReadConsoleW, because ReadFile gives the console's bytes in a code page that has not every character.
    public int Read(byte[] buffer)
    {
        if (Console.IsInputRedirected)
        {
            return _redirected.Read(buffer, 0, buffer.Length);
        }

        // At most three bytes for each. A character of two halves may come in two reads, and the first gives no byte yet.
        char[] typed = new char[buffer.Length / 3];
        int count = 0;
        while (count == 0)
        {
            Require(ReadConsole(_input, typed, (uint)typed.Length, out uint read, 0));
            count = _encoder.GetBytes(typed.AsSpan(0, (int)read), buffer, flush: false);
        }

        Array.Clear(typed);
        return count;
    }

    public void Dispose()
    {
        Restore();
        _redirected.Dispose();
    }

    private static void Require(bool isDone)
    {
        if (!isDone)
        {
            throw new IOException($"The console refused: {Marshal.GetLastPInvokeErrorMessage()}");
        }
    }

    [LibraryImport("kernel32")]
    private static partial nint GetStdHandle(int which);

    [LibraryImport("kernel32", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetConsoleMode(nint handle, out uint mode);

    [LibraryImport("kernel32", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetConsoleMode(nint handle, uint mode);

    [LibraryImport("kernel32")]
    private static partial uint GetConsoleOutputCP();

    [LibraryImport("kernel32", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetConsoleOutputCP(uint codePage);

    [LibraryImport("kernel32", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool FlushConsoleInputBuffer(nint handle);

    [LibraryImport("kernel32", EntryPoint = "WriteConsoleW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool WriteConsole(nint handle, ReadOnlySpan<char> text, uint length, out uint written, nint reserved);

    [LibraryImport("kernel32", EntryPoint = "ReadConsoleW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ReadConsole(nint handle, Span<char> buffer, uint length, out uint read, nint control);
}
