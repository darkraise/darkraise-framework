using System.Diagnostics.CodeAnalysis;
using Darkraise.Mvvm.Attributes;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Draml;
using Darkraise.Win32UI.Mvvm;
using Darkraise.Win32UIDramlDemo.Playground;

namespace Darkraise.Win32UIDramlDemo.ViewModels;

/// <summary>
/// Shell for the draml gallery. Every page's content is a <c>.draml</c> file parsed at runtime by
/// <see cref="DramlView.LoadFile"/>; the framework builds the sidebar/nav/titlebar around them.
/// The gallery pages are authored with literal attributes (no {Bind}/Command), so they load with a
/// null DataContext. The Playground page is code-built because it wires a live TextChanged handler.
/// </summary>
[RootViewModel]
public sealed class ShellViewModel : AppShellViewModel
{
    public ShellViewModel()
    {
        AddControlPage("buttons", "Buttons & Inputs", IconKind.SquareMousePointer, () => LoadPage("ButtonsInputs"), "Inputs");
        AddControlPage("selection", "Selection", IconKind.ListChecks, () => LoadPage("Selection"), "Inputs");
        AddControlPage("datetime", "Date & Time", IconKind.CalendarDays, () => LoadPage("DateTime"), "Inputs");
        AddControlPage("range", "Range & Rating", IconKind.SlidersHorizontal, () => LoadPage("RangeRating"), "Inputs");
        AddControlPage("data", "Data", IconKind.Table2, () => LoadPage("Data"), "Data");
        AddControlPage("menus", "Menus & Tabs", IconKind.SquareMenu, () => LoadPage("Menus"), "Navigation");
        AddControlPage("feedback", "Feedback", IconKind.Bell, () => LoadPage("Feedback"), "Feedback");
        AddControlPage("containers", "Containers", IconKind.Layers, () => LoadPage("Containers"), "Layout");
        AddControlPage("media", "Media", IconKind.Image, () => LoadPage("Media"), "Media");
        AddControlPage("layout", "Layout", IconKind.LayoutGrid, () => LoadPage("Layout"), "Layout");

        AddControlPage("playground", "Playground", IconKind.Wand2, PlaygroundPage.Build, "Tools");
    }

    private static string PagePath(string name) => Path.Combine(AppContext.BaseDirectory, "Pages", name + ".draml");

    // DramlView.LoadFile is [RequiresUnreferencedCode] because {Bind}/Command reflect over the
    // DataContext; the app roots its own assembly (TrimmerRootAssembly), so this is trim-safe here.
    [UnconditionalSuppressMessage(
        "Trimming",
        "IL2026",
        Justification = "The app roots its own assembly (TrimmerRootAssembly), preserving members draml reflects on."
    )]
    private static Control LoadPage(string name) => DramlView.LoadFile(PagePath(name), null).Root;
}
