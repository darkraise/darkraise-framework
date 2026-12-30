using Darkraise.Dialogs;
using Darkraise.Win32UI.Automation.Providers;
using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Tests.Automation.Windows;

namespace Darkraise.Win32UI.Tests.Automation.Providers;

[Collection(AutomationWindowsCollectionDefinition.Name)]
public sealed class AutomationEventTests : IDisposable
{
    const int WindowControlType = 50032;
    const int ChildrenInvalidated = 2;
    static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);

    readonly Func<bool> _listening = AutomationEvents.ClientsAreListening;
    readonly UiaTestClient _client = new();
    UiaTestWindow? _window;

    public void Dispose()
    {
        AutomationEvents.ClientsAreListening = _listening;
        _window?.Dispose();
        _client.Dispose();
    }

    sealed record Book(string Title);

    [Fact]
    public void FocusChange_RaisesEvent()
    {
        Button save = null!;
        Button cancel = null!;
        _window = new UiaTestWindow(
            "Focus probe",
            window =>
            {
                save = View.Button("Save").AutomationId("save").Width(80).Height(28).Build();
                cancel = View.Button("Cancel").AutomationId("cancel").Width(80).Height(28).Build();
                window.Add(View.Panel(save, cancel).Width(300).Height(100).Build());
            }
        );
        _client.ElementFromHandle(_window.Handle);
        // Events arrive late: the first control's is waited for, so that it is not taken for the second's.
        using var recording = _client.RecordFocusChanges();
        _window.Run(() => _window.Window.SetFocus(save));
        Assert.True(recording.WaitFor(e => Read(() => e.Sender.CurrentAutomationId) == "save", Wait));

        var raised = _window.Run(() =>
        {
            var before = AutomationEvents.RaisedCount;
            _window.Window.SetFocus(cancel);
            return AutomationEvents.RaisedCount - before;
        });

        Assert.Equal(1, raised);
        Assert.True(recording.WaitFor(e => Read(() => e.Sender.CurrentAutomationId) == "cancel", Wait));
        Thread.Sleep(200);
        // UI Automation can deliver one raised focus event twice (directly and through its own Win32 focus
        // tracking), so the client is asked only that this window's events name its two controls, the new one last.
        var ours = recording.Events.Where(e => Read(() => e.Sender.CurrentFrameworkId) == "Darkraise").ToList();
        Assert.All(ours, e => Assert.Contains(e.Sender.CurrentName, new[] { "Save", "Cancel" }));
        Assert.Equal("Cancel", ours[^1].Sender.CurrentName);
    }

    [Fact]
    public void GridSelection_StandsWhenACellReaderFails()
    {
        DataGrid books = null!;
        bool failing = false;
        _window = new UiaTestWindow(
            "Failing reader probe",
            window =>
            {
                window.Width = 400;
                window.Height = 300;
                books = new DataGrid { Width = 360, Height = 200 };
                books.Columns.Add(
                    new DataGridColumn
                    {
                        Header = "Title",
                        Flex = 1,
                        ValueGetter = row => failing ? throw new InvalidOperationException("No title.") : ((Book)row).Title,
                    }
                );
                books.ItemsSource = new[] { new Book("One"), new Book("Two") };
                window.Add(books);
            }
        );
        AutomationEvents.ClientsAreListening = () => true;

        var selected = _window.Run(() =>
        {
            _ = books.AutomationProvider;
            var reported = -1;
            books.SelectionChanged += index => reported = index;
            failing = true;
            books.SelectedIndex = 1;
            failing = false;
            return reported;
        });

        Assert.Equal(1, selected);
    }

    [Fact]
    public void StructureAndProperty_Raised()
    {
        Panel host = null!;
        Button save = null!;
        TextBox genre = null!;
        CheckBox copies = null!;
        ComboBox roots = null!;
        SegmentedControl output = null!;
        DataGrid books = null!;
        _window = new UiaTestWindow(
            "Events probe",
            window =>
            {
                window.Width = 640;
                window.Height = 640;
                save = View.Button("Save").AutomationId("save").Width(80).Height(28).Build();
                genre = new TextBox
                {
                    AutomationId = "genre",
                    Width = 200,
                    Height = 28,
                };
                copies = new CheckBox
                {
                    AutomationId = "copies",
                    Text = "Include copies",
                    Width = 160,
                    Height = 24,
                };
                roots = new ComboBox
                {
                    AutomationId = "roots",
                    Width = 200,
                    Height = 32,
                };
                roots.Items.AddRange(["All roots", "Books A"]);
                output = new SegmentedControl
                {
                    AutomationId = "output",
                    Width = 240,
                    Height = 36,
                };
                output.AddItem("Replace");
                output.AddItem("Add copy");
                books = new DataGrid
                {
                    AutomationId = "books",
                    Width = 400,
                    Height = 200,
                    RowHeight = 20,
                };
                books.Columns.Add(new DataGridColumn { Header = "Title", ValueGetter = item => ((Book)item).Title });
                books.ItemsSource = Enumerable.Range(0, 500).Select(i => new Book($"Book {i}")).ToList();
                host = View.Panel(save, genre, copies, roots, output, books).AutomationId("host").Width(600).Height(600).Build();
                window.Add(host);
            }
        );
        var root = _client.ElementFromHandle(_window.Handle);
        foreach (var id in new[] { "host", "save", "genre", "copies", "roots", "output", "books" })
            Assert.NotNull(_client.FindByAutomationId(root, id));
        Assert.NotEmpty(_client.Children(_client.FindByAutomationId(root, "output")!));
        using var recording = _client.RecordEvents(
            root,
            [UiaIds.SelectionItemElementSelectedEvent],
            [
                UiaIds.NameProperty,
                UiaIds.ValueValueProperty,
                UiaIds.ToggleStateProperty,
                UiaIds.ExpandCollapseStateProperty,
                UiaIds.IsEnabledProperty,
            ],
            structureChanges: true
        );

        _window.Run(() => host.Add(new Label { Text = "Added" }));
        Assert.True(recording.WaitFor(e => IsStructureChange(e, "host"), Wait));
        _window.Run(() => books.VerticalOffset = 2000);
        Assert.True(recording.WaitFor(e => IsStructureChange(e, "books"), Wait));

        _window.Run(() => save.AutomationName = "Save all");
        Assert.True(recording.WaitFor(e => IsProperty(e, UiaIds.NameProperty, "Save all"), Wait));
        _window.Run(() => genre.Text = "Tiểu thuyết");
        Assert.True(recording.WaitFor(e => IsProperty(e, UiaIds.ValueValueProperty, "Tiểu thuyết"), Wait));
        _window.Run(() => copies.IsChecked = true);
        Assert.True(recording.WaitFor(e => IsProperty(e, UiaIds.ToggleStateProperty, 1), Wait));
        _window.Run(() => roots.SetOpenFromAutomation(true));
        Assert.True(recording.WaitFor(e => IsProperty(e, UiaIds.ExpandCollapseStateProperty, 1), Wait));
        _window.Run(() => roots.SetOpenFromAutomation(false));
        _window.Run(() => save.Enabled = false);
        Assert.True(recording.WaitFor(e => IsProperty(e, UiaIds.IsEnabledProperty, false), Wait));
        _window.Run(() => output.SelectedIndex = 1);
        Assert.True(
            recording.WaitFor(
                e =>
                    e.Kind == UiaEventKind.Automation
                    && e.Id == UiaIds.SelectionItemElementSelectedEvent
                    && Read(() => e.Sender.CurrentName) == "Add copy",
                Wait
            )
        );
    }

    [Fact]
    public void PasswordBox_NeverReportsItsText()
    {
        TextBox secret = null!;
        _window = new UiaTestWindow(
            "Password probe",
            window =>
            {
                secret = new TextBox
                {
                    AutomationId = "secret",
                    IsPassword = true,
                    Width = 200,
                    Height = 28,
                };
                window.Add(secret);
            }
        );
        var root = _client.ElementFromHandle(_window.Handle);
        var element = _client.FindByAutomationId(root, "secret")!;
        using var recording = _client.RecordEvents(root, [], [UiaIds.ValueValueProperty]);

        _window.Run(() => secret.Text = "hunter2");
        element.SetValue("swordfish");

        Assert.Equal("swordfish", _window.Run(() => secret.Text));
        Assert.True(element.CurrentIsPassword);
        Assert.Equal("", element.Value);
        Thread.Sleep(300);
        // The native EDIT the box wraps has its own system proxy, which reports changes without the text.
        Assert.DoesNotContain(recording.Events, e => Read(() => e.Sender.CurrentFrameworkId) == "Darkraise");
        Assert.DoesNotContain(recording.Events, e => e.NewValue is "hunter2" or "swordfish");
    }

    [Fact]
    public void NoListener_NoEvents()
    {
        var asked = 0;
        Button first = null!;
        Button second = null!;
        Panel host = null!;
        _window = new UiaTestWindow(
            "Quiet probe",
            window =>
            {
                first = View.Button("First").Width(80).Height(28).Build();
                second = View.Button("Second").Width(80).Height(28).Build();
                host = View.Panel(first, second).Width(300).Height(100).Build();
                window.Add(host);
            }
        );
        AutomationEvents.ClientsAreListening = () =>
        {
            asked++;
            return false;
        };

        var (created, raised) = _window.Run(() =>
        {
            var createdBefore = AutomationProviderStats.CreatedCount;
            var raisedBefore = AutomationEvents.RaisedCount;
            _window.Window.SetFocus(first);
            _window.Window.SetFocus(second);
            host.Add(new Label { Text = "Added" });
            first.AutomationName = "Renamed";
            first.Enabled = false;
            return (AutomationProviderStats.CreatedCount - createdBefore, AutomationEvents.RaisedCount - raisedBefore);
        });

        Assert.True(asked > 0);
        Assert.Equal(0, created);
        Assert.Equal(0, raised);
    }

    [Fact]
    public void ModalDialog_WindowClose()
    {
        ModalDialog dialog = null!;
        _window = new UiaTestWindow(
            "Dialog probe",
            window =>
            {
                window.Width = 640;
                window.Height = 480;
                dialog = new ModalDialog { Title = "Rebuild the catalog", AutomationId = "rebuild" };
                dialog.Content = View.Label("The catalog will be rebuilt.").Build();
                window.Add(dialog);
            }
        );
        _window.Run(() => dialog.IsOpen = true);
        var element = _client.FindByAutomationId(_client.ElementFromHandle(_window.Handle), "rebuild")!;

        Assert.Equal(WindowControlType, element.CurrentControlType);
        Assert.Equal("Rebuild the catalog", element.CurrentName);
        Assert.True(element.IsModal);

        element.CloseWindow();

        Assert.True(SpinWait.SpinUntil(() => !_window.Run(() => dialog.IsOpen), Wait));
        Assert.Equal(DialogResult.Cancel, _window.Run(() => dialog.Result));
    }

    static bool IsStructureChange(UiaRecordedEvent recorded, string automationId) =>
        recorded.Kind == UiaEventKind.StructureChanged
        && recorded.Id == ChildrenInvalidated
        && Read(() => recorded.Sender.CurrentAutomationId) == automationId;

    // A recorded element can be gone by the time it is read.
    static string? Read(Func<string?> read)
    {
        try
        {
            return read();
        }
        catch (Exception)
        {
            return null;
        }
    }

    static bool IsProperty(UiaRecordedEvent recorded, int propertyId, object value) =>
        recorded.Kind == UiaEventKind.PropertyChanged && recorded.Id == propertyId && Equals(recorded.NewValue, value);
}
