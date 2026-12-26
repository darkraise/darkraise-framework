using System.Security.Cryptography;

namespace Darkraise.Remote.Sample;

/// <summary>The terminal that the program was started in.</summary>
internal sealed class SystemTerminal : ITerminal, IDisposable
{
    private static readonly TerminalSize Usual = new(80, 24);
    private static readonly TimeSpan SizePause = TimeSpan.FromMilliseconds(250);

    private readonly ISystemConsole _console;
    private readonly Stream _output;

    // Nothing ends a read of the system that waits for a key. One that a cancel has left behind is therefore kept for the next
    // read, or it would swallow what is typed then.
    private readonly byte[] _typed = GC.AllocateArray<byte>(4 * 1024, pinned: true);
    private Task<int>? _reading;
    private int _start;
    private int _count;

    public SystemTerminal()
    {
        // .NET notes the mode of the terminal at the first use of its console, and puts that one back at the end of the program.
        // So this comes before any other mode.
        _ = Console.Out;
        _console = OperatingSystem.IsWindows() ? new WindowsConsole() : new UnixConsole();
        _output = Console.OpenStandardOutput();
    }

    public bool IsInteractive { get; } = !Console.IsInputRedirected;

    public TerminalSize Size
    {
        get
        {
            try
            {
                var size = new TerminalSize(Console.WindowWidth, Console.WindowHeight);
                return size is { Columns: > 0, Rows: > 0 } ? size : Usual;
            }
            catch (IOException)
            {
                // The output is redirected.
                return Usual;
            }
        }
    }

    public string? TerminalType { get; } = Environment.GetEnvironmentVariable("TERM") is { Length: > 0 } type ? type : null;

    public IDisposable EnterRawMode(bool dropsInput)
    {
        if (dropsInput)
        {
            CryptographicOperations.ZeroMemory(_typed.AsSpan(_start, _count));
            _count = 0;
        }

        _console.EnterRawMode(dropsInput);
        return new Mode(_console);
    }

    /// <summary>Puts the terminal back as it was. Any thread may call it.</summary>
    public void Restore() => _console.Restore();

    public async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken)
    {
        if (_count == 0)
        {
            _reading ??= Task.Run(() => _console.Read(_typed), CancellationToken.None);
            _count = await _reading.WaitAsync(cancellationToken);
            _reading = null;
            _start = 0;
        }

        int count = Math.Min(_count, buffer.Length);
        Span<byte> taken = _typed.AsSpan(_start, count);
        taken.CopyTo(buffer.Span);
        CryptographicOperations.ZeroMemory(taken);
        _start += count;
        _count -= count;
        return count;
    }

    public async ValueTask WriteAsync(ReadOnlyMemory<byte> output, CancellationToken cancellationToken)
    {
        await _output.WriteAsync(output, cancellationToken);
        await _output.FlushAsync(cancellationToken);
    }

    public void Show(string text) => _console.Show(text);

    // Windows has no signal for it, so both systems are asked now and then.
    public async Task<TerminalSize> WaitForSizeAsync(TerminalSize known, CancellationToken cancellationToken)
    {
        while (Size == known)
        {
            await Task.Delay(SizePause, cancellationToken);
        }

        return Size;
    }

    public void Dispose()
    {
        _console.Restore();
        _output.Dispose();
    }

    private sealed class Mode(ISystemConsole console) : IDisposable
    {
        public void Dispose() => console.Restore();
    }
}
