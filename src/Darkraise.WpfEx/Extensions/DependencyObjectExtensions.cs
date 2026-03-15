using System.Windows;
using System.Windows.Media;

namespace Darkraise.WpfEx.Extensions;

/// <summary>
/// Extension methods for DependencyObject to navigate the visual tree.
/// </summary>
public static class DependencyObjectExtensions
{
    /// <summary>
    /// Finds the first parent of the specified type in the visual tree.
    /// </summary>
    /// <typeparam name="T">The parent type to find.</typeparam>
    /// <param name="child">The child element to search from.</param>
    /// <returns>The found parent or null if not found.</returns>
    public static T? FindParent<T>(this DependencyObject child)
        where T : DependencyObject
    {
        if (child == null)
        {
            return null;
        }

        var currentParent = VisualTreeHelper.GetParent(child);

        do
        {
            if (currentParent is T foundParent)
            {
                return foundParent;
            }

            currentParent = VisualTreeHelper.GetParent(currentParent);
        } while (currentParent != null);

        return null;
    }

    /// <summary>
    /// Finds a parent of the specified type with the given name in the visual tree.
    /// </summary>
    /// <typeparam name="T">The parent type to find.</typeparam>
    /// <param name="child">The child element to search from.</param>
    /// <param name="parentName">The name of the parent element to find.</param>
    /// <returns>The found parent or null if not found.</returns>
    public static T? FindParent<T>(this DependencyObject child, string parentName)
        where T : DependencyObject
    {
        if (child == null)
        {
            return null;
        }

        T? foundParent = null;
        var currentParent = VisualTreeHelper.GetParent(child);

        do
        {
            var frameworkElement = currentParent as FrameworkElement;
            if (frameworkElement?.Name == parentName && frameworkElement is T)
            {
                foundParent = (T)currentParent;
                break;
            }

            currentParent = VisualTreeHelper.GetParent(currentParent);
        } while (currentParent != null);

        return foundParent;
    }
}
