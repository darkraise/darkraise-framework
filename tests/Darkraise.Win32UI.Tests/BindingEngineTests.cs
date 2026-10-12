namespace Darkraise.Win32UI.Tests;

using System.ComponentModel;
using Darkraise.Win32UI.Binding;

public class BindingEngineTests
{
    private sealed class TestViewModel : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler? PropertyChanged;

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

        private int _count;
        public int Count
        {
            get => _count;
            set
            {
                _count = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Count)));
            }
        }
    }

    [Fact]
    public void GetPropertyName_ExtractsCorrectName()
    {
        var name = BindingEngine.GetPropertyName<TestViewModel, string>(v => v.Name);
        Assert.Equal("Name", name);
    }

    [Fact]
    public void GetPropertyInfo_ReturnsPropertyInfo()
    {
        var prop = BindingEngine.GetPropertyInfo<TestViewModel, string>(v => v.Name);
        Assert.Equal("Name", prop.Name);
        Assert.Equal(typeof(string), prop.PropertyType);
    }

    [Fact]
    public void GetPropertyInfo_HandlesBoxingUnary()
    {
        // int -> object requires unary Convert wrapping
        var prop = BindingEngine.GetPropertyInfo<TestViewModel, object>(v => v.Count);
        Assert.Equal("Count", prop.Name);
        Assert.Equal(typeof(int), prop.PropertyType);
    }

    [Fact]
    public void Binding_InitialSync_PushesValue()
    {
        var vm = new TestViewModel { Name = "initial" };
        string? received = null;

        using var binding = new Binding<TestViewModel, string>(vm, v => v.Name, v => received = v);

        Assert.Equal("initial", received);
    }

    [Fact]
    public void Binding_SourceChange_PushesToTarget()
    {
        var vm = new TestViewModel { Name = "before" };
        string? received = null;

        using var binding = new Binding<TestViewModel, string>(vm, v => v.Name, v => received = v);
        vm.Name = "after";

        Assert.Equal("after", received);
    }

    [Fact]
    public void Binding_TwoWay_UpdateSource_SetsProperty()
    {
        var vm = new TestViewModel { Name = "original" };
        var binding = new Binding<TestViewModel, string>(vm, v => v.Name, _ => { }, _ => { }, BindingMode.TwoWay);

        binding.UpdateSource("updated");
        Assert.Equal("updated", vm.Name);
        binding.Dispose();
    }

    [Fact]
    public void Binding_TwoWay_NullApplyToSource_StillWritesSource()
    {
        // Two-way control helpers (Slider/CheckBox/AngleSlider) pass null for
        // applyToSource and write back through reflection; UpdateSource must
        // still update the source in TwoWay mode.
        var vm = new TestViewModel { Name = "original" };
        using var binding = new Binding<TestViewModel, string>(vm, v => v.Name, _ => { }, null, BindingMode.TwoWay);

        binding.UpdateSource("from-target");
        Assert.Equal("from-target", vm.Name);
    }

    [Fact]
    public void Binding_OneWay_UpdateSource_DoesNotWriteSource()
    {
        var vm = new TestViewModel { Name = "original" };
        using var binding = new Binding<TestViewModel, string>(vm, v => v.Name, _ => { });

        binding.UpdateSource("ignored");
        Assert.Equal("original", vm.Name);
    }

    [Fact]
    public void Binding_Dispose_StopsUpdates()
    {
        var vm = new TestViewModel { Name = "initial" };
        int updateCount = 0;

        var binding = new Binding<TestViewModel, string>(vm, v => v.Name, _ => updateCount++);
        Assert.Equal(1, updateCount); // initial sync

        binding.Dispose();
        vm.Name = "changed";
        Assert.Equal(1, updateCount); // no more updates
    }

    [Fact]
    public void Binding_NoInfiniteLoop_OnTwoWay()
    {
        var vm = new TestViewModel { Name = "start" };
        int targetUpdates = 0;
        Binding<TestViewModel, string>? binding = null;

        binding = new Binding<TestViewModel, string>(
            vm,
            v => v.Name,
            v =>
            {
                targetUpdates++;
                binding?.UpdateSource(v + "x");
            }, // would loop without guard
            null,
            BindingMode.TwoWay
        );

        vm.Name = "test";
        // _isUpdating guard prevents infinite recursion
        Assert.True(targetUpdates < 10);
        binding.Dispose();
    }
}
