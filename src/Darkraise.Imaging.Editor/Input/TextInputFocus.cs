// src/Darkraise.Imaging.Editor/Input/TextInputFocus.cs
using Darkraise.Win32UI.Controls;

namespace Darkraise.Imaging.Editor.Input;

/// <summary>
/// Answers the question <see cref="ShortcutScope.TextEditSuppressed"/> asks: is the focused control one
/// that consumes the character a bare-letter tool chord would otherwise steal?
///
/// <para>The framework delivers <c>WM_KEYDOWN</c> to <c>Window.PreviewKeyDown</c> — where
/// <see cref="ShortcutManager"/> sits — BEFORE routing it to the focused control, and swallows the
/// paired <c>WM_CHAR</c> when a handler claims the key (<c>Darkraise.Win32UI/Core/CharSwallowLatch.cs</c>).
/// So a chord this predicate fails to suppress does not merely fire alongside the typing: it eats the
/// keystroke as well.</para>
///
/// <para>The match is by type rather than by "does this type override <c>Control.OnChar</c>", which
/// would be the drift-proof question, because that needs reflection over a runtime type and every
/// shipping assembly here builds with the AOT and trim analyzers on and warnings as errors.</para>
/// </summary>
public static class TextInputFocus
{
    /// <summary>
    /// The predicate <see cref="ShortcutManager"/> takes, over a focus source read at call time — the
    /// focused control changes constantly, so capturing one would answer for whatever had focus when
    /// the window was built.
    /// </summary>
    /// <param name="canvasIsTyping">
    /// Whether the canvas itself is consuming characters — a live text session. Separate from the
    /// focused control because the canvas is ALWAYS the focused control while someone types on it,
    /// and it is only sometimes typing: gating on focus alone would suppress every tool chord for as
    /// long as the canvas had focus, which is almost always. Null means "never", which is what held
    /// before the type tool existed.
    /// </param>
    /// <param name="focusedControl">Reads the control that has keyboard focus right now, or null when none does.</param>
    public static Func<bool> PredicateFor(Func<Control?> focusedControl, Func<bool>? canvasIsTyping = null) =>
        () => canvasIsTyping?.Invoke() == true || ConsumesTypedCharacters(focusedControl());

    /// <summary>
    /// <see cref="TextBox"/> is the whole list, and covers more than its name suggests: it is a native
    /// EDIT that takes <c>WM_CHAR</c> on its own HWND, <see cref="Textarea"/> derives from it, and every
    /// wrapper that looks like a field — <see cref="NumberInput"/>, <c>PasswordInput</c>,
    /// <c>TagsInput</c>, <c>DateInput</c> — is a Panel around one, so the inner box is what focus
    /// actually lands on.
    ///
    /// <para><see cref="ComboBox"/> is deliberately absent. It overrides <c>OnChar</c>, but only
    /// type-ahead into an open <c>Searchable</c> list consumes anything (<c>ComboBox.cs:465</c>), and
    /// every combo darkfoto builds leaves <c>Searchable</c> at its default. Add a row here — with a test
    /// that can reach it — if a searchable one ever ships.</para>
    /// </summary>
    public static bool ConsumesTypedCharacters(Control? focusedControl) => focusedControl is TextBox;
}
