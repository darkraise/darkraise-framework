namespace Darkraise.Win32UI.Builder;

using Darkraise.Win32UI.Controls;

public class CircularProgressBarBuilder : ViewBuilder<CircularProgressBar, CircularProgressBarBuilder>
{
    public CircularProgressBarBuilder()
        : base(new CircularProgressBar()) { }

    public CircularProgressBarBuilder Value(double v)
    {
        Control.Value = v;
        return this;
    }

    public CircularProgressBarBuilder Range(double min, double max)
    {
        Control.Min = min;
        Control.Max = max;
        return this;
    }

    public CircularProgressBarBuilder Indeterminate(bool on = true)
    {
        Control.IsIndeterminate = on;
        return this;
    }

    public CircularProgressBarBuilder Shape(CircularProgressBar.CircularProgressShape shape)
    {
        Control.Shape = shape;
        return this;
    }

    public CircularProgressBarBuilder Variant(SemanticVariant variant)
    {
        Control.Variant = variant;
        return this;
    }

    public CircularProgressBarBuilder Size(CircularProgressBar.CircularProgressSize size)
    {
        Control.Size = size;
        return this;
    }

    public CircularProgressBarBuilder Thickness(int t)
    {
        Control.Thickness = t;
        return this;
    }

    public CircularProgressBarBuilder Label(string? text)
    {
        Control.Label = text;
        return this;
    }

    public CircularProgressBarBuilder ShowLabel(bool show)
    {
        Control.ShowLabel = show;
        return this;
    }

    public CircularProgressBarBuilder CheckmarkOnComplete(bool on)
    {
        Control.CheckmarkOnComplete = on;
        return this;
    }
}
