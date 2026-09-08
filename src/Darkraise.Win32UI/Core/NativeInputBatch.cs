namespace Darkraise.Win32UI.Core;

using System.Buffers;
using System.Text;

internal sealed class NativeInputBatch(NativeKeyEvent key, int repetitions)
{
    internal const int MaximumMessages = 64;
    private readonly StringBuilder _text = new(MaximumMessages);
    private int _messages;
    private bool _dead,
        _completed;

    internal void Append(char value, bool dead)
    {
        if (++_messages > MaximumMessages || _completed)
            return;
        _dead |= dead;
        if (!dead)
            _text.Append(value);
    }

    internal bool TryComplete(out NativeKeyEvent result, out int count)
    {
        result = default;
        count = 0;
        if (_completed)
            return false;
        _completed = true;
        if (_messages > MaximumMessages || repetitions is < 1 or > MaximumMessages)
            return false;
        string text = _text.ToString();
        var remaining = text.AsSpan();
        while (!remaining.IsEmpty)
        {
            if (Rune.DecodeFromUtf16(remaining, out _, out int consumed) != OperationStatus.Done)
                return false;
            remaining = remaining[consumed..];
        }
        result = key with { AssociatedText = text, IsDeadKey = _dead && text.Length == 0 };
        count = repetitions;
        return true;
    }
}
