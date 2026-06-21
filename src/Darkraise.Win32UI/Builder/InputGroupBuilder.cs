namespace Darkraise.Win32UI.Builder;

using System;
using Darkraise.Win32UI.Controls;

public class InputGroupBuilder : ViewBuilder<InputGroup, InputGroupBuilder>
{
    public InputGroupBuilder()
        : base(new InputGroup()) { }

    public InputGroupBuilder Placeholder(string p)
    {
        Control.Input.Placeholder = p;
        return this;
    }

    public InputGroupBuilder Rows(int r)
    {
        Control.Input.Rows = r;
        return this;
    }

    public InputGroupBuilder AutoGrow(bool on = true)
    {
        Control.Input.AutoGrow = on;
        return this;
    }

    public InputGroupBuilder MinRows(int r)
    {
        Control.Input.MinRows = r;
        return this;
    }

    public InputGroupBuilder MaxRows(int r)
    {
        Control.Input.MaxRows = r;
        return this;
    }

    public InputGroupBuilder MaxLength(int n)
    {
        Control.Input.MaxLength = n;
        return this;
    }

    public InputGroupBuilder SubmitOnEnter(bool on = true)
    {
        Control.Input.SubmitOnEnter = on;
        return this;
    }

    public InputGroupBuilder Footer(Control footer)
    {
        Control.Footer = footer;
        return this;
    }

    public InputGroupBuilder ShowFooterDivider(bool on)
    {
        Control.ShowFooterDivider = on;
        return this;
    }

    public InputGroupBuilder OnSubmitted(Action handler)
    {
        Control.Submitted += handler;
        return this;
    }

    public InputGroupBuilder OnTextChanged(Action<string> handler)
    {
        Control.TextChanged += handler;
        return this;
    }
}
