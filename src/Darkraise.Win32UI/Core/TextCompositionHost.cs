namespace Darkraise.Win32UI.Core;

using System.Buffers;
using System.Text;

internal sealed class TextCompositionHost(Action<TextInputEvent> publish, Action reject)
{
    private char _highSurrogate;
    private int _repetitions;
    private bool _composing;

    internal void Update(string text, int caret)
    {
        if (
            !Valid(text)
            || caret < 0
            || caret > text.Length
            || caret > 0 && caret < text.Length && char.IsLowSurrogate(text[caret])
        )
        {
            reject();
            return;
        }
        _composing = true;
        publish(new TextInputEvent(text, true, caret, null));
    }

    internal void Commit(string text)
    {
        if (!Valid(text))
        {
            Reset();
            reject();
            return;
        }
        Reset();
        if (text.Length != 0)
            publish(new TextInputEvent(text, false, text.Length, null));
    }

    internal void Character(char value, int repetitions)
    {
        if (repetitions is < 1 or > NativeInputBatch.MaximumMessages)
        {
            _highSurrogate = '\0';
            reject();
            return;
        }
        if (char.IsHighSurrogate(value))
        {
            if (_highSurrogate != '\0')
                reject();
            _highSurrogate = value;
            _repetitions = repetitions;
            return;
        }
        if (char.IsLowSurrogate(value))
        {
            if (_highSurrogate == '\0' || _repetitions != repetitions)
            {
                _highSurrogate = '\0';
                reject();
                return;
            }
            string scalar = new([_highSurrogate, value]);
            _highSurrogate = '\0';
            Commit(string.Concat(Enumerable.Repeat(scalar, repetitions)));
            return;
        }
        if (_highSurrogate != '\0')
        {
            _highSurrogate = '\0';
            reject();
        }
        Commit(new string(value, repetitions));
    }

    internal void Reset()
    {
        _highSurrogate = '\0';
        _repetitions = 0;
        if (!_composing)
            return;
        _composing = false;
        publish(new TextInputEvent("", true, 0, null));
    }

    internal static bool Valid(string text)
    {
        if (text.Length > 4096)
            return false;
        var remaining = text.AsSpan();
        while (!remaining.IsEmpty)
        {
            if (Rune.DecodeFromUtf16(remaining, out _, out int consumed) != OperationStatus.Done)
                return false;
            remaining = remaining[consumed..];
        }
        return true;
    }
}
