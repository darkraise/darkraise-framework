namespace Darkraise.Win32UI.Builder;

using Darkraise.Win32UI.Controls;

/// <summary>Fluent builder for <see cref="ScrubField"/>.</summary>
public class ScrubFieldBuilder : ViewBuilder<ScrubField, ScrubFieldBuilder>
{
    public ScrubFieldBuilder(string label)
        : base(new ScrubField { Label = label }) { }

    /// <summary>Sets the bounds; the fill runs between them. Set before <see cref="Value"/>, which is clamped.</summary>
    public ScrubFieldBuilder Range(double min, double max)
    {
        Control.Min = min;
        Control.Max = max;
        return this;
    }

    /// <summary>Sets the value.</summary>
    public ScrubFieldBuilder Value(double v)
    {
        Control.Value = v;
        return this;
    }

    /// <summary>Sets the step a scrub run, an arrow key or a wheel notch moves the value by.</summary>
    public ScrubFieldBuilder Step(double s)
    {
        Control.Step1 = s;
        return this;
    }

    /// <summary>Sets the unit painted after the value.</summary>
    public ScrubFieldBuilder Unit(string u)
    {
        Control.Unit = u;
        return this;
    }

    /// <summary>Fills from this neutral value instead of from the minimum (a two-sided value).</summary>
    public ScrubFieldBuilder FillFrom(double origin)
    {
        Control.FillOrigin = origin;
        return this;
    }

    /// <summary>Reads as plain text at rest; the box appears on hover, scrub and edit.</summary>
    public ScrubFieldBuilder Plain(bool plain = true)
    {
        Control.IsPlain = plain;
        return this;
    }

    /// <summary>Sets the height step.</summary>
    public ScrubFieldBuilder Size(ScrubFieldSize size)
    {
        Control.Size = size;
        return this;
    }
}
