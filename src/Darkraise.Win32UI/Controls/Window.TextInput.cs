namespace Darkraise.Win32UI.Controls;

using System.Text;
using Darkraise.Win32UI.Core;

public partial class Window
{
    private TextCompositionHost? _textComposition;
    private Control? _textCompositionTarget;
    private bool _resettingNativeInput;
    private long _nativeInputEpoch;
    private RECT _textCaret;

    public void SetTextInputCaret(Control control, int x, int y, int width, int height)
    {
        ArgumentNullException.ThrowIfNull(control);
        ArgumentOutOfRangeException.ThrowIfNegative(width);
        ArgumentOutOfRangeException.ThrowIfNegative(height);
        if (!ReferenceEquals(_inputRouter?.NativeInputTarget, control))
            return;
        _textCaret = new RECT
        {
            Left = x,
            Top = y,
            Right = checked(x + width),
            Bottom = checked(y + height),
        };
        PositionComposition();
    }

    internal void ResetNativeInput()
    {
        _nativeInputEpoch++;
        if (_resettingNativeInput)
            return;
        _resettingNativeInput = true;
        try
        {
            if (_deadKeyLayout != IntPtr.Zero)
            {
                NativeKeyboardTranslation.ClearDeadKey(_deadKeyLayout);
                _deadKeyLayout = IntPtr.Zero;
            }
            bool hadComposition = _textComposition is not null;
            _textComposition?.Reset();
            _textComposition = null;
            _textCompositionTarget = null;
            if (!hadComposition || Handle == IntPtr.Zero)
                return;
            var context = NativeMethods.ImmGetContext(Handle);
            if (context == IntPtr.Zero)
                return;
            try
            {
                NativeMethods.ImmNotifyIME(context, 0x15, 4, 0);
            }
            finally
            {
                NativeMethods.ImmReleaseContext(Handle, context);
            }
        }
        finally
        {
            _resettingNativeInput = false;
        }
    }

    private bool TryHandleNativeText(uint message, IntPtr wParam, IntPtr lParam, out IntPtr result)
    {
        result = IntPtr.Zero;
        if (message is 0x8 or 0x51 or 0x2)
        {
            ResetNativeInput();
            return false;
        }
        if (message is not (0x102 or 0x103 or 0x106 or 0x107 or 0x109 or 0x10d or 0x10e or 0x10f or 0x281 or 0x286))
            return false;
        if (_resettingNativeInput)
            return true;
        if (_inputRouter?.NativeInputTarget is not { } target)
            return false;
        if (!ReferenceEquals(target, _textCompositionTarget))
        {
            if (_textCompositionTarget is not null)
                ResetNativeInput();
            _textCompositionTarget = target;
            _textComposition = new TextCompositionHost(text => target.OnTextInput(text), target.OnNativeInputRejected);
        }
        var host = _textComposition!;
        switch (message)
        {
            case 0x103:
            case 0x107:
                return true;
            case 0x102:
            case 0x106:
            case 0x286:
                host.Character((char)wParam, Math.Max(1, (int)(lParam.ToInt64() & 65535)));
                return true;
            case 0x109:
                if (wParam == (IntPtr)0xffff)
                {
                    result = (IntPtr)1;
                    return true;
                }
                if (Rune.TryCreate((int)wParam, out var scalar))
                    host.Commit(scalar.ToString());
                else
                    target.OnNativeInputRejected();
                return true;
            case 0x10d:
                host.Update("", 0);
                PositionComposition();
                return true;
            case 0x10e:
                host.Reset();
                return true;
            case 0x10f:
                ReadComposition(host, target, (uint)lParam.ToInt64());
                return true;
            case 0x281:
                result = NativeMethods.DefWindowProcW(Handle, message, wParam, (IntPtr)(lParam.ToInt64() & ~0x80000000L));
                return true;
        }
        return false;
    }

    private unsafe void ReadComposition(TextCompositionHost host, Control target, uint flags)
    {
        var context = NativeMethods.ImmGetContext(Handle);
        if (context == IntPtr.Zero)
        {
            target.OnNativeInputRejected();
            return;
        }
        try
        {
            if ((flags & 0x800) != 0)
            {
                string? result = ReadCompositionString(context, 0x800);
                if (result is null)
                    target.OnNativeInputRejected();
                else
                    host.Commit(result);
            }
            if ((flags & (8 | 0x80)) != 0)
            {
                string? composition = ReadCompositionString(context, 8);
                int caret = NativeMethods.ImmGetCompositionStringW(context, 0x80, null, 0);
                if (composition is null || caret < 0)
                    target.OnNativeInputRejected();
                else
                    host.Update(composition, caret);
            }
            if (flags == 0)
                host.Reset();
        }
        finally
        {
            NativeMethods.ImmReleaseContext(Handle, context);
        }
    }

    private static unsafe string? ReadCompositionString(IntPtr context, uint kind)
    {
        int bytes = NativeMethods.ImmGetCompositionStringW(context, kind, null, 0);
        if (bytes < 0 || bytes > 8192 || (bytes & 1) != 0)
            return null;
        Span<char> text = stackalloc char[bytes / 2];
        fixed (char* pointer = text)
            if (NativeMethods.ImmGetCompositionStringW(context, kind, pointer, (uint)bytes) != bytes)
                return null;
        return new string(text);
    }

    private void PositionComposition()
    {
        if (Handle == IntPtr.Zero)
            return;
        var context = NativeMethods.ImmGetContext(Handle);
        if (context == IntPtr.Zero)
            return;
        try
        {
            var composition = new COMPOSITIONFORM
            {
                style = 2,
                position = new POINT { X = _textCaret.Left, Y = _textCaret.Top },
            };
            var candidate = new CANDIDATEFORM
            {
                style = 0x80,
                position = new POINT { X = _textCaret.Left, Y = _textCaret.Bottom },
                area = _textCaret,
            };
            NativeMethods.ImmSetCompositionWindow(context, in composition);
            NativeMethods.ImmSetCandidateWindow(context, in candidate);
        }
        finally
        {
            NativeMethods.ImmReleaseContext(Handle, context);
        }
    }
}
