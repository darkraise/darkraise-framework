using Darkraise.Browser.Model;
using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;
using LPC = Darkraise.Win32UI.Controls.LayoutPrimitives;

namespace Darkraise.Browser.Views;

/// <summary>The small window that names a bookmark or removes it.</summary>
internal sealed class BookmarkEditor : IDisposable
{
    private readonly BrowserSession _session;
    private readonly Label _heading = View.Label("").FontSize(FontSize.Emphasis).Build();
    private Bookmark? _bookmark;

    public BookmarkEditor(BrowserSession session)
    {
        _session = session;
        Title = new TextBox { AutomationName = "Name", Placeholder = "Name" };
        Address = new TextBox { AutomationName = "Address", Placeholder = "Address" };
        Title.Submitted += Save;
        Address.Submitted += Save;
        var remove = new Button { Text = "Remove", Variant = ButtonVariant.Outline };
        remove.Click += Remove;
        var done = new Button { Text = "Done", Variant = ButtonVariant.Primary };
        done.Click += Save;
        var buttons = new LPC.Inline { Gap = LPC.StackGap.Sm, Justify = Darkraise.Win32UI.Layout.StackJustify.End };
        buttons.Add(remove);
        buttons.Add(done);
        var content = new LPC.StackPanel { Gap = LPC.StackGap.Md, Width = 320 };
        foreach (Control part in new Control[] { _heading, Title, Address, buttons })
            content.Add(part);
        Popover = new Popover
        {
            AttachTriggerEvents = false,
            Placement = PopoverPlacement.BottomEnd,
            Content = content,
        };
    }

    internal TextBox Title { get; }

    internal TextBox Address { get; }

    internal Popover Popover { get; }

    public void Open(Bookmark bookmark, Control at, bool isNew)
    {
        Popover.IsOpen = false;
        _bookmark = bookmark;
        _heading.Text = isNew ? "Bookmark added" : "Edit bookmark";
        Title.Text = DisplayText.Line(bookmark.Title);
        Address.Text = bookmark.Address;
        Popover.Target = at;
        Popover.IsOpen = true;
        Popover.FocusContent(Title);
        Title.SelectAll();
    }

    public void Dispose() => Popover.Dispose();

    internal void Remove()
    {
        if (_bookmark is { } bookmark)
            _session.Profile.Bookmarks.Remove(bookmark);
        Popover.IsOpen = false;
    }

    internal void Save()
    {
        if (_bookmark is not { } bookmark)
            return;
        SettingsValues settings = _session.Profile.Settings.Values;
        // What is no address, as words to search for, leaves the bookmark's own.
        bool isAddress = AddressText.Read(Address.Text, settings) is { Kind: AddressKind.Web or AddressKind.File };
        Address.HasError = !isAddress;
        if (!isAddress)
            return;
        string address = Address.Text == bookmark.Address ? bookmark.Address : AddressText.Read(Address.Text, settings)!.Address;
        string title = Title.Text == DisplayText.Line(bookmark.Title) ? bookmark.Title : Title.Text;
        if (address != bookmark.Address || title != bookmark.Title)
            _session.Profile.Bookmarks.Edit(bookmark, address, title);
        Popover.IsOpen = false;
    }
}
