namespace Darkraise.Win32UI.Builder;

using Darkraise.Win32UI.Controls;

public static partial class View
{
    /// <summary>Creates a breadcrumb trail from labels; the last label is the current page.</summary>
    public static Controls.Breadcrumb Breadcrumb(params string[] labels) =>
        new() { Items = [.. labels.Select(label => new BreadcrumbItem(label))] };
}
