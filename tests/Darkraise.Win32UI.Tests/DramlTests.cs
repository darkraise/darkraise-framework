namespace Darkraise.Win32UI.Tests;

using System.ComponentModel;
using System.Runtime.CompilerServices;
using Darkraise.Mvvm;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.LayoutPrimitives;
using Darkraise.Win32UI.Controls.Tabs;
using Darkraise.Win32UI.Draml;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using StackPanel = Darkraise.Win32UI.Controls.LayoutPrimitives.StackPanel;

[Collection("ThemeManager")]
public class DramlTests
{
    public DramlTests() => ThemeManager.Initialize();

    private sealed class FormViewModel : INotifyPropertyChanged
    {
        private string _userName = "";
        private bool _remember;
        public int Executions;

        public string UserName
        {
            get => _userName;
            set
            {
                _userName = value;
                OnPropertyChanged();
            }
        }

        public bool Remember
        {
            get => _remember;
            set
            {
                _remember = value;
                OnPropertyChanged();
            }
        }

        private RelayCommand? _signIn;
        public RelayCommand SignInCommand => _signIn ??= new RelayCommand(() => Executions++, () => CanSignIn);

        public bool CanSignIn { get; set; } = true;

        public event PropertyChangedEventHandler? PropertyChanged;

        private void OnPropertyChanged([CallerMemberName] string? name = null) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    // ── Composition ──

    [Fact]
    public void Parse_MinimalView_ReturnsRootControl()
    {
        var view = DramlView.Parse("""<View><Label Text="Hi" /></View>""");

        var label = Assert.IsType<Label>(view.Root);
        Assert.Equal("Hi", label.Text);
    }

    [Fact]
    public void Parse_NestedContainers_ComposeChildren()
    {
        var view = DramlView.Parse(
            """
            <View>
              <Stack Gap="Sm">
                <Label Text="a" />
                <Inline>
                  <Button Text="OK" />
                  <Button Text="Cancel" />
                </Inline>
              </Stack>
            </View>
            """
        );

        var stack = Assert.IsType<StackPanel>(view.Root);
        Assert.Equal(2, stack.Children.Count);
        var inline = Assert.IsType<Inline>(stack.Children[1]);
        Assert.Equal(2, inline.Children.Count);
        Assert.Equal("OK", Assert.IsType<Button>(inline.Children[0]).Text);
    }

    [Fact]
    public void Parse_TypedAttributes_ConvertAndApply()
    {
        var view = DramlView.Parse(
            """<View><Button Text="Go" Width="120" Height="36" Enabled="false" Variant="Primary" /></View>"""
        );

        var button = Assert.IsType<Button>(view.Root);
        Assert.Equal(120, button.Width);
        Assert.Equal(36, button.Height);
        Assert.False(button.Enabled);
        Assert.Equal(ButtonVariant.Primary, button.Variant);
    }

    [Fact]
    public void Parse_MarginShorthand_AllForms()
    {
        Assert.Equal(new Margin(8, 8, 8, 8), DramlView.Parse("""<View><Panel Margin="8" /></View>""").Root.Margin);
        Assert.Equal(new Margin(8, 4, 8, 4), DramlView.Parse("""<View><Panel Margin="8,4" /></View>""").Root.Margin);
        Assert.Equal(new Margin(1, 2, 3, 4), DramlView.Parse("""<View><Panel Margin="1,2,3,4" /></View>""").Root.Margin);
    }

    [Fact]
    public void Parse_DoubleAttribute_InvariantCulture()
    {
        var view = DramlView.Parse("""<View><Slider Value="0.5" /></View>""");

        Assert.Equal(0.5, Assert.IsType<Slider>(view.Root).Value);
    }

    [Fact]
    public void Parse_ColorAndCornerRadius_CommonAttributes()
    {
        var view = DramlView.Parse("""<View><Panel BorderColor="#FF8800" CornerRadius="6" /></View>""");

        Assert.Equal(new Darkraise.Win32UI.Graphics.Color(255, 136, 0), view.Root.BorderColor);
        Assert.Equal(6, view.Root.CornerRadius);
    }

    [Fact]
    public void Parse_ColorForms_ShortAndAlpha()
    {
        Assert.Equal(
            new Darkraise.Win32UI.Graphics.Color(255, 0, 0),
            DramlView.Parse("""<View><Panel BorderColor="#F00" /></View>""").Root.BorderColor
        );
        Assert.Equal(
            new Darkraise.Win32UI.Graphics.Color(16, 32, 48, 128),
            DramlView.Parse("""<View><Panel BorderColor="#80102030" /></View>""").Root.BorderColor
        );
        Assert.Throws<DramlParseException>(() => DramlView.Parse("""<View><Panel BorderColor="red" /></View>"""));
    }

    [Fact]
    public void Parse_XmlNamespace_IsTolerated()
    {
        var view = DramlView.Parse("""<View xmlns="https://darkraise.dev/draml"><Label Text="ns" /></View>""");

        Assert.Equal("ns", Assert.IsType<Label>(view.Root).Text);
    }

    [Fact]
    public void Parse_BindOnNonBindableAttribute_Throws()
    {
        var ex = Assert.Throws<DramlParseException>(() =>
            DramlView.Parse("""<View><TextBox Placeholder="{Bind UserName}" /></View>""", new FormViewModel())
        );
        Assert.Contains("Placeholder", ex.Message);
    }

    [Fact]
    public void Parse_ComboBoxItems_SemicolonList()
    {
        var view = DramlView.Parse("""<View><ComboBox Items="Red;Green;Blue" /></View>""");

        Assert.Equal(["Red", "Green", "Blue"], Assert.IsType<ComboBox>(view.Root).Items);
    }

    [Fact]
    public void Find_ReturnsNamedControls()
    {
        var view = DramlView.Parse(
            """
            <View>
              <Stack>
                <TextBox Name="user" />
                <Button Name="go" Text="Go" />
              </Stack>
            </View>
            """
        );

        Assert.IsType<TextBox>(view.Find<TextBox>("user"));
        Assert.Equal("Go", view.Find<Button>("go").Text);
    }

    // ── Bindings ──

    [Fact]
    public void Bind_OneWay_InitialPush_AndSourceUpdates()
    {
        var vm = new FormViewModel { UserName = "alice" };

        var view = DramlView.Parse("""<View><Label Text="{Bind UserName}" /></View>""", vm);

        var label = Assert.IsType<Label>(view.Root);
        Assert.Equal("alice", label.Text);

        vm.UserName = "bob";
        Assert.Equal("bob", label.Text);
    }

    [Fact]
    public void Bind_TwoWay_CheckBox_WritesBackToContext()
    {
        var vm = new FormViewModel();
        var view = DramlView.Parse("""<View><CheckBox Text="Remember" IsChecked="{Bind Remember}" /></View>""", vm);
        var box = Assert.IsType<CheckBox>(view.Root);

        vm.Remember = true;
        Assert.True(box.IsChecked);

        box.IsChecked = false;
        Assert.False(vm.Remember);
    }

    [Fact]
    public void Command_WiresClick_AndCanExecuteGatesEnabled()
    {
        var vm = new FormViewModel();
        var view = DramlView.Parse("""<View><Button Text="Sign in" Command="SignInCommand" /></View>""", vm);
        var button = Assert.IsType<Button>(view.Root);

        Assert.True(button.Enabled);
        button.OnClick();
        Assert.Equal(1, vm.Executions);
    }

    [Fact]
    public void Command_CanExecuteFalse_DisablesButton_AndBlocksExecute()
    {
        var vm = new FormViewModel { CanSignIn = false };
        var view = DramlView.Parse("""<View><Button Text="Sign in" Command="SignInCommand" /></View>""", vm);
        var button = Assert.IsType<Button>(view.Root);

        Assert.False(button.Enabled);
        button.OnClick();
        Assert.Equal(0, vm.Executions);
    }

    // ── DataGrid columns ──

    private sealed class RowItem(string name, double size, DateTime modified)
    {
        public string Name { get; } = name;
        public double Size { get; } = size;
        public DateTime Modified { get; } = modified;
    }

    private sealed class GridViewModel
    {
        public System.Collections.ObjectModel.ObservableCollection<RowItem> Rows { get; } =
        [new RowItem("a.txt", 1024.5, new DateTime(2026, 7, 1)), new RowItem("b.txt", 2048, new DateTime(2026, 7, 2))];
    }

    [Fact]
    public void DataGrid_ColumnsAndRows_FromMarkup()
    {
        var vm = new GridViewModel();
        var view = DramlView.Parse(
            """
            <View>
              <DataGrid ItemsSource="{Bind Rows}">
                <Column Header="Name" Bind="Name" Flex="1" />
                <Column Header="Size" Bind="Size" Width="90" Align="Right" Sortable="false" />
                <Column Header="Modified" Bind="Modified" Format="yyyy-MM-dd" />
              </DataGrid>
            </View>
            """,
            vm
        );

        var grid = Assert.IsType<DataGrid>(view.Root);
        Assert.Same(vm.Rows, grid.ItemsSource);
        Assert.Equal(3, grid.Columns.Count);

        Assert.Equal("Name", grid.Columns[0].Header);
        Assert.Equal(1, grid.Columns[0].Flex);
        Assert.Equal("a.txt", grid.Columns[0].ValueGetter!(vm.Rows[0]));

        Assert.Equal(90, grid.Columns[1].Width);
        Assert.Equal(DataGridColumnAlignment.Right, grid.Columns[1].Alignment);
        Assert.False(grid.Columns[1].Sortable);

        Assert.Equal("2026-07-01", grid.Columns[2].ValueGetter!(vm.Rows[0]));
    }

    [Fact]
    public void DataGrid_Column_MissingRowProperty_RendersMarkerNotThrow()
    {
        var vm = new GridViewModel();
        var view = DramlView.Parse(
            """
            <View>
              <DataGrid ItemsSource="{Bind Rows}">
                <Column Header="X" Bind="Nope" />
              </DataGrid>
            </View>
            """,
            vm
        );

        // ValueGetter runs during paint — a data problem must not crash the frame.
        var text = Assert.IsType<DataGrid>(view.Root).Columns[0].ValueGetter!(vm.Rows[0]);
        Assert.Contains("Nope", text);
    }

    [Fact]
    public void DataGrid_Column_RequiresHeaderAndBind()
    {
        Assert.Throws<DramlParseException>(() =>
            DramlView.Parse("""<View><DataGrid><Column Bind="Name" /></DataGrid></View>""", new GridViewModel())
        );
        Assert.Throws<DramlParseException>(() =>
            DramlView.Parse("""<View><DataGrid><Column Header="Name" /></DataGrid></View>""", new GridViewModel())
        );
    }

    // ── WatchFile live reload ──

    [Fact]
    public async Task WatchFile_ParsesNow_RebuildsOnChange_StopsAfterDispose()
    {
        var dir = Path.Combine(Path.GetTempPath(), "draml-watch-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var file = Path.Combine(dir, "view.draml");
        File.WriteAllText(file, """<View><Label Text="one" /></View>""");

        var texts = new List<string>();
        var errors = 0;
        try
        {
            using (
                DramlView.WatchFile(
                    file,
                    null,
                    view =>
                    {
                        lock (texts)
                            texts.Add(((Label)view.Root).Text);
                    },
                    _ => Interlocked.Increment(ref errors)
                )
            )
            {
                lock (texts)
                    Assert.Equal("one", Assert.Single(texts)); // initial parse is synchronous

                File.WriteAllText(file, """<View><Label Text="two" /></View>""");
                await WaitForAsync(() =>
                {
                    lock (texts)
                        return texts.Count >= 2;
                });
                lock (texts)
                    Assert.Equal("two", texts[^1]);

                File.WriteAllText(file, "<View><Broken");
                await WaitForAsync(() => Volatile.Read(ref errors) >= 1);
            }

            File.WriteAllText(file, """<View><Label Text="three" /></View>""");
            await Task.Delay(400);
            lock (texts)
                Assert.DoesNotContain("three", texts); // disposed — no further rebuilds
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    private static async Task WaitForAsync(Func<bool> condition)
    {
        var deadline = Environment.TickCount64 + 5000;
        while (!condition())
        {
            if (Environment.TickCount64 > deadline)
                throw new TimeoutException("condition not met within 5s");
            await Task.Delay(25);
        }
    }

    // ── Breadth pass: form and display elements ──

    [Fact]
    public void Field_WrapsInput_WithLabelHintRequired()
    {
        var view = DramlView.Parse(
            """
            <View>
              <Field Label="Password" Hint="At least 8 chars" Required="true">
                <PasswordInput Placeholder="Enter password" />
              </Field>
            </View>
            """
        );

        var field = Assert.IsType<Field>(view.Root);
        Assert.Equal("Password", field.Label);
        Assert.Equal("At least 8 chars", field.Hint);
        Assert.True(field.Required);
        var input = Assert.IsType<PasswordInput>(field.Children[^1]);
        Assert.Equal("Enter password", input.Placeholder);
    }

    [Fact]
    public void NumberInput_And_Textarea_Parse()
    {
        var vm = new FormViewModel { UserName = "body text" };
        var view = DramlView.Parse(
            """
            <View>
              <Stack>
                <NumberInput Value="42.5" />
                <Textarea Text="{Bind UserName}" />
              </Stack>
            </View>
            """,
            vm
        );

        var stack = Assert.IsType<StackPanel>(view.Root);
        Assert.Equal(42.5, Assert.IsType<NumberInput>(stack.Children[0]).Value);
        Assert.Equal("body text", Assert.IsType<Textarea>(stack.Children[1]).Text);
    }

    [Fact]
    public void DatePicker_SelectedDate_ParsesAndBindsTwoWay()
    {
        // Format is declared BEFORE SelectedDate: since 7.5b's rebase onto the masked segment
        // engine, Format feeds the segment pattern directly and re-derives (wipes) segments when
        // set (decision 8, mirroring DateInput's Culture-invalidates rule) — attributes apply in
        // XML document order, so a Format declared after a bound value would wipe it, same as
        // DateInput's own tests always set Culture before Value.
        var vm = new DateViewModel { Due = new DateTime(2026, 7, 3) };
        var view = DramlView.Parse("""<View><DatePicker Format="dd.MM.yyyy" SelectedDate="{Bind Due}" /></View>""", vm);

        var picker = Assert.IsType<DatePicker>(view.Root);
        Assert.Equal(new DateTime(2026, 7, 3), picker.SelectedDate);

        picker.SelectedDate = new DateTime(2026, 12, 24);
        Assert.Equal(new DateTime(2026, 12, 24), vm.Due);

        var literal = DramlView.Parse("""<View><DatePicker SelectedDate="2026-01-15" /></View>""");
        Assert.Equal(new DateTime(2026, 1, 15), Assert.IsType<DatePicker>(literal.Root).SelectedDate);
    }

    private sealed class DateViewModel : INotifyPropertyChanged
    {
        private DateTime? _due;

        public DateTime? Due
        {
            get => _due;
            set
            {
                _due = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Due)));
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;
    }

    [Fact]
    public void Alert_Avatar_Spinner_Skeleton_Parse()
    {
        var view = DramlView.Parse(
            """
            <View>
              <Stack>
                <Alert Variant="Warning" Title="Heads up" Description="Disk almost full" />
                <Avatar Initials="QT" />
                <Spinner />
                <Skeleton Width="200" Height="16" />
              </Stack>
            </View>
            """
        );

        var stack = Assert.IsType<StackPanel>(view.Root);
        var alert = Assert.IsType<Alert>(stack.Children[0]);
        Assert.Equal(SemanticVariant.Warning, alert.Variant);
        Assert.Equal("Heads up", alert.Title);
        Assert.Equal("QT", Assert.IsType<Avatar>(stack.Children[1]).Initials);
        Assert.IsType<Spinner>(stack.Children[2]);
        Assert.Equal(200, Assert.IsType<Skeleton>(stack.Children[3]).Width);
    }

    [Fact]
    public void ImageView_BadSource_ThrowsLoudly()
    {
        var ex = Assert.Throws<DramlParseException>(() =>
            DramlView.Parse("""<View><ImageView Source="Z:/definitely/missing.png" /></View>""")
        );
        Assert.Contains("missing.png", ex.Message);
    }

    [Fact]
    public void Image_ParsesSourceSizeModeAndInterpolation()
    {
        var path = System.IO.Path.Combine(
            System.IO.Path.GetTempPath(),
            "drui_draml_" + System.Guid.NewGuid().ToString("N") + ".png"
        );
        System.IO.File.WriteAllBytes(path, Darkraise.Win32UI.Graphics.PngEncoder.EncodeRgb(new byte[2 * 2 * 3], 2, 2));
        try
        {
            var view = DramlView.Parse(
                $"""<View><Image Source="{path}" SizeMode="Fill" Interpolation="NearestNeighbor" /></View>"""
            );

            var image = Assert.IsType<Image>(view.Root);
            Assert.NotNull(image.Source);
            Assert.Equal(ImageSizeMode.Fill, image.SizeMode);
            Assert.Equal(Darkraise.Win32UI.Graphics.BitmapInterpolation.NearestNeighbor, image.Interpolation);
        }
        finally
        {
            System.IO.File.Delete(path);
        }
    }

    [Fact]
    public void Image_BadSource_ThrowsLoudly()
    {
        var ex = Assert.Throws<DramlParseException>(() =>
            DramlView.Parse("""<View><Image Source="Z:/definitely/missing.png" /></View>""")
        );
        Assert.Contains("missing.png", ex.Message);
    }

    [Fact]
    public void DockPanel_DockAttached_AssignsPositions()
    {
        var view = DramlView.Parse(
            """
            <View>
              <DockPanel>
                <Button Name="top" Text="T" DockPanel.Dock="Top" />
                <Label Name="fill" Text="center" />
              </DockPanel>
            </View>
            """
        );

        var dock = Assert.IsType<DockPanel>(view.Root);
        Assert.Equal(DockPosition.Top, dock.GetDock(view.Find<Button>("top")));
    }

    // ── ItemsSource + ItemTemplate ──

    private sealed class FileItem(string name)
    {
        public string Name { get; } = name;
    }

    private sealed class ListViewModel : INotifyPropertyChanged
    {
        private System.Collections.ObjectModel.ObservableCollection<FileItem> _files =
        [
            new FileItem("a.txt"),
            new FileItem("b.txt"),
        ];

        public System.Collections.ObjectModel.ObservableCollection<FileItem> Files
        {
            get => _files;
            set
            {
                _files = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Files)));
            }
        }

        public List<string> Tags { get; } = ["red", "green"];

        public event PropertyChangedEventHandler? PropertyChanged;
    }

    private const string RepeaterMarkup = """
        <View>
          <Stack ItemsSource="{Bind Files}">
            <ItemTemplate>
              <Label Name="row" Text="{Bind Name}" />
            </ItemTemplate>
          </Stack>
        </View>
        """;

    [Fact]
    public void Repeater_InstantiatesTemplatePerItem_WithItemDataContext()
    {
        var vm = new ListViewModel();
        var view = DramlView.Parse(RepeaterMarkup, vm);

        var stack = Assert.IsType<StackPanel>(view.Root);
        Assert.Equal(2, stack.Children.Count);
        Assert.Equal("a.txt", Assert.IsType<Label>(stack.Children[0]).Text);
        Assert.Equal("b.txt", Assert.IsType<Label>(stack.Children[1]).Text);
    }

    [Fact]
    public void Repeater_TemplateNames_AreIsolated()
    {
        var view = DramlView.Parse(RepeaterMarkup, new ListViewModel());

        Assert.Empty(view.Names); // per-instance template names never enter the view scope
    }

    [Fact]
    public void Repeater_CollectionChanges_RebuildChildren()
    {
        var vm = new ListViewModel();
        var view = DramlView.Parse(RepeaterMarkup, vm);
        var stack = Assert.IsType<StackPanel>(view.Root);

        vm.Files.Add(new FileItem("c.txt"));
        Assert.Equal(3, stack.Children.Count);
        Assert.Equal("c.txt", Assert.IsType<Label>(stack.Children[2]).Text);

        vm.Files.RemoveAt(0);
        Assert.Equal(2, stack.Children.Count);
        Assert.Equal("b.txt", Assert.IsType<Label>(stack.Children[0]).Text);
    }

    [Fact]
    public void Repeater_ItemsSourceReassignment_ResubscribesToNewCollection()
    {
        var vm = new ListViewModel();
        var view = DramlView.Parse(RepeaterMarkup, vm);
        var stack = Assert.IsType<StackPanel>(view.Root);

        vm.Files = [new FileItem("only.txt")];
        Assert.Single(stack.Children);

        vm.Files.Add(new FileItem("second.txt")); // the NEW collection must be observed
        Assert.Equal(2, stack.Children.Count);
    }

    [Fact]
    public void Repeater_SelfBinding_ForPrimitiveItems()
    {
        var vm = new ListViewModel();
        var view = DramlView.Parse(
            """
            <View>
              <Stack ItemsSource="{Bind Tags}">
                <ItemTemplate><Badge Text="{Bind .}" /></ItemTemplate>
              </Stack>
            </View>
            """,
            vm
        );

        var stack = Assert.IsType<StackPanel>(view.Root);
        Assert.Equal("red", Assert.IsType<Badge>(stack.Children[0]).Text);
        Assert.Equal("green", Assert.IsType<Badge>(stack.Children[1]).Text);
    }

    [Fact]
    public void ComboBox_ItemsSource_RepopulatesStringItems()
    {
        var vm = new ListViewModel();
        var view = DramlView.Parse("""<View><ComboBox ItemsSource="{Bind Tags}" /></View>""", vm);

        Assert.Equal(["red", "green"], Assert.IsType<ComboBox>(view.Root).Items);
    }

    [Fact]
    public void Repeater_Errors_AreLoud()
    {
        // Literal ItemsSource
        Assert.Throws<DramlParseException>(() =>
            DramlView.Parse("""<View><Stack ItemsSource="nope"><ItemTemplate><Label /></ItemTemplate></Stack></View>""")
        );
        // Template without ItemsSource
        Assert.Throws<DramlParseException>(() =>
            DramlView.Parse("""<View><Stack><ItemTemplate><Label /></ItemTemplate></Stack></View>""")
        );
        // ItemsSource without template
        Assert.Throws<DramlParseException>(() =>
            DramlView.Parse("""<View><Stack ItemsSource="{Bind Tags}" /></View>""", new ListViewModel())
        );
        // Mixing static children with a template
        Assert.Throws<DramlParseException>(() =>
            DramlView.Parse(
                """
                <View>
                  <Stack ItemsSource="{Bind Tags}">
                    <ItemTemplate><Label /></ItemTemplate>
                    <Button Text="static" />
                  </Stack>
                </View>
                """,
                new ListViewModel()
            )
        );
        // Template with two roots
        Assert.Throws<DramlParseException>(() =>
            DramlView.Parse(
                """<View><Stack ItemsSource="{Bind Tags}"><ItemTemplate><Label /><Label /></ItemTemplate></Stack></View>""",
                new ListViewModel()
            )
        );
    }

    // ── CommandParameter ──

    private sealed class ParamViewModel
    {
        public object? Received;
        public string Tag { get; } = "the-tag";

        private RelayCommand<object?>? _run;
        public RelayCommand<object?> RunCommand => _run ??= new RelayCommand<object?>(p => Received = p);
    }

    [Fact]
    public void CommandParameter_LiteralString_PassedToExecute()
    {
        var vm = new ParamViewModel();
        var view = DramlView.Parse("""<View><Button Text="Go" Command="RunCommand" CommandParameter="hello" /></View>""", vm);

        view.Root.OnClick();
        Assert.Equal("hello", vm.Received);
    }

    [Fact]
    public void CommandParameter_Bound_ReadLiveAtClick()
    {
        var vm = new ParamViewModel();
        var view = DramlView.Parse(
            """<View><Button Text="Go" Command="RunCommand" CommandParameter="{Bind Tag}" /></View>""",
            vm
        );

        view.Root.OnClick();
        Assert.Equal("the-tag", vm.Received);
    }

    [Fact]
    public void CommandParameter_WithoutCommand_Throws()
    {
        var ex = Assert.Throws<DramlParseException>(() =>
            DramlView.Parse("""<View><Button Text="Go" CommandParameter="x" /></View>""", new ParamViewModel())
        );
        Assert.Contains("CommandParameter", ex.Message);
    }

    // ── Bindable common attributes + selection indexes ──

    private sealed class StateViewModel : INotifyPropertyChanged
    {
        private bool _busy;
        private int _mode = 1;
        private int _width = 100;

        public bool Busy
        {
            get => _busy;
            set
            {
                _busy = value;
                OnPropertyChanged();
            }
        }

        public int Mode
        {
            get => _mode;
            set
            {
                _mode = value;
                OnPropertyChanged();
            }
        }

        public int W
        {
            get => _width;
            set
            {
                _width = value;
                OnPropertyChanged();
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        private void OnPropertyChanged([CallerMemberName] string? name = null) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    [Fact]
    public void Bind_VisibleAndEnabled_CommonAttributes()
    {
        var vm = new StateViewModel { Busy = true };
        var view = DramlView.Parse("""<View><Button Text="Go" Visible="{Bind Busy}" Enabled="{Bind Busy}" /></View>""", vm);

        Assert.True(view.Root.Visible);
        vm.Busy = false;
        Assert.False(view.Root.Visible);
        Assert.False(view.Root.Enabled);
    }

    [Fact]
    public void Bind_Width_CommonAttribute()
    {
        var vm = new StateViewModel { W = 240 };
        var view = DramlView.Parse("""<View><Panel Width="{Bind W}" /></View>""", vm);

        Assert.Equal(240, view.Root.Width);
        vm.W = 300;
        Assert.Equal(300, view.Root.Width);
    }

    [Fact]
    public void Bind_SegmentedSelectedIndex_TwoWay()
    {
        var vm = new StateViewModel { Mode = 1 };
        var view = DramlView.Parse(
            """
            <View>
              <SegmentedControl SelectedIndex="{Bind Mode}">
                <Segment Text="A" /><Segment Text="B" /><Segment Text="C" />
              </SegmentedControl>
            </View>
            """,
            vm
        );

        var segmented = Assert.IsType<SegmentedControl>(view.Root);
        Assert.Equal(1, segmented.SelectedIndex);

        vm.Mode = 2;
        Assert.Equal(2, segmented.SelectedIndex);

        segmented.SelectedIndex = 0; // user click path raises SelectionChanged
        Assert.Equal(0, vm.Mode);
    }

    [Fact]
    public void Bind_TabControlActiveTabIndex_TwoWay()
    {
        var vm = new StateViewModel { Mode = 1 };
        var view = DramlView.Parse(
            """
            <View>
              <TabControl ActiveTabIndex="{Bind Mode}">
                <Tab Header="A" /><Tab Header="B" />
              </TabControl>
            </View>
            """,
            vm
        );

        var tabs = Assert.IsType<TabControl>(view.Root);
        Assert.Equal(1, tabs.ActiveTabIndex);

        tabs.ActiveTabIndex = 0;
        Assert.Equal(0, vm.Mode);
    }

    // ── GridPanel definitions + attached attributes ──

    [Fact]
    public void GridPanel_RowAndColumnDefinitions_Parse()
    {
        var view = DramlView.Parse("""<View><GridPanel Rows="Auto,*,2*,200" Columns="120,*" /></View>""");

        var grid = Assert.IsType<GridPanel>(view.Root);
        Assert.Equal(
            [GridDefinition.Auto, GridDefinition.Star(), GridDefinition.Star(2), GridDefinition.Pixel(200)],
            grid.RowDefinitions
        );
        Assert.Equal([GridDefinition.Pixel(120), GridDefinition.Star()], grid.ColumnDefinitions);
    }

    [Fact]
    public void GridPanel_AttachedCellPlacement_PositionsChildren()
    {
        var view = DramlView.Parse(
            """
            <View>
              <GridPanel Rows="50,100" Columns="200,300">
                <Label Name="a" GridPanel.Row="0" GridPanel.Column="0" Text="a" />
                <Label Name="b" GridPanel.Row="1" GridPanel.Column="1" Text="b" />
                <Label Name="c" GridPanel.Row="0" GridPanel.Column="0" GridPanel.ColumnSpan="2" Text="c" />
              </GridPanel>
            </View>
            """
        );

        var grid = Assert.IsType<GridPanel>(view.Root);
        grid.IsVisualNode = true;
        grid.ArrangeOverride(new Rectangle(0, 0, 500, 150));

        var a = view.Find<Label>("a");
        var b = view.Find<Label>("b");
        var c = view.Find<Label>("c");
        Assert.Equal((0, 0), (a.X, a.Y));
        Assert.Equal((200, 50), (b.X, b.Y));
        Assert.Equal(500, c.Width); // spans both columns
    }

    [Fact]
    public void GridPanel_BadDefinition_Throws()
    {
        var ex = Assert.Throws<DramlParseException>(() => DramlView.Parse("""<View><GridPanel Rows="banana" /></View>"""));
        Assert.Contains("Rows", ex.Message);
    }

    [Fact]
    public void Attached_UnknownProperty_Throws()
    {
        var ex = Assert.Throws<DramlParseException>(() =>
            DramlView.Parse("""<View><GridPanel Rows="*" Columns="*"><Label GridPanel.Wobble="1" /></GridPanel></View>""")
        );
        Assert.Contains("Wobble", ex.Message);
    }

    [Fact]
    public void Attached_OwnerMismatch_Throws()
    {
        var ex = Assert.Throws<DramlParseException>(() =>
            DramlView.Parse("""<View><GridPanel Rows="*" Columns="*"><Label DockPanel.Dock="Top" /></GridPanel></View>""")
        );
        Assert.Contains("DockPanel.Dock", ex.Message);
        Assert.Contains("GridPanel", ex.Message);
    }

    [Fact]
    public void Attached_UnderParentWithoutAttachedSupport_Throws()
    {
        var ex = Assert.Throws<DramlParseException>(() =>
            DramlView.Parse("""<View><Stack><Label GridPanel.Row="1" /></Stack></View>""")
        );
        Assert.Contains("GridPanel.Row", ex.Message);
    }

    [Fact]
    public void Attached_OnRootElement_Throws()
    {
        var ex = Assert.Throws<DramlParseException>(() => DramlView.Parse("""<View><Label GridPanel.Row="1" /></View>"""));
        Assert.Contains("GridPanel.Row", ex.Message);
    }

    // ── Markup extensions ──

    [Fact]
    public void Token_AppliesThemeColor_ToBorderColor()
    {
        var view = DramlView.Parse("""<View><Panel BorderColor="{Token Primary.Base}" /></View>""");

        Assert.Equal(ThemeManager.Current.Primary.Base, view.Root.BorderColor);
    }

    [Fact]
    public void Token_RefreshesOnThemeChange_AndStopsAfterDisposal()
    {
        var previousAccent = ThemeManager.Accent;
        try
        {
            ThemeManager.SetAccent(AccentPreset.Blue);
            var window = new Window();
            var view = DramlView.Parse("""<View><Panel BorderColor="{Token Primary.Base}" /></View>""");
            window.Add(view.Root);
            Assert.Equal(ThemeManager.Current.Primary.Base, view.Root.BorderColor);

            ThemeManager.SetAccent(AccentPreset.Red);
            var red = ThemeManager.Current.Primary.Base;
            Assert.Equal(red, view.Root.BorderColor);

            window.DisposeContentTree();
            ThemeManager.SetAccent(AccentPreset.Blue);
            Assert.Equal(red, view.Root.BorderColor); // unsubscribed — no further pushes
        }
        finally
        {
            ThemeManager.SetAccent(previousAccent);
        }
    }

    [Fact]
    public void Token_UnknownPath_Throws()
    {
        var ex = Assert.Throws<DramlParseException>(() =>
            DramlView.Parse("""<View><Panel BorderColor="{Token Primary.Wobble}" /></View>""")
        );
        Assert.Contains("Primary.Wobble", ex.Message);
    }

    [Fact]
    public void UnknownExtension_Throws_ListingRegisteredNames()
    {
        var ex = Assert.Throws<DramlParseException>(() => DramlView.Parse("""<View><Label Text="{Frob X}" /></View>"""));
        Assert.Contains("Frob", ex.Message);
        Assert.Contains("Bind", ex.Message);
        Assert.Contains("Token", ex.Message);
    }

    [Fact]
    public void BraceEscape_ProducesLiteralText()
    {
        var view = DramlView.Parse("""<View><Label Text="{}{Bind looks literal}" /></View>""");

        Assert.Equal("{Bind looks literal}", Assert.IsType<Label>(view.Root).Text);
    }

    [Fact]
    public void RegisterMarkupExtension_ConsumerExtensionApplies()
    {
        DramlRegistry.RegisterMarkupExtension("Upper", ctx => ctx.ApplyValue(ctx.Argument.ToUpperInvariant()));
        try
        {
            var view = DramlView.Parse("""<View><Label Text="{Upper hello}" /></View>""");
            Assert.Equal("HELLO", Assert.IsType<Label>(view.Root).Text);
        }
        finally
        {
            DramlRegistry.UnregisterMarkupExtension("Upper");
        }
    }

    [Fact]
    public void Extension_OnAttributeWithoutValueSupport_Throws()
    {
        var ex = Assert.Throws<DramlParseException>(() =>
            DramlView.Parse("""<View><Icon Kind="{Token Primary.Base}" /></View>""")
        );
        Assert.Contains("Kind", ex.Message);
    }

    // ── Item children (non-control child elements) ──

    [Fact]
    public void SegmentedControl_SegmentChildren_BecomeItems()
    {
        var view = DramlView.Parse(
            """
            <View>
              <SegmentedControl SelectedIndex="1">
                <Segment Text="Light" Icon="Sun" />
                <Segment Text="Dark" Icon="Moon" />
                <Segment Text="System" />
              </SegmentedControl>
            </View>
            """
        );

        var segmented = Assert.IsType<SegmentedControl>(view.Root);
        Assert.Equal(["Light", "Dark", "System"], segmented.Items);
        Assert.Equal(1, segmented.SelectedIndex);
    }

    [Fact]
    public void TabControl_TabChildren_CarryHeadersAndControlContent()
    {
        var vm = new FormViewModel { UserName = "ada" };
        var view = DramlView.Parse(
            """
            <View>
              <TabControl>
                <Tab Header="General">
                  <Label Text="{Bind UserName}" />
                </Tab>
                <Tab Header="Empty" />
              </TabControl>
            </View>
            """,
            vm
        );

        var tabs = Assert.IsType<TabControl>(view.Root);
        Assert.Equal(2, tabs.Tabs.Count);
        Assert.Equal("General", tabs.Tabs[0].Header);
        var label = Assert.IsType<Label>(tabs.Tabs[0].Content);
        Assert.Equal("ada", label.Text); // bindings work inside tab content
        Assert.Null(tabs.Tabs[1].Content);
    }

    [Fact]
    public void ItemChild_UnknownAttribute_Throws()
    {
        var ex = Assert.Throws<DramlParseException>(() =>
            DramlView.Parse("""<View><SegmentedControl><Segment Text="A" Wobble="1" /></SegmentedControl></View>""")
        );
        Assert.Contains("Wobble", ex.Message);
        Assert.Contains("Segment", ex.Message);
    }

    [Fact]
    public void ItemChild_MissingRequiredAttribute_Throws()
    {
        var ex = Assert.Throws<DramlParseException>(() =>
            DramlView.Parse("""<View><SegmentedControl><Segment Icon="Sun" /></SegmentedControl></View>""")
        );
        Assert.Contains("Text", ex.Message);
    }

    [Fact]
    public void ItemChild_ControlWhereItemExpected_Throws()
    {
        var ex = Assert.Throws<DramlParseException>(() =>
            DramlView.Parse("""<View><SegmentedControl><Button Text="No" /></SegmentedControl></View>""")
        );
        Assert.Contains("Button", ex.Message);
        Assert.Contains("Segment", ex.Message); // the error teaches the valid child names
    }

    [Fact]
    public void Tab_WithTwoControlChildren_Throws()
    {
        var ex = Assert.Throws<DramlParseException>(() =>
            DramlView.Parse(
                """
                <View>
                  <TabControl>
                    <Tab Header="X">
                      <Label Text="a" />
                      <Label Text="b" />
                    </Tab>
                  </TabControl>
                </View>
                """
            )
        );
        Assert.Contains("Tab", ex.Message);
    }

    [Fact]
    public void RegisterElement_WithChildHandler_ConsumerItemsWork()
    {
        DramlRegistry.RegisterElement(
            "Legend",
            () => new LegendProbe(),
            new Dictionary<string, DramlSetter>(),
            children: new Dictionary<string, DramlChildHandler>
            {
                ["Entry"] = new DramlChildHandler(
                    ["Label"],
                    allowsContent: false,
                    (control, ctx) => ((LegendProbe)control).Entries.Add(ctx.Require("Label"))
                ),
            }
        );
        try
        {
            var view = DramlView.Parse("""<View><Legend><Entry Label="A" /><Entry Label="B" /></Legend></View>""");
            Assert.Equal(["A", "B"], Assert.IsType<LegendProbe>(view.Root).Entries);
        }
        finally
        {
            DramlRegistry.UnregisterElement("Legend");
        }
    }

    private sealed class LegendProbe : Control
    {
        public List<string> Entries { get; } = [];
    }

    // ── Extensibility ──

    private sealed class Gauge : Control
    {
        public int Level { get; set; }
    }

    [Fact]
    public void RegisterElement_ConsumerControl_IsConstructible()
    {
        DramlRegistry.RegisterElement(
            "Gauge",
            () => new Gauge(),
            new Dictionary<string, DramlSetter> { ["Level"] = DramlSetter.WholeNumber((c, v) => ((Gauge)c).Level = v) }
        );
        try
        {
            var view = DramlView.Parse("""<View><Gauge Level="7" /></View>""");
            Assert.Equal(7, Assert.IsType<Gauge>(view.Root).Level);
        }
        finally
        {
            DramlRegistry.UnregisterElement("Gauge");
        }
    }

    // ── Errors (all loud, with line info) ──

    [Fact]
    public void Parse_MalformedXml_ThrowsWithPosition()
    {
        var ex = Assert.Throws<DramlParseException>(() => DramlView.Parse("<View><Label</View>"));
        Assert.True(ex.Line > 0);
    }

    [Fact]
    public void Parse_UnknownElement_Throws()
    {
        var ex = Assert.Throws<DramlParseException>(() => DramlView.Parse("""<View><Bogus /></View>"""));
        Assert.Contains("Bogus", ex.Message);
        Assert.Equal(1, ex.Line);
    }

    [Fact]
    public void Parse_UnknownAttribute_Throws()
    {
        var ex = Assert.Throws<DramlParseException>(() => DramlView.Parse("""<View><Label Frobnicate="1" /></View>"""));
        Assert.Contains("Frobnicate", ex.Message);
        Assert.Contains("Label", ex.Message);
    }

    [Fact]
    public void Parse_BadAttributeValue_Throws()
    {
        var ex = Assert.Throws<DramlParseException>(() => DramlView.Parse("""<View><Button Width="wide" /></View>"""));
        Assert.Contains("Width", ex.Message);
    }

    [Fact]
    public void Parse_ChildrenUnderLeafControl_Throws()
    {
        var ex = Assert.Throws<DramlParseException>(() => DramlView.Parse("""<View><Label><Button /></Label></View>"""));
        Assert.Contains("Label", ex.Message);
    }

    [Fact]
    public void Parse_WrongRootOrChildCount_Throws()
    {
        Assert.Throws<DramlParseException>(() => DramlView.Parse("""<NotView><Label /></NotView>"""));
        Assert.Throws<DramlParseException>(() => DramlView.Parse("""<View />"""));
        Assert.Throws<DramlParseException>(() => DramlView.Parse("""<View><Label /><Label /></View>"""));
    }

    [Fact]
    public void Parse_BindWithoutDataContext_Throws()
    {
        var ex = Assert.Throws<DramlParseException>(() => DramlView.Parse("""<View><Label Text="{Bind UserName}" /></View>"""));
        Assert.Contains("DataContext", ex.Message);
    }

    [Fact]
    public void Parse_BindUnknownMember_Throws()
    {
        var ex = Assert.Throws<DramlParseException>(() =>
            DramlView.Parse("""<View><Label Text="{Bind Nope}" /></View>""", new FormViewModel())
        );
        Assert.Contains("Nope", ex.Message);
    }

    [Fact]
    public void Parse_DuplicateName_Throws()
    {
        Assert.Throws<DramlParseException>(() =>
            DramlView.Parse("""<View><Stack><Label Name="x" /><Label Name="x" /></Stack></View>""")
        );
    }

    [Fact]
    public void Parse_DtdIsRejected()
    {
        var xml = """
            <!DOCTYPE View [<!ENTITY xxe SYSTEM "file:///C:/windows/win.ini">]>
            <View><Label Text="&xxe;" /></View>
            """;
        Assert.Throws<DramlParseException>(() => DramlView.Parse(xml));
    }
}
