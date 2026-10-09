namespace Darkraise.Win32UI.Tests;

using System.ComponentModel;
using Darkraise.Win32UI.Binding;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class WindowDisposalTests
{
    public WindowDisposalTests() => ThemeManager.Initialize();

    [Fact]
    public void DisposeContentTree_DisposesAllDescendants_AndClearsChildren()
    {
        var window = new Window();
        var panel = new Panel();
        var nested = new DisposeProbe();
        var leaf = new DisposeProbe();
        panel.Add(nested);
        window.Add(panel);
        window.Add(leaf);

        window.DisposeContentTree();

        Assert.True(nested.Disposed);
        Assert.True(leaf.Disposed);
        Assert.Empty(window.Children);
    }

    [Fact]
    public void DisposeContentTree_DisposesTitleBarTree()
    {
        var window = new Window();
        var probe = new DisposeProbe();
        var titleBar = new WindowTitleBar();
        titleBar.Add(probe);
        window.TitleBar = titleBar;

        window.DisposeContentTree();

        Assert.True(probe.Disposed);
    }

    [Fact]
    public void DisposeContentTree_ReleasesBindingRegistryEntries()
    {
        var window = new Window();
        var label = new Label();
        window.Add(label);
        var before = BindingExtensions.TrackedControlCountForTest;
        label.BindText(new Source { Name = "x" }, s => s.Name);
        Assert.Equal(before + 1, BindingExtensions.TrackedControlCountForTest);

        window.DisposeContentTree();

        Assert.Equal(before, BindingExtensions.TrackedControlCountForTest);
    }

    private sealed class DisposeProbe : Control
    {
        public bool Disposed;

        protected override void OnDisposing() => Disposed = true;
    }

    private sealed class Source : INotifyPropertyChanged
    {
        private string _name = "";

        public string Name
        {
            get => _name;
            set
            {
                _name = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Name)));
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;
    }
}
