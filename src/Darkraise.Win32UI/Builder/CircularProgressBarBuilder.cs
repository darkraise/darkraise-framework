namespace Darkraise.Win32UI.Builder;

using Darkraise.Win32UI.Controls;

/// <summary>Fluent builder for <see cref="CircularProgressBar"/>.</summary>
public class CircularProgressBarBuilder : ViewBuilder<CircularProgressBar, CircularProgressBarBuilder>
{
    public CircularProgressBarBuilder()
        : base(new CircularProgressBar()) { }

    /// <summary>Sets the current progress value.</summary>
    public CircularProgressBarBuilder Value(double v)
    {
        Control.Value = v;
        return this;
    }

    /// <summary>Sets the minimum and maximum of the value range.</summary>
    public CircularProgressBarBuilder Range(double min, double max)
    {
        Control.Min = min;
        Control.Max = max;
        return this;
    }

    /// <summary>Switches to an indeterminate spinning arc.</summary>
    public CircularProgressBarBuilder Indeterminate(bool on = true)
    {
        Control.IsIndeterminate = on;
        return this;
    }

    /// <summary>Sets the shape: full ring or 270-degree gauge.</summary>
    public CircularProgressBarBuilder Shape(CircularProgressBar.CircularProgressShape shape)
    {
        Control.Shape = shape;
        return this;
    }

    /// <summary>Sets the semantic accent color.</summary>
    public CircularProgressBarBuilder Variant(SemanticVariant variant)
    {
        Control.Variant = variant;
        return this;
    }

    /// <summary>Sets the size preset.</summary>
    public CircularProgressBarBuilder Size(CircularProgressBar.CircularProgressSize size)
    {
        Control.Size = size;
        return this;
    }

    /// <summary>Sets the arc stroke thickness in pixels.</summary>
    public CircularProgressBarBuilder Thickness(int t)
    {
        Control.Thickness = t;
        return this;
    }

    /// <summary>Sets a custom center label (null shows the percentage).</summary>
    public CircularProgressBarBuilder Label(string? text)
    {
        Control.Label = text;
        return this;
    }

    /// <summary>Toggles the center label.</summary>
    public CircularProgressBarBuilder ShowLabel(bool show)
    {
        Control.ShowLabel = show;
        return this;
    }

    /// <summary>Shows a checkmark instead of the label when progress reaches 100%.</summary>
    public CircularProgressBarBuilder CheckmarkOnComplete(bool on)
    {
        Control.CheckmarkOnComplete = on;
        return this;
    }
}
