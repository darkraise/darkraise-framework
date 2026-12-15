namespace Darkraise.Win32UI.Controls;

/// <summary>Two views that look the same way: a compare view keeps a second model in step with the first.</summary>
public partial class ModelView
{
    /// <summary>
    /// Takes <paramref name="other"/>'s camera (orbit target, angles and distance). Call it from the other view's
    /// <see cref="ViewChanged"/> to keep two views linked; an unchanged camera raises nothing, so the pair settles.
    /// </summary>
    public void CopyViewFrom(ModelView other)
    {
        ArgumentNullException.ThrowIfNull(other);
        if (other._orbit != _orbit)
            ChangeView(other._orbit);
    }
}
