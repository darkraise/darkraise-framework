namespace Darkraise.Win32UI.Core;

[Flags]
public enum NativeKeyModifiers
{
    None = 0,
    Shift = 1,
    Alt = 2,
    Control = 4,
    Super = 8,
    Hyper = 16,
    Meta = 32,
    CapsLock = 64,
    NumLock = 128,
}

public readonly record struct NativeKeyEvent(
    long EventId,
    int VirtualKey,
    int ScanCode,
    int Modifiers,
    bool Extended,
    bool Release,
    bool Repeat,
    int UnshiftedScalar,
    int? ShiftedScalar,
    int? BaseLayoutScalar,
    string AssociatedText
)
{
    public bool IsDeadKey { get; init; }
    public bool IsAltGraph { get; init; }
}
