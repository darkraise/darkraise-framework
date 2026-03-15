using System.Windows;
using System.Windows.Data;
using Darkraise.WpfEx.Extensions;
using Microsoft.Xaml.Behaviors;

namespace Darkraise.WpfEx.Behaviors;

/// <summary>
/// Behavior that creates a binding from a templated parent property.
/// </summary>
public class TemplateBindingBehavior : Behavior<DependencyObject>
{
    /// <summary>
    /// Gets or sets the property path on the templated parent.
    /// </summary>
    public PropertyPath? TargetTemplatePropertyPath { get; set; }

    /// <summary>
    /// Gets or sets the source property path.
    /// </summary>
    public PropertyPath? SourceProperty { get; set; }

    /// <inheritdoc />
    protected override void OnAttached()
    {
        var targetBinding = new Binding { RelativeSource = new RelativeSource(RelativeSourceMode.TemplatedParent) };
        if (TargetTemplatePropertyPath != null && TargetTemplatePropertyPath.PathParameters.Count > 1)
        {
            object[] parameters = TargetTemplatePropertyPath
                .PathParameters
                .Take(TargetTemplatePropertyPath.PathParameters.Count - 1)
                .ToArray();
            string path = string.Join(".", Enumerable.Range(0, parameters.Length).Select(x => $"({x})"));
            targetBinding.Path = new PropertyPath(path, parameters);
        }

        base.OnAttached();
        var target = targetBinding.Evaluate<DependencyObject>(this);

        if (target != null)
        {
            BindingOperations.SetBinding(
                target,
                (DependencyProperty?)TargetTemplatePropertyPath?.PathParameters.Last(),
                new Binding
                {
                    Path = SourceProperty,
                    Source = AssociatedObject,
                    Mode = BindingMode.OneWay
                }
            );
        }
    }
}
