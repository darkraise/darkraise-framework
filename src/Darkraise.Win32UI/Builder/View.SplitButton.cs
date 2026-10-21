namespace Darkraise.Win32UI.Builder;

using Darkraise.Win32UI.Controls;

public static partial class View
{
    /// <summary>Creates a split button: a default action fused with a menu of alternatives.</summary>
    public static Controls.SplitButton SplitButton(string text, SplitButtonVariant variant = SplitButtonVariant.Primary) =>
        new() { Text = text, Variant = variant };
}
