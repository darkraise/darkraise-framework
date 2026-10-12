using System.ComponentModel;
using System.Runtime.CompilerServices;
using Darkraise.Win32UI.Binding;

namespace Darkraise.Win32UI.Tests;

public class BindingLifecycleTests
{
    private sealed class TestViewModel : INotifyPropertyChanged
    {
        private string _name = "";
        private int _count;

        public string Name
        {
            get => _name;
            set
            {
                _name = value;
                OnPropertyChanged();
            }
        }

        public int Count
        {
            get => _count;
            set
            {
                _count = value;
                OnPropertyChanged();
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        private void OnPropertyChanged([CallerMemberName] string? name = null) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    // ── PropertyInfo extraction ──

    [Fact]
    public void BindingEngine_ExtractsPropertyName()
    {
        var name = BindingEngine.GetPropertyName<TestViewModel, string>(vm => vm.Name);
        Assert.Equal("Name", name);
    }

    [Fact]
    public void BindingEngine_ExtractsPropertyInfo()
    {
        var prop = BindingEngine.GetPropertyInfo<TestViewModel, string>(vm => vm.Name);
        Assert.Equal(typeof(string), prop.PropertyType);
        Assert.Equal("Name", prop.Name);
    }

    [Fact]
    public void BindingEngine_InvalidExpression_Throws()
    {
        Assert.Throws<ArgumentException>(() =>
            BindingEngine.GetPropertyInfo<TestViewModel, string>(vm => vm.Name.ToUpperInvariant())
        );
    }

    // ── Initial sync ──

    [Fact]
    public void Binding_InitialSync_PushesToTarget()
    {
        var vm = new TestViewModel { Name = "hello" };
        string? received = null;

        using var binding = new Binding<TestViewModel, string>(vm, v => v.Name, v => received = v);

        Assert.Equal("hello", received);
    }

    // ── One-way binding ──

    [Fact]
    public void Binding_OneWay_SourceChangesUpdateTarget()
    {
        var vm = new TestViewModel { Name = "initial" };
        string? received = null;

        using var binding = new Binding<TestViewModel, string>(vm, v => v.Name, v => received = v);

        vm.Name = "updated";
        Assert.Equal("updated", received);
    }

    [Fact]
    public void Binding_OneWay_OtherPropertyChanges_Ignored()
    {
        var vm = new TestViewModel { Name = "test" };
        int callCount = 0;

        using var binding = new Binding<TestViewModel, string>(vm, v => v.Name, _ => callCount++);

        callCount = 0; // reset after initial sync
        vm.Count = 42; // different property
        Assert.Equal(0, callCount);
    }

    // ── Two-way binding ──

    [Fact]
    public void Binding_TwoWay_UpdateSource_SetsProperty()
    {
        var vm = new TestViewModel { Name = "initial" };

        using var binding = new Binding<TestViewModel, string>(vm, v => v.Name, _ => { }, _ => { }, BindingMode.TwoWay);

        binding.UpdateSource("from-target");
        Assert.Equal("from-target", vm.Name);
    }

    [Fact]
    public void Binding_TwoWay_NoInfiniteLoop()
    {
        var vm = new TestViewModel { Name = "initial" };
        int targetCalls = 0;

        using var binding = new Binding<TestViewModel, string>(vm, v => v.Name, _ => targetCalls++, _ => { }, BindingMode.TwoWay);

        targetCalls = 0; // reset after initial sync
        binding.UpdateSource("new-value");

        // UpdateSource sets the property, which fires PropertyChanged,
        // but the re-entrancy guard should prevent a second push to target
        Assert.Equal(0, targetCalls);
    }

    // ── Disposal ──

    [Fact]
    public void Binding_Dispose_UnsubscribesPropertyChanged()
    {
        var vm = new TestViewModel { Name = "initial" };
        int callCount = 0;

        var binding = new Binding<TestViewModel, string>(vm, v => v.Name, _ => callCount++);

        callCount = 0; // reset after initial sync
        binding.Dispose();

        vm.Name = "after-dispose";
        Assert.Equal(0, callCount);
    }

    [Fact]
    public void Binding_MultipleDispose_Safe()
    {
        var vm = new TestViewModel { Name = "test" };

        var binding = new Binding<TestViewModel, string>(vm, v => v.Name, _ => { });

        binding.Dispose();
        binding.Dispose(); // should not throw
    }

    // ── Value type binding ──

    [Fact]
    public void Binding_ValueType_WorksCorrectly()
    {
        var vm = new TestViewModel { Count = 0 };
        int? received = null;

        using var binding = new Binding<TestViewModel, int>(vm, v => v.Count, v => received = v);

        Assert.Equal(0, received);

        vm.Count = 42;
        Assert.Equal(42, received);
    }

    // ── Rapid changes ──

    [Fact]
    public void Binding_RapidSourceChanges_AllReach()
    {
        var vm = new TestViewModel { Name = "" };
        string? lastReceived = null;
        int callCount = 0;

        using var binding = new Binding<TestViewModel, string>(
            vm,
            v => v.Name,
            v =>
            {
                lastReceived = v;
                callCount++;
            }
        );

        callCount = 0;
        for (int i = 0; i < 100; i++)
            vm.Name = $"value-{i}";

        Assert.Equal("value-99", lastReceived);
        Assert.Equal(100, callCount);
    }
}
