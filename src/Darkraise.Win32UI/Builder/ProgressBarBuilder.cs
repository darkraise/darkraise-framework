namespace Darkraise.Win32UI.Builder;

using Darkraise.Win32UI.Controls;

public class ProgressBarBuilder : ViewBuilder<ProgressBar, ProgressBarBuilder>
{
    public ProgressBarBuilder()
        : base(new ProgressBar()) { }

    public ProgressBarBuilder Value(double v)
    {
        Control.Value = v;
        return this;
    }

    public ProgressBarBuilder Range(double min, double max)
    {
        Control.Min = min;
        Control.Max = max;
        return this;
    }

    public ProgressBarBuilder Indeterminate()
    {
        Control.IsIndeterminate = true;
        return this;
    }
}
