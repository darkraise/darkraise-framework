namespace Darkraise.Win32UI.Input;

/// <summary>The effects a drag allows and a drop target accepts.</summary>
[Flags]
public enum DragEffects
{
    None = 0,
    Copy = 1,
    Move = 2,
    Link = 4,
}

/// <summary>
/// What a <c>DragSession</c> carries. <see cref="Format"/> is the consumer's own name for the payload's
/// kind (for example <c>"sourced/branch"</c>), so a target checks it before casting <see cref="Payload"/>.
/// </summary>
public sealed class DragData
{
    public DragData(string format, object payload)
    {
        ArgumentException.ThrowIfNullOrEmpty(format);
        ArgumentNullException.ThrowIfNull(payload);
        Format = format;
        Payload = payload;
    }

    public string Format { get; }

    public object Payload { get; }
}
