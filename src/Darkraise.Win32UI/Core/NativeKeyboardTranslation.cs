using System.Buffers;
using System.Text;

namespace Darkraise.Win32UI.Core;

internal static class NativeKeyboardTranslation
{
    private static long _eventId;

    internal static long NextEventId() => Interlocked.Increment(ref _eventId);

    internal static unsafe void ClearDeadKey(IntPtr layout)
    {
        Span<byte> state = stackalloc byte[256];
        Span<char> text = stackalloc char[NativeInputBatch.MaximumMessages + 1];
        state.Clear();
        fixed (byte* statePointer = state)
        fixed (char* textPointer = text)
            for (int attempt = 0; attempt < NativeInputBatch.MaximumMessages; attempt++)
                if (NativeMethods.ToUnicodeEx(32, 0x39, statePointer, textPointer, text.Length, 0, layout) >= 0)
                    break;
    }

    internal static unsafe bool TranslateCommitted(in MSG message, NativeInputBatch batch)
    {
        Span<byte> state = stackalloc byte[256];
        Span<char> text = stackalloc char[NativeInputBatch.MaximumMessages + 1];
        fixed (byte* statePointer = state)
        fixed (char* textPointer = text)
        {
            if (!NativeMethods.GetKeyboardState(statePointer))
                return false;
            uint scan = (uint)((message.lParam.ToInt64() >> 16) & 255);
            if (message.message is 0x101 or 0x105)
                scan |= 0x8000;
            // This call owns the state transition; TranslateMessage would apply dead keys twice.
            int length = NativeMethods.ToUnicodeEx(
                (uint)message.wParam,
                scan,
                statePointer,
                textPointer,
                text.Length,
                0,
                NativeMethods.GetKeyboardLayout(0)
            );
            if (length < 0)
                batch.Append('\0', true);
            else
                for (int index = 0; index < Math.Min(length, text.Length); index++)
                    batch.Append(text[index], false);
            return length <= text.Length;
        }
    }

    internal static unsafe bool TryResolve(in MSG message, out NativeKeyEvent key)
    {
        key = default;
        Span<byte> state = stackalloc byte[256];
        fixed (byte* pointer = state)
            if (!NativeMethods.GetKeyboardState(pointer))
                return false;
        int modifiers = 0;
        if ((state[0x10] & 128) != 0)
            modifiers |= (int)NativeKeyModifiers.Shift;
        if ((state[0x12] & 128) != 0)
            modifiers |= (int)NativeKeyModifiers.Alt;
        if ((state[0x11] & 128) != 0)
            modifiers |= (int)NativeKeyModifiers.Control;
        if (((state[0x5b] | state[0x5c]) & 128) != 0)
            modifiers |= (int)NativeKeyModifiers.Super;
        if ((state[0x14] & 1) != 0)
            modifiers |= (int)NativeKeyModifiers.CapsLock;
        if ((state[0x90] & 1) != 0)
            modifiers |= (int)NativeKeyModifiers.NumLock;
        bool rightAlt = (state[0xa5] & 128) != 0;
        long flags = message.lParam.ToInt64();
        int scan = (int)((flags >> 16) & 255);
        int virtualKey = (int)message.wParam;
        var layout = NativeMethods.GetKeyboardLayout(0);
        bool altGraph =
            rightAlt
            && (modifiers & (int)NativeKeyModifiers.Control) != 0
            && HasPrintableTranslation(virtualKey, scan, state, layout);
        state[0x10] = state[0xa0] = state[0xa1] = 0;
        state[0x11] = state[0xa2] = state[0xa3] = 0;
        state[0x12] = state[0xa4] = state[0xa5] = 0;
        state[0x14] = 0;
        int unshifted = ResolveScalar(virtualKey, scan, state, layout);
        state[0x10] = state[0xa0] = 128;
        int shifted = ResolveScalar(virtualKey, scan, state, layout);
        key = new NativeKeyEvent(
            NextEventId(),
            virtualKey,
            scan,
            modifiers,
            (flags & (1L << 24)) != 0,
            message.message is 0x101 or 0x105,
            (flags & (1L << 30)) != 0,
            unshifted,
            shifted == 0 ? null : shifted,
            null,
            ""
        )
        {
            IsAltGraph = altGraph,
        };
        return true;
    }

    private static unsafe bool HasPrintableTranslation(int virtualKey, int scan, Span<byte> state, IntPtr layout)
    {
        Span<char> text = stackalloc char[16];
        int length;
        fixed (byte* statePointer = state)
        fixed (char* textPointer = text)
            length = NativeMethods.ToUnicodeEx((uint)virtualKey, (uint)scan, statePointer, textPointer, text.Length, 4, layout);
        if (length <= 0 || length > text.Length)
            return false;
        var remaining = text[..length];
        while (!remaining.IsEmpty)
        {
            if (
                Rune.DecodeFromUtf16(remaining, out var scalar, out int consumed) != OperationStatus.Done
                || scalar.Value < 32
                || scalar.Value is >= 127 and <= 159
            )
                return false;
            remaining = remaining[consumed..];
        }
        return true;
    }

    private static unsafe int ResolveScalar(int virtualKey, int scan, Span<byte> state, IntPtr layout)
    {
        Span<char> text = stackalloc char[16];
        int length;
        fixed (byte* statePointer = state)
        fixed (char* textPointer = text)
            length = NativeMethods.ToUnicodeEx((uint)virtualKey, (uint)scan, statePointer, textPointer, text.Length, 4, layout);
        if (length <= 0 || length > text.Length)
            return 0;
        return
            Rune.DecodeFromUtf16(text[..length], out var scalar, out int consumed) == OperationStatus.Done && consumed == length
            ? scalar.Value
            : 0;
    }
}
