using System.Windows;
using System.Windows.Input;
using Microsoft.Xaml.Behaviors;

namespace Darkraise.WpfEx.Behaviors;

/// <summary>
/// Behavior that allows dragging a window by clicking on the attached element.
/// </summary>
public class DragWindowBehavior : Behavior<FrameworkElement>
{
    /// <inheritdoc />
    protected override void OnAttached()
    {
        base.OnAttached();
        AssociatedObject.MouseDown += AssociatedObjectOnMouseDown;
    }

    /// <inheritdoc />
    protected override void OnDetaching()
    {
        base.OnDetaching();
        AssociatedObject.MouseDown -= AssociatedObjectOnMouseDown;
    }

    private void AssociatedObjectOnMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left)
        {
            Window.GetWindow(AssociatedObject)?.DragMove();
        }
    }
}
