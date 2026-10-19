using Darkraise.Win32UI.Automation.Screen;
using Darkraise.Win32UI.Automation.Types;
using Darkraise.Win32UI.Automation.Windows;

namespace Darkraise.Win32UI.Automation.Capture;

/// <summary>What the overlay draws for a gesture, in virtual-screen pixels.</summary>
/// <param name="Highlight">Framed inside its bounds.</param>
/// <param name="Selection">Framed outside its bounds, so the selected pixels stay visible.</param>
/// <param name="Card">The info card's lines beside the cursor.</param>
/// <param name="Magnifier">Whether the card shows the magnifier above its lines.</param>
internal sealed record CaptureScene(AutoRect? Highlight, AutoRect? Selection, IReadOnlyList<string> Card, bool Magnifier)
{
    internal static readonly CaptureScene Empty = new(null, null, [], false);
}

/// <summary>A top-level window's identity, as the window picker's card and result show it.</summary>
internal readonly record struct WindowFacts(string Name, string ClassName, string ProgramName);

/// <summary>What a gesture may use: the snapshot, the hit test and a way back onto the overlay thread.</summary>
internal sealed class CaptureContext(
    ImageData snapshot,
    AutoRect screen,
    Func<AutoPoint, WindowUnder?> windowBelow,
    Func<nint, WindowFacts> describe,
    Action<Action> post
)
{
    internal const string KeyboardUnavailable = "Keyboard unavailable — double-click to confirm, right-click to cancel";

    /// <summary>The virtual screen as it was before the overlay appeared; pixel (0, 0) is <see cref="Screen"/>'s origin.</summary>
    public ImageData Snapshot => snapshot;

    /// <summary>The virtual screen's bounds, whose origin can be negative.</summary>
    public AutoRect Screen => screen;

    /// <summary>False when the overlay could not take the foreground, so no key reaches it.</summary>
    public bool KeyboardAvailable { get; set; } = true;

    public WindowUnder? WindowBelow(AutoPoint point) => windowBelow(point);

    public WindowFacts Describe(nint window) => describe(window);

    /// <summary>Runs <paramref name="action"/> on the overlay thread; callable from any thread.</summary>
    public void Post(Action action) => post(action);

    public uint PixelAt(AutoPoint point) => snapshot[point.X - screen.Left, point.Y - screen.Top];

    public IReadOnlyList<string> WithKeyboardLine(IReadOnlyList<string> card) =>
        KeyboardAvailable ? card : [.. card, KeyboardUnavailable];

    internal static WindowFacts Facts(nint window)
    {
        var handle = new WindowHandle(window);
        return new WindowFacts(handle.Name, handle.ClassName, handle.ProgramName);
    }
}

/// <summary>
/// A picker's behaviour on the overlay, free of any window: the overlay forwards the mouse and keys in virtual-screen
/// pixels on its own thread, draws <see cref="Scene"/> after each, and closes once <see cref="IsDone"/>. Esc and a
/// right-button release cancel in the overlay itself.
/// </summary>
internal abstract class CaptureGesture : IDisposable
{
    protected CaptureGesture(CaptureContext context) => Context = context;

    protected CaptureContext Context { get; }

    public bool IsDone { get; private set; }

    public Exception? Fault { get; private set; }

    public abstract CaptureScene Scene { get; }

    public virtual void Move(AutoPoint point) { }

    public virtual void LeftDown(AutoPoint point) { }

    public virtual void LeftUp(AutoPoint point) { }

    /// <summary>The second press of a double-click, which replaces its <c>WM_LBUTTONDOWN</c>.</summary>
    public virtual void DoubleClick(AutoPoint point) => LeftDown(point);

    public virtual void Key(int virtualKey, bool shift) { }

    /// <summary>Ends the gesture with <paramref name="fault"/>, unless it has already ended.</summary>
    protected void Fail(Exception fault)
    {
        if (TryFinish())
            Fault = fault;
    }

    private protected bool TryFinish()
    {
        if (IsDone)
            return false;
        IsDone = true;
        return true;
    }

    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    protected virtual void Dispose(bool disposing) { }
}

/// <summary>A gesture that ends with a <typeparamref name="T"/>.</summary>
internal abstract class CaptureGesture<T> : CaptureGesture
    where T : class
{
    protected CaptureGesture(CaptureContext context)
        : base(context) { }

    public T? Result { get; private set; }

    /// <summary>Ends the gesture with <paramref name="result"/>, unless it has already ended.</summary>
    protected void Complete(T result)
    {
        if (TryFinish())
            Result = result;
    }
}
