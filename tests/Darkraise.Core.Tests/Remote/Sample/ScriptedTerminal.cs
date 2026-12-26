using System.Text;
using System.Threading.Channels;
using Darkraise.Remote;
using Darkraise.Remote.Sample;

namespace Darkraise.Tests.Remote.Sample;

// A terminal in memory, with a person at it who types what the test has told it to, each text once its cue is on the screen.
internal sealed class ScriptedTerminal(bool isInteractive = true) : ITerminal
{
    private readonly Lock _gate = new();
    private readonly StringBuilder _shown = new();
    private readonly StringBuilder _output = new();
    private readonly List<(string Cue, Action Act)> _cues = [];
    private readonly Channel<byte[]> _typed = Channel.CreateUnbounded<byte[]>();
    private readonly Channel<TerminalSize> _sizes = Channel.CreateUnbounded<TerminalSize>();
    private int _raw;
    private int _reads;
    private int _asked;
    private bool _hasOverlapped;

    public bool IsInteractive => isInteractive;

    public TerminalSize Size { get; private set; } = new(100, 40);

    public string? TerminalType { get; init; }

    // All that the person was shown, and what the shell has written.
    public string Shown => Read(_shown);

    public string Output => Read(_output);

    public bool IsRaw => Volatile.Read(ref _raw) > 0;

    // How long it takes to leave the raw mode, for a test of who waits for that.
    public TimeSpan Leaving { get; init; }

    // How often somebody has waited for a key.
    public int Reads => Volatile.Read(ref _reads);

    // How often input was dropped, which a question does before it is put.
    public int Asked => Volatile.Read(ref _asked);

    // Whether a question was put while another one still had the terminal. The first of them to end would give it back its mode, and
    // what is typed for a hidden answer would be shown.
    public bool HasOverlapped => Volatile.Read(ref _hasOverlapped);

    // Once this is on the screen, in the order of the calls, and each once.
    public ScriptedTerminal When(string cue, string typed) => When(cue, () => Type(typed));

    public ScriptedTerminal When(string cue, Action act)
    {
        lock (_gate)
        {
            _cues.Add((cue, act));
        }

        return this;
    }

    public void Type(string text) => _typed.Writer.TryWrite(Encoding.UTF8.GetBytes(text));

    // The end of a redirected input.
    public ScriptedTerminal End()
    {
        _typed.Writer.Complete();
        return this;
    }

    public void Resize(TerminalSize size)
    {
        Size = size;
        _sizes.Writer.TryWrite(size);
    }

    public IDisposable EnterRawMode(bool dropsInput)
    {
        if (dropsInput)
        {
            Interlocked.Increment(ref _asked);
            while (_typed.Reader.TryRead(out _)) { }
        }

        if (Interlocked.Increment(ref _raw) > 1)
        {
            Volatile.Write(ref _hasOverlapped, true);
        }

        return new Mode(this);
    }

    public async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _reads);
        Assert.True(!isInteractive || IsRaw, "A key was read in a mode that shows it.");
        if (!await _typed.Reader.WaitToReadAsync(cancellationToken) || !_typed.Reader.TryRead(out byte[]? typed))
        {
            return 0;
        }

        typed.CopyTo(buffer);
        return typed.Length;
    }

    public ValueTask WriteAsync(ReadOnlyMemory<byte> output, CancellationToken cancellationToken)
    {
        Add(_output, Encoding.UTF8.GetString(output.Span));
        return ValueTask.CompletedTask;
    }

    public void Show(string text) => Add(_shown, text);

    public async Task<TerminalSize> WaitForSizeAsync(TerminalSize known, CancellationToken cancellationToken)
    {
        TerminalSize size;
        do
        {
            size = await _sizes.Reader.ReadAsync(cancellationToken);
        } while (size == known);
        return size;
    }

    private string Read(StringBuilder text)
    {
        lock (_gate)
        {
            return text.ToString();
        }
    }

    private void Add(StringBuilder text, string added)
    {
        Action? act = null;
        lock (_gate)
        {
            text.Append(added);
            if (_cues.Count > 0 && added.Contains(_cues[0].Cue, StringComparison.Ordinal))
            {
                act = _cues[0].Act;
                _cues.RemoveAt(0);
            }
        }

        act?.Invoke();
    }

    private sealed class Mode(ScriptedTerminal terminal) : IDisposable
    {
        public void Dispose()
        {
            Thread.Sleep(terminal.Leaving);
            Interlocked.Decrement(ref terminal._raw);
        }
    }
}
