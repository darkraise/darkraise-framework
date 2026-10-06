using System.ComponentModel;
using Darkraise.Imaging.Editor.Mvvm;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Mvvm;

public sealed class ObservableObjectTests
{
    private sealed class Probe : ObservableObject
    {
        private int _value;
        public int Value
        {
            get => _value;
            set => Set(ref _value, value);
        }
    }

    [Fact]
    public void Set_RaisesPropertyChanged_WithCallerName_OnlyWhenValueDiffers()
    {
        var probe = new Probe();
        var seen = new List<string?>();
        ((INotifyPropertyChanged)probe).PropertyChanged += (_, e) => seen.Add(e.PropertyName);

        probe.Value = 7;
        probe.Value = 7; // identical — must not raise
        probe.Value = 9;

        Assert.Equal(9, probe.Value);
        Assert.Equal(["Value", "Value"], seen);
    }
}
