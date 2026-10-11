using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Threading;
using Darkraise.AutomationHelper.Models;
using Darkraise.Win32UI.Automation.Input;
using Darkraise.Win32UI.Automation.Triggers;
using Darkraise.Win32UI.Automation.Types;
using Darkraise.Win32UI.Automation.Windows;

namespace Darkraise.AutomationHelper.Services;

public sealed class InputRecordingService : IInputRecordingService
{
    // -------------------------------------------------------------------------
    // Private types
    // -------------------------------------------------------------------------

    enum RawEventType
    {
        KeyDown,
        KeyUp,
        MouseLeftDown,
        MouseLeftUp,
        MouseRightDown,
        MouseRightUp,
        MouseMiddleDown,
        MouseMiddleUp,
        MouseMove,
        MouseWheel,
    }

    readonly struct RawInputEvent
    {
        public RawEventType Type { get; init; }
        public KeyCode Key { get; init; }
        public bool IsKeyUp { get; init; }
        public AutoPoint MousePosition { get; init; }
        public int WheelDelta { get; init; }
        public DateTime Timestamp { get; init; }
    }

    // -------------------------------------------------------------------------
    // Fields
    // -------------------------------------------------------------------------

    readonly ConcurrentQueue<RawInputEvent> _queue = new();
    readonly DispatcherTimer _timer;

    LowLevelHook? _keyboardHook;
    LowLevelHook? _mouseHook;
    WinEventHook? _foregroundHook;

    RecordingOptions _options = new();

    // Text accumulation
    readonly StringBuilder _textBuffer = new();
    DateTime _lastTextTime;

    // Modifier tracking
    bool _ctrlDown;
    bool _altDown;
    bool _shiftDown;
    bool _winDown;

    // Timing
    DateTime _lastEventTime;

    // Mouse move throttle
    DateTime _lastMoveTime;

    // Mouse drag detection
    bool _leftButtonDown;
    AutoPoint _leftDownPosition;

    // Window context tracking
    nint _lastForegroundHwnd;
    nint _ownWindowHandle;

    bool _disposed;

    // -------------------------------------------------------------------------
    // IInputRecordingService
    // -------------------------------------------------------------------------

    public bool IsRecording { get; private set; }
    public bool IsPaused { get; private set; }
    public event Action<RecordedAction>? ActionRecorded;

    // -------------------------------------------------------------------------
    // Constructor
    // -------------------------------------------------------------------------

    public InputRecordingService()
    {
        _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(50) };
        _timer.Tick += OnTimerTick;
    }

    // -------------------------------------------------------------------------
    // Lifecycle
    // -------------------------------------------------------------------------

    public void Start(RecordingOptions options)
    {
        if (IsRecording)
            return;

        _options = options;
        _queue.Clear();
        _textBuffer.Clear();
        _ctrlDown = false;
        _altDown = false;
        _shiftDown = false;
        _winDown = false;
        _lastEventTime = DateTime.Now;
        _lastMoveTime = DateTime.MinValue;
        _leftButtonDown = false;
        _lastForegroundHwnd = 0;

        // Capture own window handle so we can skip context events for ourselves
        var mainWindow = Application.Current?.MainWindow;
        _ownWindowHandle = mainWindow is not null ? new System.Windows.Interop.WindowInteropHelper(mainWindow).Handle : 0;

        if (options.RecordKeys || options.TextMode)
            _keyboardHook = LowLevelHook.SetKeyboardHook(OnKeyboardHook);

        if (options.RecordMouseClicks || options.RecordMouseMovement || options.RecordMouseWheel || options.RecordMouseDrag)
            _mouseHook = LowLevelHook.SetMouseHook(OnMouseHook);

        if (options.AutoInsertWindowContext)
            _foregroundHook = WinEventHook.HookForeground(OnForegroundChanged);

        _timer.Start();
        IsRecording = true;
        IsPaused = false;
    }

    public void Pause()
    {
        if (IsRecording && !IsPaused)
            IsPaused = true;
    }

    public void Resume()
    {
        if (IsRecording && IsPaused)
        {
            _lastEventTime = DateTime.Now; // reset so we don't get a huge delay gap
            IsPaused = false;
        }
    }

    public void Stop()
    {
        if (!IsRecording)
            return;
        IsRecording = false;
        IsPaused = false;

        _timer.Stop();

        // Flush any pending text before stopping
        FlushTextBuffer();

        // Drain remaining queue events
        DrainQueue();

        _keyboardHook?.Dispose();
        _keyboardHook = null;

        _mouseHook?.Dispose();
        _mouseHook = null;

        _foregroundHook?.Dispose();
        _foregroundHook = null;
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        Stop();
        GC.SuppressFinalize(this);
    }

    // -------------------------------------------------------------------------
    // Hook callbacks — called on the hook thread, must be minimal / lock-free
    // -------------------------------------------------------------------------

    bool OnKeyboardHook(KeyboardHookData data)
    {
        if (!IsRecording || IsPaused)
            return false;

        _queue.Enqueue(
            new RawInputEvent
            {
                Type = data.IsKeyUp ? RawEventType.KeyUp : RawEventType.KeyDown,
                Key = data.Key,
                IsKeyUp = data.IsKeyUp,
                Timestamp = DateTime.Now,
            }
        );
        return false; // pass-through; never block input
    }

    bool OnMouseHook(MouseHookData data)
    {
        if (!IsRecording || IsPaused)
            return false;

        RawEventType type;
        if (data.IsLeftDown)
            type = RawEventType.MouseLeftDown;
        else if (data.IsLeftUp)
            type = RawEventType.MouseLeftUp;
        else if (data.IsRightDown)
            type = RawEventType.MouseRightDown;
        else if (data.IsRightUp)
            type = RawEventType.MouseRightUp;
        else if (data.IsMiddleDown)
            type = RawEventType.MouseMiddleDown;
        else if (data.IsMiddleUp)
            type = RawEventType.MouseMiddleUp;
        else if (data.IsMove)
            type = RawEventType.MouseMove;
        else if (data.IsWheel)
            type = RawEventType.MouseWheel;
        else
            return false;

        _queue.Enqueue(
            new RawInputEvent
            {
                Type = type,
                MousePosition = data.Position,
                WheelDelta = data.WheelDelta,
                Timestamp = DateTime.Now,
            }
        );
        return false;
    }

    // WinEventHook fires on the UI thread (WINEVENT_OUTOFCONTEXT), so no
    // queuing needed — we process directly here.
    void OnForegroundChanged(WinEventInfo args)
    {
        if (!IsRecording || IsPaused)
            return;
        if (args.Hwnd == _ownWindowHandle)
            return;
        if (args.Hwnd == _lastForegroundHwnd)
            return;

        _lastForegroundHwnd = args.Hwnd;

        var wnd = new WindowHandle(args.Hwnd);
        if (!wnd.IsAlive)
            return;

        var title = wnd.Name;
        var cls = wnd.ClassName;
        var proc = wnd.ProgramName;

        var code = $"var wnd = WindowHandle.Find(\"{Escape(title)}\", \"{Escape(cls)}\", \"{Escape(proc)}\");\nwnd.Activate();";
        var delay = ComputeDelay();

        var action = new RecordedAction
        {
            Type = RecordedActionType.WindowContext,
            Description = $"Window: {TruncateTitle(title)}",
            GeneratedCode = code,
            Timestamp = DateTime.Now,
            DelayFromPrevious = delay,
        };

        FireAction(action);
    }

    // -------------------------------------------------------------------------
    // Timer — drains the queue on the UI thread
    // -------------------------------------------------------------------------

    void OnTimerTick(object? sender, EventArgs e) => DrainQueue();

    void DrainQueue()
    {
        // Text-idle flush: if buffer has content and 300ms have passed since last char
        if (_textBuffer.Length > 0 && (DateTime.Now - _lastTextTime).TotalMilliseconds >= 300)
        {
            FlushTextBuffer();
        }

        while (_queue.TryDequeue(out var raw))
            ProcessRawEvent(raw);
    }

    // -------------------------------------------------------------------------
    // Event processing
    // -------------------------------------------------------------------------

    void ProcessRawEvent(RawInputEvent raw)
    {
        switch (raw.Type)
        {
            case RawEventType.KeyDown:
                ProcessKeyDown(raw);
                break;
            case RawEventType.KeyUp:
                ProcessKeyUp(raw);
                break;
            case RawEventType.MouseLeftDown:
                ProcessMouseButtonDown(raw, "Left");
                _leftButtonDown = true;
                _leftDownPosition = raw.MousePosition;
                break;
            case RawEventType.MouseLeftUp:
                ProcessMouseButtonUp(raw, "Left");
                _leftButtonDown = false;
                break;
            case RawEventType.MouseRightDown:
                ProcessMouseButtonDown(raw, "Right");
                break;
            case RawEventType.MouseRightUp:
                ProcessMouseButtonUp(raw, "Right");
                break;
            case RawEventType.MouseMiddleDown:
                ProcessMouseButtonDown(raw, "Middle");
                break;
            case RawEventType.MouseMiddleUp:
                ProcessMouseButtonUp(raw, "Middle");
                break;
            case RawEventType.MouseMove:
                ProcessMouseMove(raw);
                break;
            case RawEventType.MouseWheel:
                ProcessMouseWheel(raw);
                break;
        }
    }

    // -------------------------------------------------------------------------
    // Keyboard processing
    // -------------------------------------------------------------------------

    void ProcessKeyDown(RawInputEvent raw)
    {
        var key = raw.Key;

        // Update modifier state
        if (key is KeyCode.Control or KeyCode.LControl or KeyCode.RControl)
        {
            _ctrlDown = true;
            return;
        }
        if (key is KeyCode.Alt or KeyCode.LAlt or KeyCode.RAlt)
        {
            _altDown = true;
            return;
        }
        if (key is KeyCode.Shift or KeyCode.LShift or KeyCode.RShift)
        {
            _shiftDown = true;
            return;
        }
        if (key is KeyCode.LWin or KeyCode.RWin)
        {
            _winDown = true;
            return;
        }

        if (!_options.RecordKeys)
            return;

        bool anyModifier = _ctrlDown || _altDown || _winDown;

        // Text mode: accumulate printable characters
        if (_options.TextMode && !anyModifier)
        {
            var ch = KeyToChar(key, _shiftDown);
            if (ch.HasValue)
            {
                _textBuffer.Append(ch.Value);
                _lastTextTime = DateTime.Now;
                return;
            }
        }

        // Non-printable or modified key — flush pending text first
        FlushTextBuffer();

        var delay = ComputeDelay();
        var comboStr = BuildComboString(key);
        string description,
            code;

        if (anyModifier || !IsPrintable(key))
        {
            description = comboStr;
            code = $"Keyboard.Send(\"{comboStr}\");";
        }
        else
        {
            // Printable but text mode is off — still emit as a key send
            description = $"Key: {key}";
            code = $"Keyboard.Send(\"{comboStr}\");";
        }

        var action = new RecordedAction
        {
            Type = RecordedActionType.KeyPress,
            Description = description,
            GeneratedCode = code,
            Timestamp = raw.Timestamp,
            DelayFromPrevious = delay,
        };
        FireAction(action);
    }

    void ProcessKeyUp(RawInputEvent raw)
    {
        var key = raw.Key;
        if (key is KeyCode.Control or KeyCode.LControl or KeyCode.RControl)
            _ctrlDown = false;
        else if (key is KeyCode.Alt or KeyCode.LAlt or KeyCode.RAlt)
            _altDown = false;
        else if (key is KeyCode.Shift or KeyCode.LShift or KeyCode.RShift)
            _shiftDown = false;
        else if (key is KeyCode.LWin or KeyCode.RWin)
            _winDown = false;
    }

    void FlushTextBuffer()
    {
        if (_textBuffer.Length == 0)
            return;

        var text = _textBuffer.ToString();
        _textBuffer.Clear();

        var delay = ComputeDelay();
        var escaped = Escape(text);
        var action = new RecordedAction
        {
            Type = RecordedActionType.Text,
            Description = TruncateText(text),
            GeneratedCode = $"Keyboard.SendText(\"{escaped}\");",
            Timestamp = DateTime.Now,
            DelayFromPrevious = delay,
        };
        FireAction(action);
    }

    // -------------------------------------------------------------------------
    // Mouse processing
    // -------------------------------------------------------------------------

    void ProcessMouseButtonDown(RawInputEvent raw, string button)
    {
        if (!_options.RecordMouseClicks)
            return;
        // Click emitted on Up for left, Down for right/middle to match intent
    }

    void ProcessMouseButtonUp(RawInputEvent raw, string button)
    {
        // Check for drag: left button released somewhere other than where it was pressed
        if (button == "Left" && _options.RecordMouseDrag && _leftButtonDown)
        {
            var dx = Math.Abs(raw.MousePosition.X - _leftDownPosition.X);
            var dy = Math.Abs(raw.MousePosition.Y - _leftDownPosition.Y);
            if (dx > 5 || dy > 5)
            {
                FlushTextBuffer();
                var delay = ComputeDelay();
                var from = _leftDownPosition;
                var to = raw.MousePosition;
                var action = new RecordedAction
                {
                    Type = RecordedActionType.MouseDrag,
                    Description = $"Drag ({from.X},{from.Y}) -> ({to.X},{to.Y})",
                    GeneratedCode = $"Mouse.Drag({from.X}, {from.Y}, {to.X}, {to.Y});",
                    Timestamp = raw.Timestamp,
                    DelayFromPrevious = delay,
                };
                FireAction(action);
                return;
            }
        }

        if (!_options.RecordMouseClicks)
            return;

        // Flush any accumulated text before a mouse click
        FlushTextBuffer();

        var clickDelay = ComputeDelay();
        var pos = raw.MousePosition;
        var (desc, code) = BuildMouseClickCode(button, pos, clickDelay);

        var clickAction = new RecordedAction
        {
            Type = RecordedActionType.MouseClick,
            Description = desc,
            GeneratedCode = code,
            Timestamp = raw.Timestamp,
            DelayFromPrevious = clickDelay,
        };
        FireAction(clickAction);
    }

    void ProcessMouseMove(RawInputEvent raw)
    {
        if (!_options.RecordMouseMovement)
            return;

        // Throttle: max one move event per 100ms
        if ((raw.Timestamp - _lastMoveTime).TotalMilliseconds < 100)
            return;
        _lastMoveTime = raw.Timestamp;

        var delay = ComputeDelay();
        var pos = raw.MousePosition;
        var action = new RecordedAction
        {
            Type = RecordedActionType.MouseMove,
            Description = $"Move to ({pos.X}, {pos.Y})",
            GeneratedCode = $"Mouse.Move({pos.X}, {pos.Y});",
            Timestamp = raw.Timestamp,
            DelayFromPrevious = delay,
        };
        FireAction(action);
    }

    void ProcessMouseWheel(RawInputEvent raw)
    {
        if (!_options.RecordMouseWheel)
            return;

        FlushTextBuffer();
        var delay = ComputeDelay();
        var delta = raw.WheelDelta;
        var action = new RecordedAction
        {
            Type = RecordedActionType.MouseWheel,
            Description = $"Wheel {(delta > 0 ? "up" : "down")} ({delta})",
            GeneratedCode = $"Mouse.Wheel({delta});",
            Timestamp = raw.Timestamp,
            DelayFromPrevious = delay,
        };
        FireAction(action);
    }

    // -------------------------------------------------------------------------
    // Helpers
    // -------------------------------------------------------------------------

    TimeSpan ComputeDelay()
    {
        var now = DateTime.Now;
        var delay = now - _lastEventTime;
        _lastEventTime = now;
        return delay;
    }

    (string desc, string code) BuildMouseClickCode(string button, AutoPoint screenPos, TimeSpan delay)
    {
        var desc = $"{button} click at ({screenPos.X}, {screenPos.Y})";
        string code;

        switch (_options.MousePositionMode)
        {
            case MousePositionMode.Window:
            case MousePositionMode.Control:
            {
                var fgHwnd = _lastForegroundHwnd != 0 ? _lastForegroundHwnd : NativeMethods.GetForegroundWindow();
                if (fgHwnd != 0)
                {
                    var fgWnd = new WindowHandle(fgHwnd);
                    var clientPos = fgWnd.ScreenToClient(screenPos);
                    code =
                        button == "Left"
                            ? $"Mouse.Click(wnd, {clientPos.X}, {clientPos.Y});"
                            : $"Mouse.RightClick(wnd, {clientPos.X}, {clientPos.Y});";
                    desc = $"{button} click at wnd ({clientPos.X}, {clientPos.Y})";
                }
                else
                {
                    goto default;
                }
                break;
            }
            default:
            {
                code =
                    button == "Left"
                        ? $"Mouse.Click({screenPos.X}, {screenPos.Y});"
                        : $"Mouse.RightClick({screenPos.X}, {screenPos.Y});";
                break;
            }
        }

        return (desc, code);
    }

    string BuildComboString(KeyCode key)
    {
        var parts = new List<string>(4);
        if (_ctrlDown)
            parts.Add("Ctrl");
        if (_altDown)
            parts.Add("Alt");
        if (_shiftDown)
            parts.Add("Shift");
        if (_winDown)
            parts.Add("Win");
        parts.Add(KeyCodeToName(key));
        return string.Join("+", parts);
    }

    void FireAction(RecordedAction action)
    {
        _lastEventTime = DateTime.Now;
        ActionRecorded?.Invoke(action);
    }

    // -------------------------------------------------------------------------
    // Static helpers
    // -------------------------------------------------------------------------

    static string Escape(string s) =>
        s.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\r", "\\r").Replace("\n", "\\n").Replace("\t", "\\t");

    static string TruncateTitle(string title) => title.Length > 40 ? title[..37] + "..." : title;

    static string TruncateText(string text) => text.Length > 40 ? $"\"{text[..37]}...\"" : $"\"{text}\"";

    static bool IsPrintable(KeyCode key) =>
        (key >= KeyCode.A && key <= KeyCode.Z) || (key >= KeyCode.D0 && key <= KeyCode.D9) || key == KeyCode.Space;

    static char? KeyToChar(KeyCode key, bool shift) =>
        key switch
        {
            >= KeyCode.A and <= KeyCode.Z => shift ? (char)key : (char)(key + 32),
            KeyCode.D0 when !shift => '0',
            KeyCode.D1 when !shift => '1',
            KeyCode.D2 when !shift => '2',
            KeyCode.D3 when !shift => '3',
            KeyCode.D4 when !shift => '4',
            KeyCode.D5 when !shift => '5',
            KeyCode.D6 when !shift => '6',
            KeyCode.D7 when !shift => '7',
            KeyCode.D8 when !shift => '8',
            KeyCode.D9 when !shift => '9',
            KeyCode.D0 when shift => ')',
            KeyCode.D1 when shift => '!',
            KeyCode.D2 when shift => '@',
            KeyCode.D3 when shift => '#',
            KeyCode.D4 when shift => '$',
            KeyCode.D5 when shift => '%',
            KeyCode.D6 when shift => '^',
            KeyCode.D7 when shift => '&',
            KeyCode.D8 when shift => '*',
            KeyCode.D9 when shift => '(',
            KeyCode.Space => ' ',
            KeyCode.OemPeriod when !shift => '.',
            KeyCode.OemPeriod when shift => '>',
            KeyCode.OemComma when !shift => ',',
            KeyCode.OemComma when shift => '<',
            KeyCode.OemMinus when !shift => '-',
            KeyCode.OemMinus when shift => '_',
            KeyCode.OemPlus when !shift => '=',
            KeyCode.OemPlus when shift => '+',
            KeyCode.OemSemicolon when !shift => ';',
            KeyCode.OemSemicolon when shift => ':',
            KeyCode.OemQuestion when !shift => '/',
            KeyCode.OemQuestion when shift => '?',
            KeyCode.OemTilde when !shift => '`',
            KeyCode.OemTilde when shift => '~',
            KeyCode.OemOpenBrackets when !shift => '[',
            KeyCode.OemOpenBrackets when shift => '{',
            KeyCode.OemPipe when !shift => '\\',
            KeyCode.OemPipe when shift => '|',
            KeyCode.OemCloseBrackets when !shift => ']',
            KeyCode.OemCloseBrackets when shift => '}',
            KeyCode.OemQuotes when !shift => '\'',
            KeyCode.OemQuotes when shift => '"',
            KeyCode.OemBackslash when !shift => '\\',
            KeyCode.OemBackslash when shift => '|',
            _ => null,
        };

    static string KeyCodeToName(KeyCode key) =>
        key switch
        {
            KeyCode.Back => "Backspace",
            KeyCode.Tab => "Tab",
            KeyCode.Enter => "Enter",
            KeyCode.Escape => "Escape",
            KeyCode.Space => "Space",
            KeyCode.PageUp => "PageUp",
            KeyCode.PageDown => "PageDown",
            KeyCode.End => "End",
            KeyCode.Home => "Home",
            KeyCode.Left => "Left",
            KeyCode.Up => "Up",
            KeyCode.Right => "Right",
            KeyCode.Down => "Down",
            KeyCode.Insert => "Insert",
            KeyCode.Delete => "Delete",
            KeyCode.PrintScreen => "PrintScreen",
            >= KeyCode.F1 and <= KeyCode.F24 => $"F{(int)key - (int)KeyCode.F1 + 1}",
            >= KeyCode.A and <= KeyCode.Z => ((char)key).ToString(),
            >= KeyCode.D0 and <= KeyCode.D9 => ((char)key).ToString(),
            _ => key.ToString(),
        };

    // GetForegroundWindow P/Invoke (minimal, only needed for mouse position mode)
    static class NativeMethods
    {
        [DllImport("user32.dll")]
        public static extern nint GetForegroundWindow();
    }
}
