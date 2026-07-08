namespace Darkraise.Win32UI.Builder;

using Darkraise.Win32UI.Controls;

/// <summary>Fluent builder for <see cref="Animate"/> — wraps a child in a looping animation.</summary>
public class AnimateBuilder : ViewBuilder<Animate, AnimateBuilder>
{
    public AnimateBuilder(AnimationType type, Control child)
        : base(new Animate { Type = type, Child = child }) { }

    /// <summary>Sets the duration of one animation cycle.</summary>
    public AnimateBuilder Duration(TimeSpan d)
    {
        Control.Duration = d;
        return this;
    }

    /// <summary>Starts or stops the animation.</summary>
    public AnimateBuilder IsActive(bool active)
    {
        Control.IsActive = active;
        return this;
    }
}
