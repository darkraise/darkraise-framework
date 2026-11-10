using Darkraise.Imaging.Color;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Editor.Mvvm;
using Darkraise.Imaging.Primitives;
using Darkraise.Win32UI.Controls;

namespace Darkraise.Imaging.Editor;

public sealed record DocumentStatus(SizeI Size, ColorDepth Depth, ColorProfileId Profile);

/// <summary>
/// What the editor has to say on a host's status line: its message, the canvas zoom, the active
/// document's summary (editor spec §3.2, §10.7), and the active tool's hint for the modifier keys held now
/// (redesign spec §5.5). Every write raises its property, even an unchanged one: a host mirrors these writes in
/// order into a line it also writes itself, so an editor message repeated after one of the host's must still
/// reach that line.
/// </summary>
/// <param name="post">Where the clear lands: the UI thread. Null runs it inline.</param>
/// <param name="delay">The clock a message's lifetime runs on. Null is <see cref="Task.Delay(TimeSpan, CancellationToken)"/>.</param>
public sealed class EditorStatus(Action<Action>? post = null, Func<TimeSpan, CancellationToken, Task>? delay = null)
    : ObservableObject,
        IDisposable
{
    /// <summary>How long a refusal or a warning stays on the line before it returns to <see cref="StatusBar.RestingMessage"/> (spec §3.1).</summary>
    public static readonly TimeSpan MessageLifetime = TimeSpan.FromMilliseconds(4000);

    private readonly Action<Action> _post = post ?? (action => action());
    private readonly Func<TimeSpan, CancellationToken, Task> _delay = delay ?? Task.Delay;
    private CancellationTokenSource? _clear;
    private bool _transient;
    private string _message = "";
    private double _zoomPercent = 100;
    private DocumentStatus? _document;
    private string _hint = "";
    private KeyModifiers _modifiers;

    public string Message
    {
        get => _message;
        set
        {
            _message = value ?? "";
            _transient = false;
            CancelClear();
            Raise();
        }
    }

    /// <summary>
    /// Shows a refusal or a warning, which returns to <see cref="StatusBar.RestingMessage"/> after
    /// <see cref="MessageLifetime"/> or at the next command or tool change (spec §3.1). Progress text is written
    /// through <see cref="Message"/> instead, and stays.
    /// </summary>
    public void Say(string message)
    {
        Message = message;
        if (_message.Length == 0 || _message == StatusBar.RestingMessage)
            return;
        _transient = true;
        _clear = new CancellationTokenSource();
        _ = ClearAfterAsync(_message, _clear.Token);
    }

    /// <summary>Puts a refusal or a warning back to rest now; standing text is left alone.</summary>
    public void ClearMessage()
    {
        if (_transient)
            Message = StatusBar.RestingMessage;
    }

    /// <summary>Stops a pending return to rest; the line keeps whatever it shows.</summary>
    public void Dispose() => CancelClear();

    private void CancelClear()
    {
        _clear?.Cancel();
        _clear?.Dispose();
        _clear = null;
    }

    private async Task ClearAfterAsync(string message, CancellationToken ct)
    {
        try
        {
            await _delay(MessageLifetime, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        _post(() =>
        {
            if (!ct.IsCancellationRequested && _transient && _message == message)
                Message = StatusBar.RestingMessage;
        });
    }

    public double ZoomPercent
    {
        get => _zoomPercent;
        set
        {
            _zoomPercent = value;
            Raise();
        }
    }

    public DocumentStatus? Document
    {
        get => _document;
        set
        {
            _document = value;
            Raise();
        }
    }

    /// <summary>What the next press or drag on the canvas does with <see cref="Modifiers"/> held. Empty when the
    /// driving tool has nothing to say.</summary>
    public string Hint
    {
        get => _hint;
        set
        {
            _hint = value ?? "";
            Raise();
        }
    }

    /// <summary>The Shift, Ctrl and Alt keys held at the last input the canvas saw.</summary>
    public KeyModifiers Modifiers
    {
        get => _modifiers;
        set
        {
            _modifiers = value;
            Raise();
        }
    }
}
