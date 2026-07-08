namespace Darkraise.Win32UI.Builder;

using Darkraise.Win32UI.Controls;

/// <summary>Fluent builder for <see cref="ProgressBar"/>.</summary>
public class ProgressBarBuilder : ViewBuilder<ProgressBar, ProgressBarBuilder>
{
    public ProgressBarBuilder()
        : base(new ProgressBar()) { }

    /// <summary>Sets the current progress value.</summary>
    public ProgressBarBuilder Value(double v)
    {
        Control.Value = v;
        return this;
    }

    /// <summary>Sets the minimum and maximum of the value range.</summary>
    public ProgressBarBuilder Range(double min, double max)
    {
        Control.Min = min;
        Control.Max = max;
        return this;
    }

    /// <summary>Switches to an indeterminate sweeping animation.</summary>
    public ProgressBarBuilder Indeterminate()
    {
        Control.IsIndeterminate = true;
        return this;
    }
}
