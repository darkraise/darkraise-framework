namespace Darkraise.Win32UI.Mvvm;

using Darkraise.Mvvm;
using Darkraise.Win32UI.Controls;

/// <summary>
/// Built-in screen that hosts a plain <see cref="Control"/> as a navigable page, so Control-backed
/// <see cref="ShellPage"/>s flow through the same conductor lifecycle as ViewModel pages.
/// </summary>
public sealed class ShellContentPage : DarkraiseScreen
{
    public ShellContentPage(Control content, string displayName)
    {
        Content = content ?? throw new ArgumentNullException(nameof(content));
        DisplayName = displayName;
    }

    public Control Content { get; }
}

/// <summary>View for <see cref="ShellContentPage"/>; returns the hosted control. Registered explicitly
/// (its name does not fit the <c>*ViewModel</c>→<c>*View</c> convention).</summary>
public sealed class ShellContentPageView : ViewBase<ShellContentPage>
{
    protected override Control BuildView(ShellContentPage vm) => vm.Content;
}
