namespace Darkraise.Win32UI.Builder;

using System;
using Darkraise.Win32UI.Controls;

/// <summary>Fluent builder for <see cref="InputGroup"/> — a multi-line input over an interactive footer.</summary>
public class InputGroupBuilder : ViewBuilder<InputGroup, InputGroupBuilder>
{
    public InputGroupBuilder()
        : base(new InputGroup()) { }

    /// <summary>Sets the placeholder shown while the input is empty.</summary>
    public InputGroupBuilder Placeholder(string p)
    {
        Control.Input.Placeholder = p;
        return this;
    }

    /// <summary>Sets the visible row count of the inner input.</summary>
    public InputGroupBuilder Rows(int r)
    {
        Control.Input.Rows = r;
        return this;
    }

    /// <summary>Grows the input height with its content.</summary>
    public InputGroupBuilder AutoGrow(bool on = true)
    {
        Control.Input.AutoGrow = on;
        return this;
    }

    /// <summary>Sets the minimum row count when auto-growing.</summary>
    public InputGroupBuilder MinRows(int r)
    {
        Control.Input.MinRows = r;
        return this;
    }

    /// <summary>Sets the maximum row count when auto-growing.</summary>
    public InputGroupBuilder MaxRows(int r)
    {
        Control.Input.MaxRows = r;
        return this;
    }

    /// <summary>Limits the number of characters that can be entered.</summary>
    public InputGroupBuilder MaxLength(int n)
    {
        Control.Input.MaxLength = n;
        return this;
    }

    /// <summary>Makes plain Enter submit (instead of Ctrl+Enter) and insert newlines with Shift+Enter.</summary>
    public InputGroupBuilder SubmitOnEnter(bool on = true)
    {
        Control.Input.SubmitOnEnter = on;
        return this;
    }

    /// <summary>Sets the footer control rendered below the input (buttons, counters, icons).</summary>
    public InputGroupBuilder Footer(Control footer)
    {
        Control.Footer = footer;
        return this;
    }

    /// <summary>Toggles the divider line between the input and the footer.</summary>
    public InputGroupBuilder ShowFooterDivider(bool on)
    {
        Control.ShowFooterDivider = on;
        return this;
    }

    /// <summary>Invokes the handler when the input is submitted.</summary>
    public InputGroupBuilder OnSubmitted(Action handler)
    {
        Control.Submitted += handler;
        return this;
    }

    /// <summary>Invokes the handler with the new text on every change.</summary>
    public InputGroupBuilder OnTextChanged(Action<string> handler)
    {
        Control.TextChanged += handler;
        return this;
    }
}
